using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TLV_Parser
{
	// ── EMV SYMMETRIC CRYPTOGRAPHY ───────────────────────────────────────
	// Master key derivation (EMV Book 2 A1.4), common session keys (A1.3),
	// application cryptogram MAC (A1.2 / ISO 9797-1 alg 3), ARPC (8.2) and
	// the Visa CVV. Known-answer tested: session keys against the worked
	// examples in "EMV Key Types and Derivation", CVV against the Visa test
	// CVK guide. Hex in, hex out; test keys only.
	public static class EmvCrypto
	{
		// ── Primitives ───────────────────────────────────────────────────
		public static byte[] TripleDes(byte[] key, byte[] data, bool encrypt = true)
		{
			byte[] k = key.Length switch
			{
				8 => key.Concat(key).Concat(key).ToArray(),
				16 => key.Concat(key.Take(8)).ToArray(),
				24 => key,
				_ => throw new ArgumentException($"Invalid 3DES key length: {key.Length} bytes")
			};
			using var tdes = TripleDES.Create();
			tdes.Mode = CipherMode.ECB; tdes.Padding = PaddingMode.None; tdes.Key = k;
			using var t = encrypt ? tdes.CreateEncryptor() : tdes.CreateDecryptor();
			return t.TransformFinalBlock(data, 0, data.Length);
		}

		public static byte[] Des(byte[] key8, byte[] block8, bool encrypt = true)
		{
			using var des = DES.Create();
			des.Mode = CipherMode.ECB; des.Padding = PaddingMode.None; des.Key = key8;
			using var t = encrypt ? des.CreateEncryptor() : des.CreateDecryptor();
			return t.TransformFinalBlock(block8, 0, 8);
		}

		public static byte[] OddParity(byte[] key)
		{
			var o = new byte[key.Length];
			for (int i = 0; i < key.Length; i++)
			{
				int b = key[i] & 0xFE, bits = 0;
				for (int t = b; t != 0; t >>= 1) bits += t & 1;
				o[i] = (byte)(bits % 2 == 0 ? b | 1 : b);
			}
			return o;
		}

		public static byte[] Xor(byte[] a, byte[] b)
		{
			var o = new byte[a.Length];
			for (int i = 0; i < a.Length; i++) o[i] = (byte)(a[i] ^ b[i]);
			return o;
		}

		// Key check value: leftmost 3 bytes of 3DES(key)[00…00]. The provider
		// refuses DES weak keys; report that rather than fail the whole run.
		public static string Kcv(string keyHex)
		{
			try { return HexUtil.Hex(TripleDes(HexUtil.Bytes(keyHex), new byte[8]), 0, 3); }
			catch (CryptographicException) { return "WEAK-KEY"; }
		}

		// ── ICC master key (EMV Book 2 A1.4) ─────────────────────────────
		// Option A for PANs up to 16 digits: Y = rightmost 16 digits of PAN||PSN.
		// Option B for longer PANs: Y = first 16 decimalised digits of SHA-1(PAN||PSN).
		// MK = parity( 3DES(IMK)[Y] || 3DES(IMK)[Y xor FF..FF] ).
		public static string DerivationInput(string pan, string psn)
		{
			string digits = pan.TrimEnd('F', 'f') + (string.IsNullOrEmpty(psn) ? "00" : psn.PadLeft(2, '0'));
			if (pan.TrimEnd('F', 'f').Length <= 16)
				return digits.Length >= 16 ? digits.Substring(digits.Length - 16) : digits.PadLeft(16, '0');

			// Option B: SHA-1 over the BCD digits (padded on the right with 0 if odd),
			// decimalised: digits 0-9 first, then A-F mapped to 0-5.
			string bcd = digits.Length % 2 == 1 ? digits + "0" : digits;
			string hash = HexUtil.Hex(SHA1.HashData(HexUtil.Bytes(bcd)));
			string dec = new string(hash.Where(char.IsDigit).ToArray()) +
						 new string(hash.Where(c => c >= 'A' && c <= 'F').Select(c => (char)('0' + (c - 'A'))).ToArray());
			return dec.Substring(0, 16);
		}

		public static string DeriveMasterKey(string pan, string psn, string imkHex)
		{
			byte[] y = HexUtil.Bytes(DerivationInput(pan, psn));
			byte[] imk = HexUtil.Bytes(imkHex);
			byte[] zl = TripleDes(imk, y);
			byte[] zr = TripleDes(imk, Xor(y, Enumerable.Repeat((byte)0xFF, 8).ToArray()));
			return HexUtil.Hex(OddParity(zl.Concat(zr).ToArray()));
		}

		// ── Common session key (EMV Book 2 A1.3.1) ───────────────────────
		// SK = 3DES(MK)[R with byte 2 = F0] || 3DES(MK)[R with byte 2 = 0F].
		public static string DeriveSessionKey(string mkHex, string rHex16)
		{
			byte[] r = HexUtil.Bytes(rHex16);
			byte[] f1 = (byte[])r.Clone(); f1[2] = 0xF0;
			byte[] f2 = (byte[])r.Clone(); f2[2] = 0x0F;
			byte[] mk = HexUtil.Bytes(mkHex);
			return HexUtil.Hex(TripleDes(mk, f1).Concat(TripleDes(mk, f2)).ToArray());
		}

		// R for the application cryptogram: ATC || 00 00 00 00 00 00.
		public static string SessionKeyForAc(string mkHex, string atcHex4) =>
			DeriveSessionKey(mkHex, atcHex4.PadLeft(4, '0') + "000000000000");

		// R for secure messaging: the ARQC of the first GENERATE AC.
		public static string SessionKeyForScript(string mkHex, string arqcHex16) =>
			DeriveSessionKey(mkHex, arqcHex16);

		// M/Chip style diversification: ATC || 00 00 || unpredictable number.
		public static string SessionKeyForAcWithUn(string mkHex, string atcHex4, string unHex8) =>
			DeriveSessionKey(mkHex, atcHex4.PadLeft(4, '0') + "0000" + unHex8.PadLeft(8, '0'));

		// UnionPay UICS / PBOC: SK = 3DES(MK)[00..00 || ATC] || 3DES(MK)[00..00 || ~ATC].
		// Pinned by the known-answer test taken from a UL EMV PVT trace (UnionPayKnownAnswerTests).
		public static string SessionKeyForAcUnionPay(string mkHex, string atcHex4)
		{
			string atc = atcHex4.PadLeft(4, '0');
			string inv = (Convert.ToInt32(atc, 16) ^ 0xFFFF).ToString("X4");
			byte[] mk = HexUtil.Bytes(mkHex);
			return HexUtil.Hex(TripleDes(mk, HexUtil.Bytes("000000000000" + atc)).Concat(TripleDes(mk, HexUtil.Bytes("000000000000" + inv))).ToArray());
		}

		// ── Issuer script MAC input (EMV Book 2 §9.2.1, VIS, M/Chip) ────────
		// EMV: command header (CLA INS P1 P2 Lc) || ATC || ARQC || command data.
		// Legacy: ATC || ARQC || header || data, the order this tool used before
		// 2026-10-26, kept for a card that was personalised to expect it.
		public enum ScriptMacOrder { Emv, Legacy }

		public static string ScriptMacInput(string header, string atc, string arqc, string data, ScriptMacOrder order) =>
			order == ScriptMacOrder.Legacy ? atc + arqc + header + data : header + atc + arqc + data;

		public static string ScriptMacOrderText(ScriptMacOrder order) =>
			order == ScriptMacOrder.Legacy ? "ATC || ARQC || header || data (legacy)" : "header || ATC || ARQC || data (EMV)";

		// ── MAC (ISO/IEC 9797-1 algorithm 3, EMV Book 2 A1.2.1) ──────────
		// DES-CBC with the left key half over every block, the last block
		// then decrypted with the right half and encrypted with the left.
		// padMethod2: append 80 then 00s (EMV); otherwise 00s only (Visa CVN 10).
		public static string Mac(string keyHex16, string dataHex, bool padMethod2 = true, int macBytes = 8)
		{
			string d = dataHex + (padMethod2 ? "80" : "");
			while (d.Length % 16 != 0) d += "00";
			byte[] data = HexUtil.Bytes(d);
			byte[] kl = HexUtil.Bytes(keyHex16.Substring(0, 16)), kr = HexUtil.Bytes(keyHex16.Substring(16, 16));

			var h = new byte[8];
			for (int i = 0; i < data.Length; i += 8)
				h = Des(kl, Xor(h, data.Skip(i).Take(8).ToArray()));
			h = Des(kl, Des(kr, h, encrypt: false));
			return HexUtil.Hex(h, 0, macBytes);
		}

		// ── Application cryptogram methods ───────────────────────────────
		public enum AcMethod { VisaCvn10, VisaCvn18, EmvCsk, MChip, UnionPay }

		public static AcMethod ParseMethod(string? s) => (s ?? "").Trim().ToUpperInvariant() switch
		{
			"10" or "CVN10" or "VISA10" => AcMethod.VisaCvn10,
			"18" or "CVN18" or "VISA18" => AcMethod.VisaCvn18,
			"MCHIP" or "MC" or "M/CHIP" => AcMethod.MChip,
			"UNIONPAY" or "UPI" or "UICS" or "PBOC" => AcMethod.UnionPay,
			_ => AcMethod.EmvCsk
		};

		public static string MethodName(AcMethod m) => m switch
		{
			AcMethod.VisaCvn10 => "Visa CVN 10 (MK, zero padding)",
			AcMethod.VisaCvn18 => "Visa CVN 18 (EMV common session key)",
			AcMethod.MChip => "M/Chip (session key from ATC + UN)",
			AcMethod.UnionPay => "UnionPay UICS (PBOC session key from ATC)",
			_ => "EMV common session key (Book 2)"
		};

		// The key the cryptogram is computed with, per method.
		public static string AcKey(AcMethod m, string mkHex, string atcHex4, string unHex8) => m switch
		{
			AcMethod.VisaCvn10 => mkHex,
			AcMethod.MChip => SessionKeyForAcWithUn(mkHex, atcHex4, unHex8),
			AcMethod.UnionPay => SessionKeyForAcUnionPay(mkHex, atcHex4),
			_ => SessionKeyForAc(mkHex, atcHex4)
		};

		public static string Arqc(AcMethod m, string mkHex, string atcHex4, string unHex8, string dataHex) =>
			Mac(AcKey(m, mkHex, atcHex4, unHex8), dataHex, padMethod2: m != AcMethod.VisaCvn10);

		// ARPC method 1: 3DES(SK)[ ARQC xor (ARC || 00 00 00 00 00 00) ]
		public static string ArpcMethod1(string keyHex16, string arqcHex, string arcAscii2)
			=> ArpcMethod1Hex(keyHex16, arqcHex, HexUtil.Hex(Encoding.ASCII.GetBytes(arcAscii2.PadRight(2))));

		// Method 1 with the response code given as bytes: the ASCII ARC for EMV
		// and Visa, or the 2-byte binary ARPC response code M/Chip uses.
		public static string ArpcMethod1Hex(string keyHex16, string arqcHex, string responseCodeHex)
		{
			string rc = responseCodeHex.PadRight(16, '0');
			return HexUtil.Hex(TripleDes(HexUtil.Bytes(keyHex16), Xor(HexUtil.Bytes(arqcHex), HexUtil.Bytes(rc))));
		}

		// ARPC method 2: 4-byte MAC over ARQC || CSU || proprietary authentication data.
		public static string ArpcMethod2(string keyHex16, string arqcHex, string csuHex8, string proprietaryHex = "") =>
			Mac(keyHex16, arqcHex + csuHex8 + proprietaryHex, padMethod2: true, macBytes: 4);

		// ── Visa CVV / iCVV / CVV2 ───────────────────────────────────────
		// Input PAN || expiry (YYMM for CVV1 and iCVV, MMYY for CVV2) || service
		// code, zero-padded to 32 hex digits; DES chain with CVKa / CVKb; then
		// decimalise: digits first, A-F as 0-5; CVV = first 3.
		public static string Cvv(string pan, string expiry4, string serviceCode3, string cvkHex32)
		{
			byte[] ka = HexUtil.Bytes(cvkHex32.Substring(0, 16)), kb = HexUtil.Bytes(cvkHex32.Substring(16, 16));
			string data = (pan.TrimEnd('F', 'f') + expiry4 + serviceCode3).PadRight(32, '0');
			byte[] b1 = HexUtil.Bytes(data.Substring(0, 16)), b2 = HexUtil.Bytes(data.Substring(16, 16));
			byte[] t = Des(ka, b1);
			t = Des(ka, Xor(t, b2));
			t = Des(kb, t, encrypt: false);
			t = Des(ka, t);
			string hex = HexUtil.Hex(t);
			string dec = new string(hex.Where(char.IsDigit).ToArray()) +
						 new string(hex.Where(c => c >= 'A' && c <= 'F').Select(c => (char)('0' + (c - 'A'))).ToArray());
			return dec.Substring(0, 3);
		}

		// ── Visa PVV (PIN Verification Value) ────────────────────────────
		// TSP = the 11 rightmost PAN digits without the check digit || PVKI ||
		// the 4 leftmost PIN digits; 3DES under the PVK; decimalise as for the
		// CVV (digits first, then A-F as 0-5); PVV = first 4 digits.
		public static string Pvv(string pan, char pvki, string pin, string pvkHex32)
		{
			string p = pan.TrimEnd('F', 'f');
			string body = p.Substring(0, p.Length - 1);
			string tsp = body.Substring(Math.Max(0, body.Length - 11)).PadLeft(11, '0') + pvki + pin.Substring(0, 4);
			string hex = HexUtil.Hex(TripleDes(HexUtil.Bytes(pvkHex32), HexUtil.Bytes(tsp)));
			string dec = new string(hex.Where(char.IsDigit).ToArray()) +
						 new string(hex.Where(c => c >= 'A' && c <= 'F').Select(c => (char)('0' + (c - 'A'))).ToArray());
			return dec.Substring(0, 4);
		}
	}
}
