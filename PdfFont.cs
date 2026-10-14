using System.Buffers.Binary;
using System.Text;

namespace TLV_Parser
{
	// A TrueType font read from a .ttf or one face of a .ttc, enough to embed it
	// in a PDF: the Unicode → glyph map, advance widths and metrics, and a
	// subset (unused glyph outlines emptied, composite parts kept) so the PDF
	// carries only the glyphs the report uses.
	public sealed class PdfFont
	{
		private readonly byte[] _data;
		private readonly Dictionary<string, (int Offset, int Length)> _tables = new();
		private readonly Dictionary<int, int> _cmap = new();
		private ushort[] _advance = Array.Empty<ushort>();
		public string PostScriptName { get; private set; } = "Font";
		public int UnitsPerEm { get; private set; } = 1000;
		public int NumGlyphs { get; private set; }
		public short Ascender { get; private set; }
		public short Descender { get; private set; }
		public short CapHeight { get; private set; }
		public short XMin, YMin, XMax, YMax;
		public double ItalicAngle { get; private set; }
		public bool LongLoca { get; private set; }
		public readonly SortedDictionary<int, int> Used = new();   // glyph id → Unicode code point (for ToUnicode)

		public static PdfFont? TryLoad(string path, int faceIndex = 0)
		{
			try { return File.Exists(path) ? new PdfFont(File.ReadAllBytes(path), faceIndex) : null; }
			catch { return null; }
		}

		public PdfFont(byte[] data, int faceIndex = 0)
		{
			_data = data;
			int dir = 0;
			if (Tag(0) == "ttcf")
			{
				int count = (int)U32(8);
				if (faceIndex >= count) throw new InvalidDataException("No such face in the collection.");
				dir = (int)U32(12 + 4 * faceIndex);
			}
			int numTables = U16(dir + 4);
			for (int i = 0; i < numTables; i++)
			{
				int rec = dir + 12 + 16 * i;
				_tables[Tag(rec)] = ((int)U32(rec + 8), (int)U32(rec + 12));
			}
			foreach (var need in new[] { "head", "hhea", "maxp", "hmtx", "cmap", "loca", "glyf" })
				if (!_tables.ContainsKey(need)) throw new InvalidDataException($"Font has no {need} table (CFF fonts are not supported).");

			int head = _tables["head"].Offset;
			UnitsPerEm = U16(head + 18);
			XMin = S16(head + 36); YMin = S16(head + 38); XMax = S16(head + 40); YMax = S16(head + 42);
			LongLoca = S16(head + 50) == 1;
			NumGlyphs = U16(_tables["maxp"].Offset + 4);
			int hhea = _tables["hhea"].Offset;
			Ascender = S16(hhea + 4); Descender = S16(hhea + 6);
			int hm = U16(hhea + 34);
			_advance = new ushort[NumGlyphs];
			int hmtx = _tables["hmtx"].Offset;
			for (int g = 0; g < NumGlyphs; g++) _advance[g] = (ushort)U16(hmtx + 4 * Math.Min(g, hm - 1));
			CapHeight = (short)(Ascender * 0.7);
			if (_tables.TryGetValue("OS/2", out var os2) && os2.Length >= 90 && U16(os2.Offset) >= 2) CapHeight = S16(os2.Offset + 88);
			if (_tables.TryGetValue("post", out var post)) ItalicAngle = S16(post.Offset + 4) + U16(post.Offset + 6) / 65536.0;
			ReadCmap();
			ReadName();
		}

		public int Glyph(int codePoint) => _cmap.TryGetValue(codePoint, out var g) ? g : 0;
		public bool Has(int codePoint) => Glyph(codePoint) != 0;

		// Advance width of a glyph in thousandths of an em (PDF glyph space).
		public double Width(int glyph) => glyph < _advance.Length ? _advance[glyph] * 1000.0 / UnitsPerEm : 0;

		public int Use(int codePoint)
		{
			int g = Glyph(codePoint);
			if (!Used.ContainsKey(g)) Used[g] = codePoint;
			return g;
		}

