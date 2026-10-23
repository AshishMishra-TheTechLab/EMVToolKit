using System;
using System.Collections.Generic;
using System.Numerics;

namespace TLV_Parser
{
	public sealed class RsaPublicKey
	{
		public string ModulusHex = "";
		public string ExponentHex = "03";
		public string Expiry = "";   // MMYY, for a CA key whose expiry is known (published by the scheme); empty otherwise
		public int Bytes => ModulusHex.Length / 2;
	}

	// One recovered certificate with every check that was made on it.
	public sealed class CertCheck
	{
		public bool Verified;
		public string RecoveredHex = "";
		public string ExpectedHashHex = "";
		public string EmbeddedHashHex = "";
		public string Expiry = "";          // MMYY
		public string Serial = "";
		public string Identifier = "";      // issuer identifier / PAN in the cert
		public RsaPublicKey? Key;           // the public key the certificate certifies
		public readonly List<string> Lines = new();     // evidence, one per line
		public readonly List<string> Problems = new();
	}

	// ── EMV BOOK 2 CERTIFICATE VERIFICATION ─────────────────────────────
	// Issuer public key certificate (tag 90, §6.3), ICC public key certificate
	// (tag 9F46, §6.4) and signed static application data (tag 93, §5.4).
	// Builders for the same formats sit at the bottom: they exist so the test
	// suite can produce a complete synthetic chain and prove the verifiers.
	public static class EmvCertificates
	{
		// ── Issuer PK certificate (90) ───────────────────────────────────
		// Recovered: 6A 02 IssuerId(4) Expiry(2) Serial(3) 01 01 NI ExpLen
		//            IPK-leftmost(NCA-36) Hash(20) BC
		// Hash over: 02 .. ExpLen || full IPK modulus (with remainder 92) || exponent 9F32
		public static CertCheck VerifyIssuerCert(RsaPublicKey ca, string cert90, string remainder92, string exponent9F32, string pan)
		{
			var c = new CertCheck();
			int nca = ca.Bytes;
			if (cert90.Length / 2 != nca)
			{
				c.Problems.Add($"Issuer certificate is {cert90.Length / 2} bytes but the CA key is {nca} bytes.");
				return c;
			}

			string rec = Recover(cert90, ca);
			c.RecoveredHex = rec;
			c.Lines.Add($"Recovered with CA key ({nca * 8}-bit): header {rec.Substring(0, 2)}, format {rec.Substring(2, 2)}, trailer {rec.Substring(rec.Length - 2)}");
			if (!rec.StartsWith("6A02") || !rec.EndsWith("BC"))
			{
				c.Problems.Add("Recovered block is not framed 6A 02 … BC: the certificate was not signed by this CA key.");
				return c;
			}

			c.Identifier = rec.Substring(4, 8);
			c.Expiry = rec.Substring(12, 4);
			c.Serial = rec.Substring(16, 6);
			// 6A 02 | id(4) | expiry(2) | serial(3) | hash alg | pk alg | NI | expLen | leftmost…
			int ni = Convert.ToInt32(rec.Substring(26, 2), 16);
			int expLen = Convert.ToInt32(rec.Substring(28, 2), 16);
			string leftmost = rec.Substring(30, (nca - 36) * 2);
			c.EmbeddedHashHex = rec.Substring(rec.Length - 42, 40);

			// Key field as it sits in the certificate: the full key padded with BB
			// when it fits (NI ≤ NCA − 36), otherwise the leftmost part with the
			// remainder (92) appended. The hash covers this field, padding included.
			bool padded = ni <= nca - 36;
			string keyField = padded ? leftmost : leftmost + remainder92;
			string modulus = padded ? leftmost.Substring(0, ni * 2) : leftmost + remainder92;
			if (modulus.Length / 2 != ni)
			{
				c.Problems.Add($"Issuer key length in the certificate is {ni} bytes but leftmost part + remainder (92) give {modulus.Length / 2}.");
				return c;
			}
			if (exponent9F32.Length / 2 != expLen)
				c.Problems.Add($"Exponent length in the certificate is {expLen} but tag 9F32 has {exponent9F32.Length / 2} bytes.");

			c.ExpectedHashHex = HexUtil.Sha1(rec.Substring(2, 28) + keyField + exponent9F32);   // 02 … expLen = 14 bytes, then the key field
			c.Lines.Add($"Issuer identifier {c.Identifier}, expiry {c.Expiry.Substring(0, 2)}/{c.Expiry.Substring(2)}, serial {c.Serial}, IPK {ni * 8}-bit");
			c.Lines.Add($"Hash expected  {c.ExpectedHashHex}");
			c.Lines.Add($"Hash embedded  {c.EmbeddedHashHex}");

			string panDigits = (pan ?? "").TrimEnd('F', 'f');
			string idDigits = c.Identifier.TrimEnd('F', 'f');
			if (idDigits.Length > 0 && panDigits.Length > 0 && !panDigits.StartsWith(idDigits))
				c.Problems.Add($"Issuer identifier {idDigits} is not the leftmost part of the PAN.");
			if (Expired(c.Expiry)) c.Problems.Add($"Issuer certificate expired {c.Expiry.Substring(0, 2)}/{c.Expiry.Substring(2)}.");

			c.Key = new RsaPublicKey { ModulusHex = modulus, ExponentHex = exponent9F32 };
			c.Verified = c.EmbeddedHashHex == c.ExpectedHashHex && c.Problems.Count == 0;
			if (c.EmbeddedHashHex != c.ExpectedHashHex) c.Problems.Add("Hash inside the issuer certificate does not match the recomputed hash.");
			return c;
		}

