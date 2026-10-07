using System;
using System.Security.Cryptography;
using System.Text;

namespace TLV_Parser
{
	// Shared hex helpers for the certification and certificate code.
	public static class HexUtil
	{
		public static byte[] Bytes(string hex)
		{
			hex = (hex ?? "").Trim();
			var b = new byte[hex.Length / 2];
			for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
			return b;
		}

		public static string Hex(byte[] d, int offset = 0, int count = -1)
		{
			if (count < 0) count = d.Length - offset;
			var sb = new StringBuilder(count * 2);
			for (int i = 0; i < count; i++) sb.Append(d[offset + i].ToString("X2"));
			return sb.ToString();
		}

		public static string Sha1(string hex) => Hex(SHA1.HashData(Bytes(hex)));

		public static bool IsHex(string s)
		{
			if (string.IsNullOrEmpty(s) || s.Length % 2 != 0) return false;
			foreach (char c in s)
				if (!Uri.IsHexDigit(c)) return false;
			return true;
		}

		// BER length encoding for a value of `bytes` bytes.
		public static string BerLength(int bytes) =>
			bytes < 0x80 ? bytes.ToString("X2")
			: bytes <= 0xFF ? "81" + bytes.ToString("X2")
			: "82" + bytes.ToString("X4");
	}
}