		// ── Subset: every table needed for rendering, glyf/loca rebuilt with
		// only the used glyphs (and the parts of composite glyphs) kept.
		public byte[] Subset()
		{
			var keep = new HashSet<int> { 0 };
			foreach (var g in Used.Keys) keep.Add(g);
			var queue = new Queue<int>(keep);
			int glyf = _tables["glyf"].Offset;
			while (queue.Count > 0)
			{
				int g = queue.Dequeue();
				var (off, len) = GlyphRange(g);
				if (len < 10 || S16(glyf + off) >= 0) continue;          // simple glyph
				int p = glyf + off + 10;
				while (true)
				{
					int flags = U16(p), comp = U16(p + 2);
					if (keep.Add(comp)) queue.Enqueue(comp);
					p += 4 + ((flags & 0x0001) != 0 ? 4 : 2);
					if ((flags & 0x0008) != 0) p += 2; else if ((flags & 0x0040) != 0) p += 4; else if ((flags & 0x0080) != 0) p += 8;
					if ((flags & 0x0020) == 0) break;
				}
			}

			using var glyfOut = new MemoryStream();
			var loca = new uint[NumGlyphs + 1];
			for (int g = 0; g < NumGlyphs; g++)
			{
				loca[g] = (uint)glyfOut.Length;
				if (!keep.Contains(g)) continue;
				var (off, len) = GlyphRange(g);
				if (len <= 0) continue;
				glyfOut.Write(_data, glyf + off, len);
				while (glyfOut.Length % 4 != 0) glyfOut.WriteByte(0);
			}
			loca[NumGlyphs] = (uint)glyfOut.Length;
			var locaBytes = new byte[(NumGlyphs + 1) * 4];
			for (int i = 0; i <= NumGlyphs; i++) BinaryPrimitives.WriteUInt32BigEndian(locaBytes.AsSpan(4 * i), loca[i]);

			var head = Slice("head");
			BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);         // long loca
			BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0);          // checksum adjustment (not checked by PDF viewers)