		// ── ICC PK certificate (9F46) ────────────────────────────────────
		// Recovered: 6A 04 PAN(10) Expiry(2) Serial(3) 01 01 NIC ExpLen
		//            ICC-leftmost(NI-42) Hash(20) BC
		// Hash over: 04 .. ExpLen || full ICC modulus (with 9F48) || exponent 9F47 || static data
		public static CertCheck VerifyIccCert(RsaPublicKey ipk, string cert9F46, string remainder9F48, string exponent9F47, string staticDataHex, string pan)
		{
			var c = new CertCheck();
			int ni = ipk.Bytes;
			if (cert9F46.Length / 2 != ni)
			{
				c.Problems.Add($"ICC certificate is {cert9F46.Length / 2} bytes but the issuer key is {ni} bytes.");
				return c;
			}

			string rec = Recover(cert9F46, ipk);
			c.RecoveredHex = rec;
			c.Lines.Add($"Recovered with issuer key ({ni * 8}-bit): header {rec.Substring(0, 2)}, format {rec.Substring(2, 2)}, trailer {rec.Substring(rec.Length - 2)}");
			if (!rec.StartsWith("6A04") || !rec.EndsWith("BC"))
			{
				c.Problems.Add("Recovered block is not framed 6A 04 … BC: the certificate was not signed by this issuer key.");
				return c;
			}

			c.Identifier = rec.Substring(4, 20);
			c.Expiry = rec.Substring(24, 4);
			c.Serial = rec.Substring(28, 6);
			// 6A 04 | PAN(10) | expiry(2) | serial(3) | hash alg | pk alg | NIC | expLen | leftmost…
			int nic = Convert.ToInt32(rec.Substring(38, 2), 16);
			int expLen = Convert.ToInt32(rec.Substring(40, 2), 16);
			string leftmost = rec.Substring(42, (ni - 42) * 2);
			c.EmbeddedHashHex = rec.Substring(rec.Length - 42, 40);

			// Key field as it sits in the certificate (EMV Book 2 Table 14): the
			// full ICC key padded with BB when NIC ≤ NI − 42, otherwise the leftmost
			// part with the remainder (9F48). The hash covers the field as stored,
			// padding included — a 1024-bit ICC key under a 1920-bit issuer key
			// hashes 70 bytes of BB after the modulus.
			bool padded = nic <= ni - 42;
			string keyField = padded ? leftmost : leftmost + remainder9F48;
			string modulus = padded ? leftmost.Substring(0, nic * 2) : leftmost + remainder9F48;
			if (modulus.Length / 2 != nic)
			{
				c.Problems.Add($"ICC key length in the certificate is {nic} bytes but leftmost part + remainder (9F48) give {modulus.Length / 2}.");
				return c;
			}
			if (exponent9F47.Length / 2 != expLen)
				c.Problems.Add($"Exponent length in the certificate is {expLen} but tag 9F47 has {exponent9F47.Length / 2} bytes.");

			c.ExpectedHashHex = HexUtil.Sha1(rec.Substring(2, 40) + keyField + exponent9F47 + staticDataHex);   // 04 … expLen = 20 bytes, then the key field
			c.Lines.Add($"PAN in certificate {c.Identifier.TrimEnd('F')}, expiry {c.Expiry.Substring(0, 2)}/{c.Expiry.Substring(2)}, serial {c.Serial}, ICC key {nic * 8}-bit");
			c.Lines.Add($"Static data covered: {staticDataHex.Length / 2} bytes");
			c.Lines.Add($"Hash expected  {c.ExpectedHashHex}");
			c.Lines.Add($"Hash embedded  {c.EmbeddedHashHex}");

			if (!string.Equals(c.Identifier.TrimEnd('F', 'f'), (pan ?? "").TrimEnd('F', 'f'), StringComparison.OrdinalIgnoreCase))
				c.Problems.Add("PAN inside the ICC certificate differs from tag 5A.");
			if (Expired(c.Expiry)) c.Problems.Add($"ICC certificate expired {c.Expiry.Substring(0, 2)}/{c.Expiry.Substring(2)}.");

			c.Key = new RsaPublicKey { ModulusHex = modulus, ExponentHex = exponent9F47 };
			c.Verified = c.EmbeddedHashHex == c.ExpectedHashHex && c.Problems.Count == 0;
			if (c.EmbeddedHashHex != c.ExpectedHashHex)
				c.Problems.Add("Hash inside the ICC certificate does not match: the ICC key, exponent or the signed static data changed after signing.");
			return c;
		}

