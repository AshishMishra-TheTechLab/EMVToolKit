namespace TLV_Parser
{
	// Answer To Reset, ISO 7816-3 §8: TS, T0, the TA/TB/TC/TD chain and the
	// historical bytes, one line each, the way a card tool prints them.
	public static class AtrDecoder
	{
		public static List<string> Decode(string atrHex)
		{
			var lines = new List<string>();
			if (string.IsNullOrEmpty(atrHex) || atrHex.Length < 4 || !HexUtil.IsHex(atrHex)) { lines.Add("ATR not available"); return lines; }
			byte[] a = HexUtil.Bytes(atrHex);
			int i = 0;
			lines.Add($"TS    ({a[0]:X2}) {(a[0] == 0x3B ? "direct convention" : a[0] == 0x3F ? "inverse convention" : "unknown convention")}");
			int t0 = a[1]; i = 2;
			int k = t0 & 0x0F;
			lines.Add($"T0    ({t0:X2}) Y(1)={Bits(t0 >> 4)}, K={k} historical bytes");
			int y = t0 >> 4, n = 1;
			var protocols = new List<int>();
			while (true)
			{
				if ((y & 1) != 0 && i < a.Length)
				{
					int ta = a[i++];
					if (n == 1)
					{
						int[] f = { 372, 372, 558, 744, 1116, 1488, 1860, 0, 0, 512, 768, 1024, 1536, 2048, 0, 0 };
						int[] d = { 0, 1, 2, 4, 8, 16, 32, 64, 12, 20, 0, 0, 0, 0, 0, 0 };
						lines.Add($"TA(1) ({ta:X2}) F={f[ta >> 4]}, D={d[ta & 0x0F]}");
					}
					else if (n == 2) lines.Add($"TA(2) ({ta:X2}) specific mode, T={ta & 0x0F}{((ta & 0x80) != 0 ? ", not changeable" : ", changeable")}");
					else lines.Add($"TA({n}) ({ta:X2})" + (n == 3 ? $" IFSC={ta}" : ""));
				}
				if ((y & 2) != 0 && i < a.Length) { int tb = a[i++]; lines.Add($"TB({n}) ({tb:X2}) {(n == 1 ? (tb == 0 ? "VPP not connected" : "VPP programming voltage") : n == 3 ? $"CWI={tb & 0x0F}, BWI={tb >> 4}" : "")}"); }
				if ((y & 4) != 0 && i < a.Length) { int tc = a[i++]; lines.Add($"TC({n}) ({tc:X2}) {(n == 1 ? $"extra guard time N={tc}" + (tc == 255 ? " (minimum: 12 etu T=0 / 11 etu T=1)" : "") : n == 2 ? $"WI={tc}" : n == 3 ? (tc & 1) == 1 ? "CRC" : "LRC" : "")}"); }
				if ((y & 8) != 0 && i < a.Length)
				{
					int td = a[i++];
					protocols.Add(td & 0x0F);
					lines.Add($"TD({n}) ({td:X2}) Y({n + 1})={Bits(td >> 4)}, T={td & 0x0F}");
					y = td >> 4; n++;
					continue;
				}
				break;
			}
			if (protocols.Count == 0) protocols.Add(0);
			lines.Add($"Protocols offered: {string.Join(", ", protocols.Distinct().Select(p => "T=" + p))}");
			if (i + k <= a.Length && k > 0)
				lines.Add($"Historical bytes ({k}): {HexUtil.Hex(a, i, k)}" + Ascii(a, i, k));
			if (i + k < a.Length) lines.Add($"TCK   ({a[^1]:X2}) checksum {(Xor(a, 1) == 0 ? "OK" : "WRONG")}");
			return lines;
		}

		private static string Bits(int nibble) => Convert.ToString(nibble & 0x0F, 2).PadLeft(4, '0');

		private static string Ascii(byte[] a, int off, int len)
		{
			var s = new string(a.Skip(off).Take(len).Select(b => b >= 0x20 && b < 0x7F ? (char)b : '.').ToArray());
			return s.Any(char.IsLetterOrDigit) ? $"  \"{s}\"" : "";
		}

		private static int Xor(byte[] a, int from) { int x = 0; for (int j = from; j < a.Length; j++) x ^= a[j]; return x; }
	}
}
