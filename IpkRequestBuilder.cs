using System;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace TLV_Parser
{
	public sealed class IpkRequestInputs
	{
		public string Scheme = "";
		public string Rid = "";            // informational: not part of either request format
		public string CaIndex = "";        // informational: the CA adds it when signing
		public string Bin = "";            // 6 to 8 digits
		public string Expiry = "";         // MMYY
		public int LengthBits;
		public string ExponentHex = "03";  // "03" or "010001"
		public string Tracking = "";       // Visa layout: 6 digits from the user. MasterCard layout: optional, generated if empty
		public string IpkIndex = "";       // MasterCard layout: optional, generated if empty
		public string ServiceId = "";      // 8 hex chars; Visa-format schemes only
	}

	public sealed class IpkRequestResult
	{
		public string Format = "";         // "Visa", "MasterCard" or "Jaywan" (modulus only)
		public string Scheme = "", Rid = "", CaIndex = "", Bin = "", BinField = "", Expiry = "";
		public string ServiceId = "";      // Visa format
		public string Reference = "";      // tracking number / certificate serial; empty for Jaywan
		public string IpkIndex = "";       // MasterCard layout: issuer-side IPK file index
		public int LengthBits, LengthBytes;
		public string ModulusHex = "", ExponentHex = "", PrivateExponentHex = "";
		public string HashInputHex = "", HashHex = "", PlainHex = "", SelfSignedHex = "";
		public string RequestHex = "";     // the request exactly as laid out in the file
		public byte[] FileBytes = Array.Empty<byte>();   // what Export writes
		public string FileName = "";

		// MasterCard layout only: the companion .hip hash file.
		public string HashFileHashHex = "", HashFileHex = "", HashFileName = "";
		public byte[] HashFileBytes = Array.Empty<byte>();
	}

	// ── ISSUER PUBLIC KEY REQUEST BUILDER ────────────────────────────────
	// Generates an issuer RSA key pair and the self-signed request a scheme CA
	// takes as input. Both layouts and both hash definitions were checked
	// against the worked examples in the Visa / MasterCard IPK signing notes.
	//
	//   Visa layout (Visa, UnionPay, Maal) — binary file
	//     22 || N || Modulus || ExpLen || Exp || Tracking(3) || SelfSigned(N)
	//     plain = 23 || SvcID(4) || 02 || BIN(4) || Expiry(2) || Tracking(3) || 01 || 01
	//             || N || ExpLen || ModulusLeft || Exp || Hash(20)
	//     hash  = SHA-1( plain without the hash )          [leftmost part only]
	//
	//   MasterCard layout (MasterCard, Himyan) — binary 1-<Index>.sip + 1-<Index>.hip
	//   Per "MChip IPK Process" (IPK Request Creation); byte-checked against its
	//   sample pair 1-0000B1.sip / 1-0000B1.hip.
	//     sip   = BIN(4) || Index(3) || 01 || N || ExpLen || Modulus || Exp || SelfSigned(N)
	//     hip   = BIN(4) || Index(3) || 01 || SHA-1( BIN || Index || Modulus || Exp )
	//     plain = 6A || 11 || BIN(4) || Expiry(2) || Serial(3) || 01 || 01 || N || ExpLen
	//             || ModulusLeft(N-36) || Hash(20) || BC
	//     hash  = SHA-1( 11 || BIN || Expiry || Serial || 01 || 01 || N || ExpLen
	//                    || full Modulus || Exp )
	//     Index  = issuer-side IPK file index; Serial = certificate serial. Both generated.
	//
	//   Modulus-only layout (Jaywan) — binary file named <BIN>.bin
	//     Modulus(N)            the raw public modulus and nothing else, as in
	//                           the scheme's sample request (240 bytes, 1920 bits)
	public static class IpkRequestBuilder
	{
		// Which request layout a scheme uses.
		public static bool UsesVisaLayout(string scheme) =>
			scheme == "Visa" || scheme == "UnionPay" || scheme == "Maal";

		public static bool UsesMasterCardLayout(string scheme) =>
			scheme == "MasterCard" || scheme == "Himyan";

		// Only the Visa layout takes a tracking number from the user (Visa,
		// UnionPay, Maal). The MasterCard layout's two 3-byte values are generated.
		public static bool UsesTracking(string scheme) => UsesVisaLayout(scheme);

		// Scheme BIN ranges: a Visa BIN starts with 4, a MasterCard BIN with 5.
		// Returns null when the scheme has no such rule.
		public static char? RequiredBinPrefix(string scheme) => scheme switch
		{
			"Visa"       => '4',
			"MasterCard" => '5',
			_            => null
		};

		public static bool BinMatchesScheme(string scheme, string bin)
		{
			char? prefix = RequiredBinPrefix(scheme);
			return prefix == null || (!string.IsNullOrEmpty(bin) && bin[0] == prefix);
		}

		// Schemes whose request is nothing but the issuer public modulus.
		public static bool UsesModulusOnly(string scheme) => scheme == "Jaywan";

		// BIN is 6 to 8 digits, held in 4 bytes and right-padded with F.
		public static string BinField(string bin) => (bin ?? "").Trim().PadRight(8, 'F');

		public static IpkRequestResult Create(IpkRequestInputs i)
		{
			int n = i.LengthBits / 8;
			BigInteger e = new BigInteger(FromHex(i.ExponentHex), isUnsigned: true, isBigEndian: true);
			var (mod, d) = GenerateKey(i.LengthBits, e);

			var r = new IpkRequestResult
			{
				Scheme = i.Scheme, Rid = i.Rid, CaIndex = i.CaIndex,
				Bin = i.Bin, BinField = BinField(i.Bin), Expiry = i.Expiry,
				LengthBits = i.LengthBits, LengthBytes = n,
				ModulusHex = FixedHex(mod, n),
				PrivateExponentHex = FixedHex(d, n),
				ExponentHex = i.ExponentHex.ToUpperInvariant()
			};

			if (UsesVisaLayout(i.Scheme)) BuildVisa(r, i, mod, d);
			else if (UsesModulusOnly(i.Scheme)) BuildModulusOnly(r);
			else BuildMasterCard(r, i, mod, d);
			return r;
		}

		// ── Visa layout ──────────────────────────────────────────────────
		private static void BuildVisa(IpkRequestResult r, IpkRequestInputs i, BigInteger mod, BigInteger d)
		{
			int n = r.LengthBytes, expLen = r.ExponentHex.Length / 2;
			r.Format = "Visa";
			r.ServiceId = i.ServiceId.ToUpperInvariant();
			r.Reference = i.Tracking.ToUpperInvariant();

			// 19 fixed bytes + exponent + 20-byte hash surround the leftmost part.
			int left = n - 19 - expLen - 20;
			string body =
				"23" + r.ServiceId + "02" + r.BinField + r.Expiry + r.Reference +
				"01" + "01" + n.ToString("X2") + expLen.ToString("X2") +
				r.ModulusHex.Substring(0, left * 2) + r.ExponentHex;

			r.HashInputHex = body;
			r.HashHex = VisaRequestHash(body);
			r.PlainHex = body + r.HashHex;
			r.SelfSignedHex = Sign(r.PlainHex, d, mod, n);

			r.RequestHex =
				"22" + n.ToString("X2") + r.ModulusHex +
				expLen.ToString("X2") + r.ExponentHex + r.Reference + r.SelfSignedHex;
			r.FileBytes = FromHex(r.RequestHex);
			r.FileName = $"IPKREQ_{r.Bin}_{r.Reference}.inp";
		}

		// ── Modulus-only layout (Jaywan) ─────────────────────────────────
		// The file is the raw public modulus, N bytes, nothing else: no header,
		// no exponent, no self-signature. Named after the BIN (e.g. 654321.bin).
		// Matches the scheme sample: 240 bytes of binary for a 1920-bit key.
		private static void BuildModulusOnly(IpkRequestResult r)
		{
			r.Format = "Jaywan";
			r.RequestHex = r.ModulusHex;
			r.FileBytes = FromHex(r.ModulusHex);
			r.FileName = $"{r.Bin}.bin";
		}

		// ── MasterCard layout ────────────────────────────────────────────
		// Follows "MChip IPK Process" (IPK Request Creation) and is byte-checked
		// against its sample pair 1-0000B1.sip / 1-0000B1.hip. Two different
		// 3-byte values are involved:
		//   IPK file index  issuer-side file reference; clear header, .hip, file names
		//   certificate serial  signed block only (the document's "tracking no.")
		// Both are generated here; the form does not ask for either.
		private static void BuildMasterCard(IpkRequestResult r, IpkRequestInputs i, BigInteger mod, BigInteger d)
		{
			int n = r.LengthBytes;
			r.Format = "MasterCard";
			// Neither value is asked of the user: both are generated, like the CA
			// tab's certificate serial. A caller may still supply them (the tests do,
			// to reproduce the document's worked example).
			r.Reference = string.IsNullOrEmpty(i.Tracking) ? NewSerial() : i.Tracking.ToUpperInvariant();
			r.IpkIndex = string.IsNullOrEmpty(i.IpkIndex) ? NewSerial() : i.IpkIndex.ToUpperInvariant();

			// Part 2 + 3 + 4: the block the issuer signs with its private key.
			r.HashInputHex = MasterCardHashInput(r.BinField, r.Expiry, r.Reference, r.ModulusHex, r.ExponentHex);
			r.HashHex = MasterCardRequestHash(r.HashInputHex);
			r.PlainHex = MasterCardPlain(r.BinField, r.Expiry, r.Reference, r.ModulusHex, r.ExponentHex);
			r.SelfSignedHex = Sign(r.PlainHex, d, mod, n);

			// Part 1 (clear) followed by the signed block: the binary .sip file.
			r.RequestHex = MasterCardClearHeader(r.BinField, r.IpkIndex, r.ModulusHex, r.ExponentHex) + r.SelfSignedHex;
			r.FileBytes = FromHex(r.RequestHex);
			r.FileName = $"1-{r.IpkIndex}.sip";

			// Companion hash file: BIN || Index || 01 || SHA-1(BIN || Index || Modulus || Exp)
			r.HashFileHashHex = MasterCardHipHash(r.BinField, r.IpkIndex, r.ModulusHex, r.ExponentHex);
			r.HashFileHex = r.BinField + r.IpkIndex + "01" + r.HashFileHashHex;
			r.HashFileBytes = FromHex(r.HashFileHex);
			r.HashFileName = $"1-{r.IpkIndex}.hip";
		}

		// 3-byte reference as 6 decimal digits (also valid hex), 000000 to 999999.
		private static string NewSerial() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

		// Part 1:  BIN(4) || Index(3) || 01 || N || ExpLen || Modulus || Exp
		public static string MasterCardClearHeader(string binField, string ipkIndex, string modulusHex, string exponentHex) =>
			binField + ipkIndex + "01" + (modulusHex.Length / 2).ToString("X2") +
			(exponentHex.Length / 2).ToString("X2") + modulusHex + exponentHex;

		// Part 3 input:  11 || BIN || Expiry || Serial || 01 || 01 || N || ExpLen || Modulus || Exp
		public static string MasterCardHashInput(string binField, string expiry, string serial, string modulusHex, string exponentHex) =>
			"11" + binField + expiry + serial + "01" + "01" +
			(modulusHex.Length / 2).ToString("X2") + (exponentHex.Length / 2).ToString("X2") +
			modulusHex + exponentHex;

		// Parts 2-4:  6A || 11 || BIN || Expiry || Serial || 01 || 01 || N || ExpLen
		//             || ModulusLeft(N-36) || Hash(20) || BC
		public static string MasterCardPlain(string binField, string expiry, string serial, string modulusHex, string exponentHex)
		{
			int n = modulusHex.Length / 2;
			string hash = MasterCardRequestHash(MasterCardHashInput(binField, expiry, serial, modulusHex, exponentHex));
			return "6A" + "11" + binField + expiry + serial + "01" + "01" +
				   n.ToString("X2") + (exponentHex.Length / 2).ToString("X2") +
				   modulusHex.Substring(0, (n - 36) * 2) + hash + "BC";
		}

		public static string MasterCardHipHash(string binField, string ipkIndex, string modulusHex, string exponentHex) =>
			Sha1Hex(binField + ipkIndex + modulusHex + exponentHex);

		// ── Hashes (known-answer tested against the signing notes) ───────
		public static string VisaRequestHash(string plainWithoutHashHex) => Sha1Hex(plainWithoutHashHex);
		public static string MasterCardRequestHash(string formatThroughExponentHex) => Sha1Hex(formatThroughExponentHex);

		// Recovers the self-signed block with the public key: what a CA does
		// first when it receives the request.
		public static string Recover(string selfSignedHex, string modulusHex, string exponentHex)
		{
			var mod = new BigInteger(FromHex(modulusHex), isUnsigned: true, isBigEndian: true);
			var exp = new BigInteger(FromHex(exponentHex), isUnsigned: true, isBigEndian: true);
			var sig = new BigInteger(FromHex(selfSignedHex), isUnsigned: true, isBigEndian: true);
			return FixedHex(BigInteger.ModPow(sig, exp, mod), modulusHex.Length / 2);
		}

		private static string Sign(string plainHex, BigInteger d, BigInteger mod, int n)
		{
			var plain = new BigInteger(FromHex(plainHex), isUnsigned: true, isBigEndian: true);
			return FixedHex(BigInteger.ModPow(plain, d, mod), n);
		}

		// ── RSA key generation for any byte length and exponent ──────────
		// The Windows provider only makes keys in 64-bit steps, but issuer keys
		// are often odd sizes (the Visa sample is 247 bytes = 1976 bits), so
		// primes are generated here. The modulus is exactly keyBits long.
		public static (BigInteger N, BigInteger D) GenerateKey(int keyBits, BigInteger e)
		{
			int pBits = (keyBits + 1) / 2, qBits = keyBits - pBits;
			for (int attempt = 0; attempt < 64; attempt++)
			{
				BigInteger p = GeneratePrime(pBits, e);
				BigInteger q = GeneratePrime(qBits, e);
				if (p == q) continue;

				BigInteger n = p * q;
				if (n.GetBitLength() != keyBits) continue;

				BigInteger phi = (p - 1) * (q - 1);
				return (n, ModInverse(e, phi));
			}
			throw new CryptographicException($"Could not generate a {keyBits}-bit key.");
		}

		private static readonly int[] SmallPrimes =
			Enumerable.Range(3, 2000).Where(x => x % 2 == 1 && Enumerable.Range(2, (int)Math.Sqrt(x)).All(k => x % k != 0 || k == x)).ToArray();

		private static BigInteger GeneratePrime(int bits, BigInteger e)
		{
			var buf = new byte[(bits + 7) / 8];
			while (true)
			{
				RandomNumberGenerator.Fill(buf);
				var c = new BigInteger(buf, isUnsigned: true, isBigEndian: true);
				c &= (BigInteger.One << bits) - 1;
				c |= BigInteger.One << (bits - 1);   // exact length...
				c |= BigInteger.One << (bits - 2);   // ...and a product of full length
				c |= BigInteger.One;                 // odd

				if (SmallPrimes.Any(sp => c % sp == 0)) continue;
				if (BigInteger.GreatestCommonDivisor(e, c - 1) != BigInteger.One) continue;
				if (IsProbablePrime(c, 24)) return c;
			}
		}

		private static bool IsProbablePrime(BigInteger n, int rounds)
		{
			BigInteger d = n - 1;
			int s = 0;
			while (d.IsEven) { d >>= 1; s++; }

			var buf = new byte[n.GetByteCount(isUnsigned: true)];
			for (int i = 0; i < rounds; i++)
			{
				BigInteger a;
				do
				{
					RandomNumberGenerator.Fill(buf);
					a = new BigInteger(buf, isUnsigned: true, isBigEndian: true) % (n - 3) + 2;
				} while (a < 2);

				BigInteger x = BigInteger.ModPow(a, d, n);
				if (x == 1 || x == n - 1) continue;

				bool composite = true;
				for (int r = 1; r < s; r++)
				{
					x = BigInteger.ModPow(x, 2, n);
					if (x == n - 1) { composite = false; break; }
				}
				if (composite) return false;
			}
			return true;
		}

		private static BigInteger ModInverse(BigInteger a, BigInteger m)
		{
			BigInteger g = m, x = 0, y = 1, b = a % m;
			while (b != 0)
			{
				BigInteger q = g / b;
				(g, b) = (b, g - q * b);
				(x, y) = (y, x - q * y);
			}
			return (x % m + m) % m;
		}

		// ── Hex helpers ──────────────────────────────────────────────────
		private static string Sha1Hex(string hex) => ToHex(SHA1.HashData(FromHex(hex)));

		private static string FixedHex(BigInteger v, int byteLen)
		{
			byte[] raw = v.ToByteArray(isUnsigned: true, isBigEndian: true);
			if (raw.Length > byteLen) throw new CryptographicException("Value does not fit the key length.");
			var padded = new byte[byteLen];
			Buffer.BlockCopy(raw, 0, padded, byteLen - raw.Length, raw.Length);
			return ToHex(padded);
		}

		private static string ToHex(byte[] d)
		{
			var sb = new StringBuilder(d.Length * 2);
			foreach (byte b in d) sb.Append(b.ToString("X2"));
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