		// ── Signed static application data (93) ─────────────────────────
		// Recovered: 6A 03 01 DAC(2) Pad BB…(NI-26) Hash(20) BC
		// Hash over: 03 01 DAC pad || static data
		public static CertCheck VerifySsad(RsaPublicKey ipk, string ssad93, string staticDataHex)
		{
			var c = new CertCheck();
			int ni = ipk.Bytes;
			if (ssad93.Length / 2 != ni)
			{
				c.Problems.Add($"Signed static data is {ssad93.Length / 2} bytes but the issuer key is {ni} bytes.");
				return c;
			}

			string rec = Recover(ssad93, ipk);
			c.RecoveredHex = rec;
			if (!rec.StartsWith("6A0301") || !rec.EndsWith("BC"))
			{
				c.Problems.Add("Recovered block is not framed 6A 03 01 … BC: not signed by this issuer key.");
				return c;
			}
			c.Identifier = rec.Substring(6, 4);   // data authentication code
			c.EmbeddedHashHex = rec.Substring(rec.Length - 42, 40);
			c.ExpectedHashHex = HexUtil.Sha1(rec.Substring(2, rec.Length - 44) + staticDataHex);
			c.Lines.Add($"Data authentication code {c.Identifier}; static data covered: {staticDataHex.Length / 2} bytes");
			c.Lines.Add($"Hash expected  {c.ExpectedHashHex}");
			c.Lines.Add($"Hash embedded  {c.EmbeddedHashHex}");
			c.Verified = c.EmbeddedHashHex == c.ExpectedHashHex;
			if (!c.Verified) c.Problems.Add("Hash inside the signed static data does not match the records the AFL marks as signed.");
			return c;
		}

