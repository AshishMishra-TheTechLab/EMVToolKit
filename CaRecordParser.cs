using System;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace TLV_Parser
{
	// ── PARSED CA PUBLIC KEY RECORD ──────────────────────────────────────
	public sealed class ParsedCaRecord
	{
		public string Format = "";          // "Visa" or "MasterCard" record layout
		public string Rid = "";
		public string CaIndex = "";
		public string ServiceId = "";       // Visa layout only
		public string CertSerial = "";      // MasterCard layout only
		public string Expiry = "";          // MMYY, recovered from the signature
		public int KeyLengthBytes;
		public int KeyLengthBits => KeyLengthBytes * 8;
		public string ModulusHex = "";
		public string ExponentHex = "";
		public string FileHashHex = "";     // Visa layout: hash stored in clear
		public string SignatureHex = "";
		public string RecoveredHex = "";    // signature ^ e mod n
		public string EmbeddedHashHex = ""; // hash inside the recovered block
		public string ComputedHashHex = ""; // hash recomputed from the fields

		// Verification outcome. A record can parse and still fail these.
		public bool StructureValid;         // recovered header / trailer / echo fields match
		public bool HashValid;              // embedded hash == recomputed hash
		public bool FileHashValid = true;   // Visa layout: clear hash == SHA-1(RID||Idx||Mod||Exp)
		public readonly List<string> Problems = new List<string>();

		public bool Verified => StructureValid && HashValid && FileHashValid;
	}

	// ── CA RECORD PARSER ─────────────────────────────────────────────────
	// Reads the binary CA public key record files this tool writes (and the
	// scheme files they mirror), and checks the self-signature:
	//
	//   Visa layout (.Vxx, UnionPay .Cxx)
	//     20 || SvcID(4) || KeyLen(2) || 01 || ExpLen(1) || RID(5) || CAIdx(1)
	//        || Modulus(N) || Exp || Hash(20) || Signature(N)
	//     recovered = 21 || SvcID || RID || CAIdx || Expiry(2) || 01
	//                 || ModulusLeft(N-37) || 01 || 01 || Exp(1) || Hash(20)
	//
	//   MasterCard layout (.sep, Himyan)
	//     RID(5) || CAIdx(1) || 01 || KeyLen(1) || ExpLen(1) || Modulus(N) || Exp
	//        || Signature(N)
	//     recovered = 6A || 10 || RID || Expiry(2) || Serial(3) || 01 || 01
	//                 || KeyLen(1) || 01 || ModulusLeft(N-37) || Hash(20) || BC
	public static class CaRecordParser
	{
		public static ParsedCaRecord Parse(byte[] data)
		{
			if (data == null || data.Length < 40)
				throw new InvalidDataException("File is too short to be a CA public key record.");

			if (LooksLikeVisa(data)) return ParseVisa(data);
			if (LooksLikeMasterCard(data)) return ParseMasterCard(data);

			throw new InvalidDataException(
				"Unrecognised CA record. Expected a Visa-format record (starts with 20, " +
				"e.g. .Vxx / .Cxx) or a MasterCard-format record (starts with the RID, e.g. .sep).");
		}

		// ── Layout detection (by structure, not file extension) ──────────
		private static bool LooksLikeVisa(byte[] d)
		{
			if (d[0] != 0x20 || d.Length < 15) return false;
			int n = (d[5] << 8) | d[6];
			int expLen = d[8];
			return n >= 64 && expLen >= 1 && expLen <= 3
				&& d.Length == 1 + 4 + 2 + 1 + 1 + 5 + 1 + n + expLen + 20 + n;
		}

		private static bool LooksLikeMasterCard(byte[] d)
		{
			if (d.Length < 10 || (d[0] & 0xF0) != 0xA0) return false;
			int n = d[7];
			int expLen = d[8];
			return n >= 64 && expLen >= 1 && expLen <= 3
				&& d.Length == 5 + 1 + 1 + 1 + 1 + n + expLen + n;
		}

		// ── Visa layout ──────────────────────────────────────────────────
		private static ParsedCaRecord ParseVisa(byte[] d)
		{
			int n = (d[5] << 8) | d[6];
			int expLen = d[8];
			int p = 9;

			var r = new ParsedCaRecord
			{
				Format = "Visa",
				ServiceId = Hex(d, 1, 4),
				KeyLengthBytes = n,
				Rid = Hex(d, p, 5),
				CaIndex = Hex(d, p + 5, 1)
			};
			p += 6;
			r.ModulusHex = Hex(d, p, n); p += n;
			r.ExponentHex = Hex(d, p, expLen); p += expLen;
			r.FileHashHex = Hex(d, p, 20); p += 20;
			r.SignatureHex = Hex(d, p, n);

			// Clear hash = SHA-1( RID || CAIdx || Modulus || Exponent )
			r.ComputedHashHex = Sha1Hex(r.Rid + r.CaIndex + r.ModulusHex + r.ExponentHex);
			r.FileHashValid = Same(r.FileHashHex, r.ComputedHashHex);
			if (!r.FileHashValid)
				r.Problems.Add("Hash stored in the file does not match SHA-1(RID || CA Index || Modulus || Exponent).");

			byte[] rec = Recover(r, n);
			if (rec.Length == n && n > 37)
			{
				int left = n - 37;
				r.Expiry = Hex(rec, 11, 2);
				r.EmbeddedHashHex = Hex(rec, n - 20, 20);

				bool header = rec[0] == 0x21;
				bool echo = Same(Hex(rec, 1, 4), r.ServiceId)
						 && Same(Hex(rec, 5, 5), r.Rid)
						 && Same(Hex(rec, 10, 1), r.CaIndex)
						 && Same(Hex(rec, 14, left), r.ModulusHex.Substring(0, left * 2));
				r.StructureValid = header && echo;
				if (!header) r.Problems.Add("Recovered block does not start with 21: the signature was not made with this key.");
				else if (!echo) r.Problems.Add("Fields inside the signature do not match the fields stored in clear.");

				r.HashValid = Same(r.EmbeddedHashHex, r.ComputedHashHex);
				if (r.StructureValid && !r.HashValid)
					r.Problems.Add("Hash inside the signature does not match the recomputed hash.");
			}
			return r;
		}

		// ── MasterCard layout ────────────────────────────────────────────
		private static ParsedCaRecord ParseMasterCard(byte[] d)
		{
			int n = d[7];
			int expLen = d[8];
			int p = 9;

			var r = new ParsedCaRecord
			{
				Format = "MasterCard",
				Rid = Hex(d, 0, 5),
				CaIndex = Hex(d, 5, 1),
				KeyLengthBytes = n
			};
			r.ModulusHex = Hex(d, p, n); p += n;
			r.ExponentHex = Hex(d, p, expLen); p += expLen;
			r.SignatureHex = Hex(d, p, n);

			byte[] rec = Recover(r, n);
			if (rec.Length == n && n > 37)
			{
				int left = n - 37;
				r.Expiry = Hex(rec, 7, 2);
				r.CertSerial = Hex(rec, 9, 3);
				r.EmbeddedHashHex = Hex(rec, n - 21, 20);

				bool frame = rec[0] == 0x6A && rec[1] == 0x10 && rec[n - 1] == 0xBC;
				bool echo = Same(Hex(rec, 2, 5), r.Rid)
						 && rec[14] == (byte)n
						 && Same(Hex(rec, 16, left), r.ModulusHex.Substring(0, left * 2));
				r.StructureValid = frame && echo;
				if (!frame) r.Problems.Add("Recovered block is not framed 6A 10 … BC: the signature was not made with this key.");
				else if (!echo) r.Problems.Add("Fields inside the signature do not match the fields stored in clear.");

				// Hash = SHA-1( 10 || RID || Expiry || Serial || 01 || 01 || KeyLen || 01 || Modulus || Exp )
				r.ComputedHashHex = Sha1Hex(
					"10" + r.Rid + r.Expiry + r.CertSerial + "01" + "01" +
					n.ToString("X2") + "01" + r.ModulusHex + r.ExponentHex);
				r.HashValid = Same(r.EmbeddedHashHex, r.ComputedHashHex);
				if (r.StructureValid && !r.HashValid)
					r.Problems.Add("Hash inside the signature does not match the recomputed hash.");
			}
			return r;
		}

		// ── Helpers ──────────────────────────────────────────────────────
		// Raw RSA public operation: signature ^ e mod n, left-padded to N bytes.
		private static byte[] Recover(ParsedCaRecord r, int n)
		{
			var mod = new BigInteger(FromHex(r.ModulusHex), isUnsigned: true, isBigEndian: true);
			var exp = new BigInteger(FromHex(r.ExponentHex), isUnsigned: true, isBigEndian: true);
			var sig = new BigInteger(FromHex(r.SignatureHex), isUnsigned: true, isBigEndian: true);

			if (mod.IsZero || sig >= mod)
			{
				r.Problems.Add("Signature is not smaller than the modulus, so it cannot be verified.");
				return Array.Empty<byte>();
			}

			byte[] raw = BigInteger.ModPow(sig, exp, mod).ToByteArray(isUnsigned: true, isBigEndian: true);
			if (raw.Length > n) return Array.Empty<byte>();

			var padded = new byte[n];
			Buffer.BlockCopy(raw, 0, padded, n - raw.Length, raw.Length);
			r.RecoveredHex = Hex(padded, 0, n);
			return padded;
		}

		private static string Sha1Hex(string hex) => Hex(SHA1.HashData(FromHex(hex)));

		private static bool Same(string a, string b) =>
			string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

		private static string Hex(byte[] d) => Hex(d, 0, d.Length);

		private static string Hex(byte[] d, int offset, int count)
		{
			var sb = new StringBuilder(count * 2);
			for (int i = 0; i < count; i++) sb.Append(d[offset + i].ToString("X2"));
			return sb.ToString();
		}

		private static byte[] FromHex(string hex)
		{
			var bytes = new byte[hex.Length / 2];
			for (int i = 0; i < bytes.Length; i++)
				bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
			return bytes;
		}
	}
}