			var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
			{
				["head"] = head, ["hhea"] = Slice("hhea"), ["maxp"] = Slice("maxp"), ["hmtx"] = Slice("hmtx"),
				["loca"] = locaBytes, ["glyf"] = glyfOut.ToArray()
			};
			foreach (var opt in new[] { "cvt ", "fpgm", "prep", "OS/2", "post" })
				if (_tables.ContainsKey(opt)) tables[opt] = Slice(opt);
			return Assemble(tables);
		}

		private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
		{
			int n = tables.Count, pow = 1, log = 0;
			while (pow * 2 <= n) { pow *= 2; log++; }
			using var ms = new MemoryStream();
			var w = new BinaryWriter(ms);
			void U16w(int v) { w.Write((byte)(v >> 8)); w.Write((byte)v); }
			void U32w(uint v) { U16w((int)(v >> 16)); U16w((int)(v & 0xFFFF)); }
			U32w(0x00010000); U16w(n); U16w(pow * 16); U16w(log); U16w(n * 16 - pow * 16);
			int offset = 12 + 16 * n;
			var layout = new List<(string Tag, int Offset, byte[] Data)>();
			foreach (var (tag, data) in tables) { layout.Add((tag, offset, data)); offset += (data.Length + 3) & ~3; }
			foreach (var (tag, off, data) in layout)
			{
				w.Write(Encoding.ASCII.GetBytes(tag)); U32w(Checksum(data)); U32w((uint)off); U32w((uint)data.Length);
			}
			foreach (var (_, _, data) in layout) { w.Write(data); for (int i = data.Length; i % 4 != 0; i++) w.Write((byte)0); }
			w.Flush();
			return ms.ToArray();
		}

		private static uint Checksum(byte[] d)
		{
			uint sum = 0;
			for (int i = 0; i < d.Length; i += 4)
			{
				uint v = 0;
				for (int j = 0; j < 4; j++) v = (v << 8) | (i + j < d.Length ? d[i + j] : 0u);
				sum += v;
			}
			return sum;
		}

		private (int Offset, int Length) GlyphRange(int g)
		{
			int loca = _tables["loca"].Offset;
			int a, b;
			if (LongLoca) { a = (int)U32(loca + 4 * g); b = (int)U32(loca + 4 * (g + 1)); }
			else { a = U16(loca + 2 * g) * 2; b = U16(loca + 2 * (g + 1)) * 2; }
			return (a, b - a);
		}

		private byte[] Slice(string tag) { var (o, l) = _tables[tag]; return _data.AsSpan(o, l).ToArray(); }

		private void ReadCmap()
		{
			int cmap = _tables["cmap"].Offset;
			int n = U16(cmap + 2);
			int best = -1, bestFormat = 0;
			for (int i = 0; i < n; i++)
			{
				int rec = cmap + 4 + 8 * i;
				int pid = U16(rec), eid = U16(rec + 2), sub = cmap + (int)U32(rec + 4);
				int format = U16(sub);
				if (pid == 3 && eid == 10 && format == 12) { best = sub; bestFormat = 12; break; }
				if (pid == 3 && eid == 1 && format == 4 && bestFormat != 12) { best = sub; bestFormat = 4; }
				if (pid == 0 && format == 4 && best < 0) { best = sub; bestFormat = 4; }
			}
			if (best < 0) return;
			if (bestFormat == 12)
			{
				int groups = (int)U32(best + 12);
				for (int i = 0; i < groups; i++)
				{
					int g = best + 16 + 12 * i;
					uint start = U32(g), end = U32(g + 4), gid = U32(g + 8);
					for (uint c = start; c <= end && c - start < 0x10000; c++) _cmap[(int)c] = (int)(gid + c - start);
				}
				return;
			}
			int segX2 = U16(best + 6), seg = segX2 / 2;
			int ends = best + 14, starts = ends + segX2 + 2, deltas = starts + segX2, ranges = deltas + segX2;
			for (int i = 0; i < seg; i++)
			{
				int end = U16(ends + 2 * i), start = U16(starts + 2 * i), delta = S16(deltas + 2 * i), ro = U16(ranges + 2 * i);
				for (int c = start; c <= end && c != 0xFFFF; c++)
				{
					int g;
					if (ro == 0) g = (c + delta) & 0xFFFF;
					else
					{
						int addr = ranges + 2 * i + ro + 2 * (c - start);
						g = U16(addr);
						if (g != 0) g = (g + delta) & 0xFFFF;
					}
					if (g != 0) _cmap[c] = g;
				}
			}
		}

		private void ReadName()
		{
			if (!_tables.TryGetValue("name", out var t)) return;
			int count = U16(t.Offset + 2), strings = t.Offset + U16(t.Offset + 4);
			for (int i = 0; i < count; i++)
			{
				int rec = t.Offset + 6 + 12 * i;
				int pid = U16(rec), nameId = U16(rec + 6), len = U16(rec + 8), off = U16(rec + 10);
				if (nameId != 6) continue;
				var raw = _data.AsSpan(strings + off, len);
				string s = pid == 3 || pid == 0 ? Encoding.BigEndianUnicode.GetString(raw) : Encoding.ASCII.GetString(raw);
				s = new string(s.Where(ch => ch > 32 && ch < 127 && ch != '/' && ch != '(' && ch != ')' && ch != '[' && ch != ']' && ch != '<' && ch != '>' && ch != '{' && ch != '}' && ch != '%').ToArray());
				if (s.Length > 0) { PostScriptName = s; return; }
			}
		}

		private string Tag(int o) => Encoding.ASCII.GetString(_data, o, 4);
		private int U16(int o) => (_data[o] << 8) | _data[o + 1];
		private short S16(int o) => (short)((_data[o] << 8) | _data[o + 1]);
		private uint U32(int o) => BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(o, 4));
	}
}