		// ── Builders (test support and the future card simulator) ────────
		public static string BuildIssuerCert(string caModulus, string caPrivateExp, string issuerId8, string expiryMMYY,
			string serial6, string ipkModulus, string ipkExponent, out string remainder92)
		{
			int nca = caModulus.Length / 2, ni = ipkModulus.Length / 2;
			int left = Math.Min(ni, nca - 36);
			remainder92 = ni > left ? ipkModulus.Substring(left * 2) : "";
			string fields = "02" + issuerId8 + expiryMMYY + serial6 + "01" + "01" + ni.ToString("X2") + (ipkExponent.Length / 2).ToString("X2");
			string leftmost = ipkModulus.Substring(0, left * 2).PadRight((nca - 36) * 2, 'B');   // pad BB when the key is shorter
			string hash = HexUtil.Sha1(fields + leftmost + remainder92 + ipkExponent);          // hash covers the padded field
			string plain = "6A" + fields + leftmost + hash + "BC";
			return Sign(plain, caModulus, caPrivateExp);
		}

		public static string BuildIccCert(string ipkModulus, string ipkPrivateExp, string pan, string expiryMMYY, string serial6,
			string iccModulus, string iccExponent, string staticDataHex, out string remainder9F48)
		{
			int ni = ipkModulus.Length / 2, nic = iccModulus.Length / 2;
			int left = Math.Min(nic, ni - 42);
			remainder9F48 = nic > left ? iccModulus.Substring(left * 2) : "";
			string fields = "04" + pan.PadRight(20, 'F') + expiryMMYY + serial6 + "01" + "01" + nic.ToString("X2") + (iccExponent.Length / 2).ToString("X2");
			string leftmost = iccModulus.Substring(0, left * 2).PadRight((ni - 42) * 2, 'B');
			string hash = HexUtil.Sha1(fields + leftmost + remainder9F48 + iccExponent + staticDataHex);   // hash covers the padded field
			string plain = "6A" + fields + leftmost + hash + "BC";
			return Sign(plain, ipkModulus, ipkPrivateExp);
		}

		// ── CDA: Signed Dynamic Application Data (tag 9F4B, Book 2 §6.6) ──
		// Recovered with the ICC public key:
		//   6A | 05 | 01 | LDD | ICC dynamic data (LDD) | BB… | SHA-1 (20) | BC
		// ICC dynamic data = LDN | ICC dynamic number | CID | AC (8) | transaction
		// data hash code (20). The hash covers format … pad, then the terminal's
		// unpredictable number. The transaction data hash code is SHA-1 over
		// the PDOL data, the CDOL data and the GENERATE AC response TLVs
		// without 9F4B.
		public sealed class SdadCheck
		{
			public bool Verified;
			public string Cid = "", Ac = "", IccDynamicNumber = "", HashCode = "";
			public readonly List<string> Lines = new();
			public readonly List<string> Problems = new();
		}

		public static string TransactionDataHashCode(string pdolData, string cdolData, string responseTlvsWithout9F4B)
			=> HexUtil.Sha1(pdolData + cdolData + responseTlvsWithout9F4B);

		public static SdadCheck VerifySdad(RsaPublicKey icc, string sdad9F4B, string unHex8, string expectedHashCode)
		{
			var c = new SdadCheck();
			if (sdad9F4B.Length != icc.ModulusHex.Length)
			{
				c.Problems.Add($"SDAD is {sdad9F4B.Length / 2} bytes but the ICC key is {icc.Bytes} bytes.");
				return c;
			}
			string rec = Recover(sdad9F4B, icc);
			c.Lines.Add($"Recovered with ICC key ({icc.Bytes * 8}-bit): header {rec.Substring(0, 2)}, format {rec.Substring(2, 2)}, trailer {rec.Substring(rec.Length - 2)}");
			if (!rec.StartsWith("6A05", StringComparison.OrdinalIgnoreCase) || !rec.EndsWith("BC", StringComparison.OrdinalIgnoreCase))
			{
				c.Problems.Add("Not a signed dynamic application data block (expected header 6A, format 05, trailer BC).");
				return c;
			}
			int ldd = Convert.ToInt32(rec.Substring(6, 2), 16);
			int nic = icc.Bytes;
			if (ldd > nic - 25) { c.Problems.Add($"ICC dynamic data length {ldd} does not fit the key."); return c; }
			string dyn = rec.Substring(8, ldd * 2);
			int ldn = Convert.ToInt32(dyn.Substring(0, 2), 16);
			c.IccDynamicNumber = dyn.Substring(2, ldn * 2);
			c.Cid = dyn.Substring(2 + ldn * 2, 2);
			c.Ac = dyn.Substring(4 + ldn * 2, 16);
			c.HashCode = dyn.Substring(20 + ldn * 2, 40);
			c.Lines.Add($"ICC dynamic number {c.IccDynamicNumber}, CID {c.Cid}, AC {c.Ac}");
			c.Lines.Add($"Transaction data hash code {c.HashCode}");

			string embedded = rec.Substring(rec.Length - 42, 40);
			string expected = HexUtil.Sha1(rec.Substring(2, (nic - 22) * 2) + unHex8);
			c.Lines.Add($"SDAD envelope hash expected  {expected}");
			c.Lines.Add($"SDAD envelope hash embedded  {embedded}");
			bool hashOk = expected.Equals(embedded, StringComparison.OrdinalIgnoreCase);
			c.Lines.Add(hashOk ? "SDAD envelope hash matched" : "! SDAD envelope hash MISMATCH");
			if (!hashOk) c.Problems.Add("Hash inside the SDAD does not match: wrong ICC key or unpredictable number, or the signature was not made over this data.");
			bool tdOk = c.HashCode.Equals(expectedHashCode, StringComparison.OrdinalIgnoreCase);
			c.Lines.Add(tdOk
				? "Transaction data hash code matched"
				: $"! CDA transaction-data hash MISMATCH: signed {c.HashCode}, terminal calculated {expectedHashCode}");
			if (!tdOk) c.Problems.Add("The transaction data hash code does not cover the PDOL, CDOL and response data the terminal sent and received.");
			c.Verified = hashOk && tdOk;
			return c;
		}

		// ── DDA: Signed Dynamic Application Data from INTERNAL AUTHENTICATE ──
		// (Book 2 §6.5.2). Same envelope as CDA's, but the ICC dynamic data is
		// only LDN || ICC dynamic number, and the hash runs over the recovered
		// fields followed by the DDOL data the terminal sent.
		// fDDA: the same envelope; UnionPay qUICS marks it with format 95
		// instead of 05 (the hash proves the signature either way).
		public static SdadCheck VerifyDda(RsaPublicKey icc, string sdad, string ddolDataHex, bool fdda = false)
		{
			var c = new SdadCheck();
			if (sdad.Length != icc.ModulusHex.Length) { c.Problems.Add($"Signature is {sdad.Length / 2} bytes but the ICC key is {icc.Bytes} bytes."); return c; }
			string rec = Recover(sdad, icc);
			c.Lines.Add($"Recovered with ICC key ({icc.Bytes * 8}-bit): header {rec.Substring(0, 2)}, format {rec.Substring(2, 2)}, trailer {rec.Substring(rec.Length - 2)}");
			bool formatOk = rec.StartsWith("6A05", StringComparison.OrdinalIgnoreCase) || fdda && rec.StartsWith("6A95", StringComparison.OrdinalIgnoreCase);
			if (!formatOk || !rec.EndsWith("BC", StringComparison.OrdinalIgnoreCase)) { c.Problems.Add($"Not signed dynamic application data (expected 6A, format 05{(fdda ? " or 95 (UnionPay qUICS)" : "")}, trailer BC)."); return c; }
			if (rec.Substring(2, 2) == "95") c.Lines.Add("Format 95: UnionPay qUICS fDDA signed dynamic data");
			int ldd = Convert.ToInt32(rec.Substring(6, 2), 16), nic = icc.Bytes;
			if (ldd < 1 || ldd > nic - 25) { c.Problems.Add($"ICC dynamic data length {ldd} does not fit the key."); return c; }
			string dyn = rec.Substring(8, ldd * 2);
			int ldn = Convert.ToInt32(dyn.Substring(0, 2), 16);
			c.IccDynamicNumber = ldn * 2 + 2 <= dyn.Length ? dyn.Substring(2, ldn * 2) : "";
			c.Lines.Add($"ICC dynamic number {c.IccDynamicNumber}");
			string embedded = rec.Substring(rec.Length - 42, 40);
			string expected = HexUtil.Sha1(rec.Substring(2, (nic - 22) * 2) + ddolDataHex);
			c.Lines.Add($"Hash expected  {expected}");
			c.Lines.Add($"Hash embedded  {embedded}");
			c.Verified = expected.Equals(embedded, StringComparison.OrdinalIgnoreCase);
			if (!c.Verified) c.Problems.Add("Hash inside the signature does not match: wrong ICC key or DDOL data.");
			return c;
		}

		public static string BuildDda(string iccModulus, string iccPrivateExp, string iccDynamicNumber, string ddolDataHex, string format = "05")
		{
			int nic = iccModulus.Length / 2;
			string dyn = (iccDynamicNumber.Length / 2).ToString("X2") + iccDynamicNumber;
			string body = format + "01" + (dyn.Length / 2).ToString("X2") + dyn + new string('B', (nic - dyn.Length / 2 - 25) * 2);
			return Sign("6A" + body + HexUtil.Sha1(body + ddolDataHex) + "BC", iccModulus, iccPrivateExp);
		}

		// ── Offline enciphered PIN (Book 2 §7.2) ─────────────────────────
		// 7F || PIN block (8) || ICC unpredictable number (8) || random pad to
		// the key length, RSA-enciphered with the ICC PIN encipherment key.
		public static string EncipherPin(RsaPublicKey key, string pinBlockHex, string iccChallengeHex)
		{
			int pad = key.Bytes - 17;
			var rnd = System.Security.Cryptography.RandomNumberGenerator.GetBytes(pad);
			string plain = "7F" + pinBlockHex + iccChallengeHex + HexUtil.Hex(rnd);
			return Recover(plain, key);   // public-key operation: the same modular exponentiation
		}

		public static string BuildSdad(string iccModulus, string iccPrivateExp, string iccDynamicNumber, string cid, string ac16, string hashCode, string unHex8)
		{
			int nic = iccModulus.Length / 2;
			string dyn = (iccDynamicNumber.Length / 2).ToString("X2") + iccDynamicNumber + cid + ac16 + hashCode;
			int ldd = dyn.Length / 2;
			string body = "05" + "01" + ldd.ToString("X2") + dyn + new string('B', (nic - ldd - 25) * 2);
			string hash = HexUtil.Sha1(body + unHex8);
			return Sign("6A" + body + hash + "BC", iccModulus, iccPrivateExp);
		}

		public static string BuildSsad(string ipkModulus, string ipkPrivateExp, string dac4, string staticDataHex)
		{
			int ni = ipkModulus.Length / 2;
			string body = "03" + "01" + dac4 + new string('B', (ni - 26) * 2);
			string hash = HexUtil.Sha1(body + staticDataHex);
			return Sign("6A" + body + hash + "BC", ipkModulus, ipkPrivateExp);
		}

		// ── RSA helpers ──────────────────────────────────────────────────
		private static string Recover(string sigHex, RsaPublicKey key)
		{
			var mod = Big(key.ModulusHex); var exp = Big(key.ExponentHex); var sig = Big(sigHex);
			return Fixed(BigInteger.ModPow(sig, exp, mod), key.Bytes);
		}

		private static string Sign(string plainHex, string modulusHex, string privateExpHex) =>
			Fixed(BigInteger.ModPow(Big(plainHex), Big(privateExpHex), Big(modulusHex)), modulusHex.Length / 2);

		private static BigInteger Big(string hex) => new(HexUtil.Bytes(hex), isUnsigned: true, isBigEndian: true);

		private static string Fixed(BigInteger v, int bytes)
		{
			byte[] raw = v.ToByteArray(isUnsigned: true, isBigEndian: true);
			var p = new byte[bytes];
			Buffer.BlockCopy(raw, 0, p, bytes - raw.Length, raw.Length);
			return HexUtil.Hex(p);
		}

		private static bool Expired(string mmyy)
		{
			if (mmyy.Length != 4 || !int.TryParse(mmyy.Substring(0, 2), out int mm) || !int.TryParse(mmyy.Substring(2), out int yy)) return false;
			if (mm < 1 || mm > 12) return false;
			var last = new DateTime(2000 + yy, mm, 1).AddMonths(1).AddDays(-1);
			return last < DateTime.Today;
		}
	}
}
