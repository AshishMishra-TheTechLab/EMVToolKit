using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TLV_Parser
{
	// Renders the report's WordprocessingML (the same document.xml the .docx
	// carries) to a PDF: A4, Cambria embedded as a subset, Segoe UI Symbol for
	// the ✔ / ✘ marks, tables with shading and borders, page breaks, repeated
	// table headers, page numbers, and the internal links working.
	public static class ReportPdf
	{
		private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
		private const double PageW = 595.28, PageH = 841.89, Margin = 56.7, Bottom = 56.7;
		private static double ContentW => PageW - 2 * Margin;

		// ── Model ────────────────────────────────────────────────────────
		private sealed class Run { public string Text = ""; public bool Bold, Underline, PageBreak; public string? Color, Link; public double Size; }
		private sealed class Para
		{
			public string Style = "Normal"; public readonly List<Run> Runs = new(); public readonly List<string> Bookmarks = new();
			public string? Shade; public double Before, After, LineFactor = 1.1, Size = 11; public bool Bold, KeepNext, PageBreak, Explicit;
		}
		private sealed class Cell { public double Width; public int Span = 1; public string? Shade; public readonly List<Para> Paras = new(); }
		private sealed class Row { public bool Header; public readonly List<Cell> Cells = new(); }
		private sealed class Table { public readonly List<double> Cols = new(); public readonly List<Row> Rows = new(); public double MarL = 5, MarR = 5, MarT, MarB; }

		// ── Output ───────────────────────────────────────────────────────
		private sealed class Page { public readonly StringBuilder Ops = new(); public readonly List<(double X1, double Y1, double X2, double Y2, string Anchor)> Links = new(); }

		private sealed class Fonts
		{
			public PdfFont Regular = null!, Bold = null!; public PdfFont? Symbol;
			public PdfFont Pick(bool bold, int cp, out int glyph)
			{
				var f = bold ? Bold : Regular;
				glyph = f.Glyph(cp);
				if (glyph != 0 || cp == ' ') return f;
				if (Symbol != null && (glyph = Symbol.Glyph(cp)) != 0) return Symbol;
				glyph = f.Glyph('?');
				return f;
			}
			public string Key(PdfFont f) => f == Regular ? "F1" : f == Bold ? "F2" : "F3";
		}

		public static byte[] Render(string documentXml, string title)
		{
			var fonts = LoadFonts();
			var body = XDocument.Parse(documentXml).Root!.Element(W + "body")!;
			var blocks = new List<object>();
			foreach (var el in body.Elements())
			{
				if (el.Name == W + "p") blocks.Add(ParsePara(el));
				else if (el.Name == W + "tbl") blocks.Add(ParseTable(el));
			}

			var pages = new List<Page> { new() };
			var bookmarks = new Dictionary<string, (int Page, double Y)>();
			double y = Margin;
			Page page = pages[0];
			void NewPage() { page = new Page(); pages.Add(page); y = Margin; }

			for (int i = 0; i < blocks.Count; i++)
			{
				if (blocks[i] is Para p)
				{
					if (p.PageBreak && p.Runs.All(r => r.Text.Length == 0)) { if (y > Margin) NewPage(); continue; }
					var lines = Wrap(p, ContentW, fonts);
					double h = Height(p, lines);
					double need = h + (p.KeepNext ? 60 : 0);
					if (y + p.Before + need > PageH - Bottom && y > Margin) NewPage();
					if (y > Margin) y += p.Before;
					foreach (var b in p.Bookmarks) bookmarks[b] = (pages.Count - 1, y);
					y = DrawPara(page, p, lines, Margin, y, ContentW, fonts, out var overflowLines);
					// A paragraph longer than the rest of the page continues on the next one.
					while (overflowLines.Count > 0)
					{
						NewPage();
						y = DrawLines(page, p, overflowLines, Margin, y, ContentW, fonts, out overflowLines);
					}
					y += p.After;
				}
				else if (blocks[i] is Table t)
				{
					var headers = t.Rows.Where(r => r.Header).ToList();
					foreach (var row in t.Rows)
					{
						var laid = LayoutRow(t, row, fonts);
						if (y + laid.Height > PageH - Bottom && y > Margin)
						{
							NewPage();
							if (!row.Header) foreach (var hr in headers) y = DrawRow(page, t, LayoutRow(t, hr, fonts), y, fonts, bookmarks, pages.Count - 1);
						}
						y = DrawRow(page, t, laid, y, fonts, bookmarks, pages.Count - 1);
					}
				}
			}

			// Page numbers.
			for (int i = 0; i < pages.Count; i++)
			{
				string text = $"Page {i + 1} of {pages.Count}";
				double w = Measure(text, false, 8, fonts);
				TextOp(pages[i], text, false, 8, "7A7A7A", PageW / 2 - w / 2, PageH - 30, fonts);
			}
			return Write(pages, bookmarks, fonts, title);
		}

		// ── Parsing ──────────────────────────────────────────────────────
		private static Para ParsePara(XElement el)
		{
			var p = new Para();
			var ppr = el.Element(W + "pPr");
			p.Style = ppr?.Element(W + "pStyle")?.Attribute(W + "val")?.Value ?? "Normal";
			ApplyStyle(p);
			var sp = ppr?.Element(W + "spacing");
			if (sp?.Attribute(W + "before") is { } bf) { p.Before = Twips(bf.Value); p.Explicit = true; }
			if (sp?.Attribute(W + "after") is { } af) { p.After = Twips(af.Value); p.Explicit = true; }
			if (ppr?.Element(W + "shd")?.Attribute(W + "fill")?.Value is { } shade && shade != "auto") p.Shade = shade;
			foreach (var node in el.Descendants())
			{
				if (node.Name == W + "bookmarkStart" && node.Attribute(W + "name")?.Value is { } bm) p.Bookmarks.Add(bm);
				if (node.Name != W + "r") continue;
				var rpr = node.Element(W + "rPr");
				var run = new Run
				{
					Bold = p.Bold || rpr?.Element(W + "b") != null,
					Color = rpr?.Element(W + "color")?.Attribute(W + "val")?.Value,
					Size = rpr?.Element(W + "sz")?.Attribute(W + "val")?.Value is { } sz ? int.Parse(sz) / 2.0 : p.Size,
					Underline = rpr?.Element(W + "u") != null || rpr?.Element(W + "rStyle")?.Attribute(W + "val")?.Value == "Hyperlink",
					Link = node.Parent?.Name == W + "hyperlink" ? node.Parent.Attribute(W + "anchor")?.Value : null
				};
				foreach (var c in node.Elements())
				{
					if (c.Name == W + "t") run.Text += c.Value;
					else if (c.Name == W + "tab") run.Text += "    ";
					else if (c.Name == W + "br" && c.Attribute(W + "type")?.Value == "page") { run.PageBreak = true; p.PageBreak = true; }
				}
				p.Runs.Add(run);
			}
			return p;
		}

		private static void ApplyStyle(Para p)
		{
			switch (p.Style)
			{
				case "Title": p.Size = 22; p.Bold = true; p.After = 3; break;
				case "Subtitle": p.After = 18; break;
				case "Heading1": p.Size = 16; p.Bold = true; p.Before = 16; p.After = 6; p.KeepNext = true; break;
				case "Heading2": p.Size = 13; p.Bold = true; p.Before = 14; p.After = 4; p.KeepNext = true; break;
				case "Heading3": p.Size = 11; p.Bold = true; p.Before = 8; p.After = 2; p.KeepNext = true; break;
				case "Code": p.Size = 9; p.After = 0; p.LineFactor = 1.0; p.Shade = "F5F7FA"; break;
				default: p.After = 5; break;
			}
		}

		private static Table ParseTable(XElement el)
		{
			var t = new Table();
			var mar = el.Element(W + "tblPr")?.Element(W + "tblCellMar");
			double M(string side, double dflt) => mar?.Element(W + side)?.Attribute(W + "w")?.Value is { } v ? Twips(v) : dflt;
			t.MarL = M("left", 5); t.MarR = M("right", 5); t.MarT = M("top", 0); t.MarB = M("bottom", 0);
			foreach (var g in el.Element(W + "tblGrid")?.Elements(W + "gridCol") ?? Enumerable.Empty<XElement>()) t.Cols.Add(Twips(g.Attribute(W + "w")!.Value));
			foreach (var tr in el.Elements(W + "tr"))
			{
				var row = new Row { Header = tr.Element(W + "trPr")?.Element(W + "tblHeader") != null };
				int col = 0;
				foreach (var tc in tr.Elements(W + "tc"))
				{
					var tcPr = tc.Element(W + "tcPr");
					var cell = new Cell { Span = tcPr?.Element(W + "gridSpan")?.Attribute(W + "val")?.Value is { } s ? int.Parse(s) : 1 };
					cell.Shade = tcPr?.Element(W + "shd")?.Attribute(W + "fill")?.Value is { } f && f != "auto" ? f : null;
					cell.Width = Enumerable.Range(col, cell.Span).Where(i => i < t.Cols.Count).Sum(i => t.Cols[i]);
					if (cell.Width <= 0 && tcPr?.Element(W + "tcW")?.Attribute(W + "w")?.Value is { } tw) cell.Width = Twips(tw);
					col += cell.Span;
					foreach (var p in tc.Elements(W + "p")) cell.Paras.Add(ParsePara(p));
					row.Cells.Add(cell);
				}
				t.Rows.Add(row);
			}
			return t;
		}

		private static double Twips(string v) => double.Parse(v, CultureInfo.InvariantCulture) / 20.0;

		// ── Line breaking ────────────────────────────────────────────────
		private sealed class Seg { public string Text = ""; public Run Run = null!; public double Width; }
		private sealed class Line { public readonly List<Seg> Segs = new(); public double Width, Size; }

		private static List<Line> Wrap(Para p, double width, Fonts fonts)
		{
			var lines = new List<Line>();
			var line = new Line { Size = p.Size };
			foreach (var run in p.Runs)
			{
				if (run.Text.Length == 0) continue;
				foreach (Match m in Regex.Matches(run.Text, @"\S+\s*|\s+"))
				{
					string word = m.Value;
					double w = Measure(word, run.Bold, run.Size, fonts);
					double fit = Measure(word.TrimEnd(), run.Bold, run.Size, fonts);   // a trailing space may hang past the margin
					if (line.Width + fit > width && line.Segs.Count > 0 && word.Trim().Length > 0)
					{
						lines.Add(line); line = new Line { Size = p.Size };
						if (word.Trim().Length == 0) continue;
					}
					if (fit > width)
					{
						word = word.TrimEnd();
						// A word longer than the line (a hex dump): break it by character.
						var sb = new StringBuilder();
						foreach (char ch in word)
						{
							double cw = Measure(ch.ToString(), run.Bold, run.Size, fonts);
							if (line.Width + Measure(sb.ToString(), run.Bold, run.Size, fonts) + cw > width && (sb.Length > 0 || line.Segs.Count > 0))
							{
								if (sb.Length > 0) Add(line, sb.ToString(), run, fonts);
								lines.Add(line); line = new Line { Size = p.Size }; sb.Clear();
							}
							sb.Append(ch);
						}
						if (sb.Length > 0) Add(line, sb.ToString(), run, fonts);
						continue;
					}
					Add(line, word, run, fonts);
				}
			}
			if (line.Segs.Count > 0 || lines.Count == 0) lines.Add(line);
			return lines;
		}

		private static void Add(Line line, string text, Run run, Fonts fonts)
		{
			double w = Measure(text, run.Bold, run.Size, fonts);
			if (line.Segs.Count > 0 && line.Segs[^1].Run == run) { line.Segs[^1].Text += text; line.Segs[^1].Width += w; }
			else line.Segs.Add(new Seg { Text = text, Run = run, Width = w });
			line.Width += w;
			line.Size = Math.Max(line.Size, run.Size);
		}

		private static double LineHeight(Para p, Line l) => l.Size * 1.17 * p.LineFactor;

		private static double Height(Para p, List<Line> lines)
		{
			bool empty = p.Runs.All(r => r.Text.Length == 0);
			if (empty && (p.Bookmarks.Count > 0 || p.Explicit && p.After == 0)) return 0;
			return lines.Sum(l => LineHeight(p, l));
		}

		private static double Measure(string text, bool bold, double size, Fonts fonts)
		{
			double w = 0;
			foreach (var cp in CodePoints(text)) { var f = fonts.Pick(bold, cp, out int g); w += f.Width(g); }
			return w * size / 1000.0;
		}

		private static IEnumerable<int> CodePoints(string s)
		{
			for (int i = 0; i < s.Length; i++)
			{
				if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length) { yield return char.ConvertToUtf32(s[i], s[i + 1]); i++; }
				else yield return s[i];
			}
		}

		// ── Drawing ──────────────────────────────────────────────────────
		private static double DrawPara(Page page, Para p, List<Line> lines, double x, double y, double width, Fonts fonts, out List<Line> overflow)
		{
			if (Height(p, lines) == 0) { overflow = new List<Line>(); return y; }
			return DrawLines(page, p, lines, x, y, width, fonts, out overflow);
		}

		private static double DrawLines(Page page, Para p, List<Line> lines, double x, double y, double width, Fonts fonts, out List<Line> overflow)
		{
			overflow = new List<Line>();
			for (int i = 0; i < lines.Count; i++)
			{
				var l = lines[i];
				double h = LineHeight(p, l);
				if (y + h > PageH - Bottom && y > Margin) { overflow = lines.Skip(i).ToList(); return y; }
				if (p.Shade != null) Fill(page, x - 2, y, width + 4, h, p.Shade);
				double baseline = y + l.Size * 0.95 * (p.LineFactor > 1 ? 1.03 : 1.0);
				double cx = x;
				foreach (var s in l.Segs)
				{
					string color = s.Run.Color ?? "000000";
					TextOp(page, s.Text, s.Run.Bold, s.Run.Size, color, cx, baseline, fonts);
					if (s.Run.Underline && s.Text.Trim().Length > 0)
					{
						double tw = Measure(s.Text.TrimEnd(), s.Run.Bold, s.Run.Size, fonts);
						page.Ops.Append($"{Rgb(color)} RG 0.5 w {F(cx)} {F(PageH - baseline - 1.5)} m {F(cx + tw)} {F(PageH - baseline - 1.5)} l S\n");
						if (s.Run.Link != null) page.Links.Add((cx, PageH - y - h, cx + tw, PageH - y, s.Run.Link));
					}
					cx += s.Width;
				}
				y += h;
			}
			return y;
		}

		private sealed class LaidRow { public Row Row = null!; public double Height; public readonly List<(Cell Cell, double X, double W, List<(Para P, List<Line> Lines)> Paras)> Cells = new(); }

		private static LaidRow LayoutRow(Table t, Row row, Fonts fonts)
		{
			var laid = new LaidRow { Row = row };
			double x = Margin, height = 0;
			foreach (var cell in row.Cells)
			{
				double inner = cell.Width - t.MarL - t.MarR;
				var paras = cell.Paras.Select(p => (p, Wrap(p, inner, fonts))).ToList();
				double h = t.MarT + t.MarB;
				for (int i = 0; i < paras.Count; i++)
				{
					var (p, lines) = paras[i];
					h += (i > 0 ? p.Before : 0) + Height(p, lines) + (i < paras.Count - 1 ? p.After : Math.Min(p.After, 3));
				}
				height = Math.Max(height, h + 4);
				laid.Cells.Add((cell, x, cell.Width, paras));
				x += cell.Width;
			}
			laid.Height = height;
			return laid;
		}

		private static double DrawRow(Page page, Table t, LaidRow laid, double y, Fonts fonts, Dictionary<string, (int, double)> bookmarks, int pageIndex)
		{
			foreach (var (cell, x, w, paras) in laid.Cells)
			{
				if (cell.Shade != null) Fill(page, x, y, w, laid.Height, cell.Shade);
				double cy = y + t.MarT + 2;
				for (int i = 0; i < paras.Count; i++)
				{
					var (p, lines) = paras[i];
					if (i > 0) cy += p.Before;
					foreach (var b in p.Bookmarks) bookmarks[b] = (pageIndex, cy);
					cy = DrawPara(page, p, lines, x + t.MarL, cy, w - t.MarL - t.MarR, fonts, out _);
					cy += p.After;
				}
				page.Ops.Append($"{Rgb("D0D5DD")} RG 0.5 w {F(x)} {F(PageH - y - laid.Height)} {F(w)} {F(laid.Height)} re S\n");
			}
			return y + laid.Height;
		}

		private static void Fill(Page page, double x, double y, double w, double h, string color)
			=> page.Ops.Append($"{Rgb(color)} rg {F(x)} {F(PageH - y - h)} {F(w)} {F(h)} re f\n");

		private static void TextOp(Page page, string text, bool bold, double size, string color, double x, double baseline, Fonts fonts)
		{
			// One Tj per run of characters that share a font (symbols fall back to Segoe UI Symbol).
			PdfFont? current = null;
			var hex = new StringBuilder();
			double cx = x, startX = x;
			void Flush()
			{
				if (current == null || hex.Length == 0) return;
				page.Ops.Append($"BT /{fonts.Key(current)} {F(size)} Tf {Rgb(color)} rg 1 0 0 1 {F(startX)} {F(PageH - baseline)} Tm <{hex}> Tj ET\n");
				hex.Clear();
			}
			foreach (var cp in CodePoints(text))
			{
				var f = fonts.Pick(bold, cp, out int g);
				if (f != current) { Flush(); current = f; startX = cx; }
				if (!f.Used.ContainsKey(g)) f.Used[g] = cp;
				hex.Append(g.ToString("X4"));
				cx += f.Width(g) * size / 1000.0;
			}
			Flush();
		}

		private static string Rgb(string hex)
		{
			if (hex.Length != 6) hex = "000000";
			double C(int i) => Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0;
			return $"{F(C(0))} {F(C(2))} {F(C(4))}";
		}

		private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

		// ── Fonts ────────────────────────────────────────────────────────
		private static Fonts LoadFonts()
		{
			string dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
			var regular = PdfFont.TryLoad(Path.Combine(dir, "cambria.ttc")) ?? PdfFont.TryLoad(Path.Combine(dir, "times.ttf")) ?? PdfFont.TryLoad(Path.Combine(dir, "arial.ttf"));
			var bold = PdfFont.TryLoad(Path.Combine(dir, "cambriab.ttf")) ?? PdfFont.TryLoad(Path.Combine(dir, "timesbd.ttf")) ?? PdfFont.TryLoad(Path.Combine(dir, "arialbd.ttf")) ?? regular;
			if (regular == null || bold == null) throw new InvalidOperationException("No TrueType font (Cambria, Times New Roman or Arial) was found in the Windows font folder, so the PDF cannot be written. Save the report as .docx instead.");
			return new Fonts { Regular = regular, Bold = bold, Symbol = PdfFont.TryLoad(Path.Combine(dir, "seguisym.ttf")) };
		}

		// ── PDF file ─────────────────────────────────────────────────────
		private static byte[] Write(List<Page> pages, Dictionary<string, (int Page, double Y)> bookmarks, Fonts fonts, string title)
		{
			var objects = new List<byte[]>();
			int Reserve() { objects.Add(Array.Empty<byte>()); return objects.Count; }
			void Set(int id, string s) => objects[id - 1] = Encoding.Latin1.GetBytes(s);
			void SetStream(int id, string dict, byte[] data)
			{
				using var ms = new MemoryStream();
				var head = Encoding.Latin1.GetBytes($"<< {dict} /Length {data.Length} >>\nstream\n");
				ms.Write(head); ms.Write(data); ms.Write(Encoding.Latin1.GetBytes("\nendstream"));
				objects[id - 1] = ms.ToArray();
			}

			int catalog = Reserve(), pagesId = Reserve(), info = Reserve();
			var pageIds = pages.Select(_ => Reserve()).ToList();
			var contentIds = pages.Select(_ => Reserve()).ToList();

			// Fonts: only the ones the document used.
			var fontRefs = new StringBuilder();
			var all = new List<(string Key, PdfFont Font, bool Symbolic)> { ("F1", fonts.Regular, false), ("F2", fonts.Bold, false) };
			if (fonts.Symbol != null) all.Add(("F3", fonts.Symbol, true));
			int tagIndex = 0;
			foreach (var (key, font, symbolic) in all)
			{
				if (font.Used.Count == 0 || (key == "F2" && font == fonts.Regular)) continue;
				string name = $"TLV{(char)('A' + tagIndex)}{(char)('A' + tagIndex)}A+{font.PostScriptName}";
				tagIndex++;
				int type0 = Reserve(), cid = Reserve(), desc = Reserve(), file = Reserve(), toUni = Reserve();
				byte[] subset = font.Subset();
				SetStream(file, $"/Filter /FlateDecode /Length1 {subset.Length}", Deflate(subset));
				double s = 1000.0 / font.UnitsPerEm;
				Set(desc, $"<< /Type /FontDescriptor /FontName /{name} /Flags {(symbolic ? 4 : 32)} /FontBBox [{F(font.XMin * s)} {F(font.YMin * s)} {F(font.XMax * s)} {F(font.YMax * s)}] /ItalicAngle {F(font.ItalicAngle)} /Ascent {F(font.Ascender * s)} /Descent {F(font.Descender * s)} /CapHeight {F(font.CapHeight * s)} /StemV 80 /FontFile2 {file} 0 R >>");
				var widths = new StringBuilder();
				foreach (var g in font.Used.Keys) widths.Append($"{g} [{F(font.Width(g))}] ");
				Set(cid, $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{name} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {desc} 0 R /DW 1000 /W [{widths}] /CIDToGIDMap /Identity >>");
				SetStream(toUni, "/Filter /FlateDecode", Deflate(Encoding.ASCII.GetBytes(ToUnicode(font))));
				Set(type0, $"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H /DescendantFonts [{cid} 0 R] /ToUnicode {toUni} 0 R >>");
				fontRefs.Append($"/{key} {type0} 0 R ");
			}
			if (fonts.Bold == fonts.Regular) fontRefs.Append(fontRefs.ToString().Replace("/F1 ", "/F2 "));

			for (int i = 0; i < pages.Count; i++)
			{
				var annots = new List<int>();
				foreach (var (x1, y1, x2, y2, anchor) in pages[i].Links)
				{
					if (!bookmarks.TryGetValue(anchor, out var dest)) continue;
					int a = Reserve();
					Set(a, $"<< /Type /Annot /Subtype /Link /Rect [{F(x1)} {F(y1)} {F(x2)} {F(y2)}] /Border [0 0 0] /Dest [{pageIds[dest.Page]} 0 R /XYZ 0 {F(PageH - dest.Y + 14)} null] >>");
					annots.Add(a);
				}
				SetStream(contentIds[i], "/Filter /FlateDecode", Deflate(Encoding.Latin1.GetBytes(pages[i].Ops.ToString())));
				Set(pageIds[i], $"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {F(PageW)} {F(PageH)}] /Resources << /Font << {fontRefs}>> >> /Contents {contentIds[i]} 0 R{(annots.Count > 0 ? " /Annots [" + string.Join(" ", annots.Select(a => $"{a} 0 R")) + "]" : "")} >>");
			}
			Set(pagesId, $"<< /Type /Pages /Kids [{string.Join(" ", pageIds.Select(p => $"{p} 0 R"))}] /Count {pages.Count} >>");
			Set(catalog, $"<< /Type /Catalog /Pages {pagesId} 0 R >>");
			Set(info, $"<< /Title ({PdfText(title)}) /Producer (EMV TLV Parser) /Creator (EMV TLV Parser) /CreationDate (D:{DateTime.Now:yyyyMMddHHmmss}) >>");

			using var outMs = new MemoryStream();
			outMs.Write(Encoding.Latin1.GetBytes("%PDF-1.7\n%âãÏÓ\n"));
			var offsets = new long[objects.Count];
			for (int i = 0; i < objects.Count; i++)
			{
				offsets[i] = outMs.Position;
				outMs.Write(Encoding.Latin1.GetBytes($"{i + 1} 0 obj\n"));
				outMs.Write(objects[i]);
				outMs.Write(Encoding.Latin1.GetBytes("\nendobj\n"));
			}
			long xref = outMs.Position;
			var x = new StringBuilder($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
			foreach (var o in offsets) x.Append($"{o:D10} 00000 n \n");
			x.Append($"trailer\n<< /Size {objects.Count + 1} /Root {catalog} 0 R /Info {info} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
			outMs.Write(Encoding.Latin1.GetBytes(x.ToString()));
			return outMs.ToArray();
		}

		private static string ToUnicode(PdfFont font)
		{
			var sb = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
			var entries = font.Used.Where(kv => kv.Key != 0).ToList();
			for (int i = 0; i < entries.Count; i += 100)
			{
				var chunk = entries.Skip(i).Take(100).ToList();
				sb.Append($"{chunk.Count} beginbfchar\n");
				foreach (var (g, cp) in chunk)
				{
					string u = string.Concat(Encoding.BigEndianUnicode.GetBytes(char.ConvertFromUtf32(cp)).Select(b => b.ToString("X2")));
					sb.Append($"<{g:X4}> <{u}>\n");
				}
				sb.Append("endbfchar\n");
			}
			sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
			return sb.ToString();
		}

		private static byte[] Deflate(byte[] data)
		{
			using var ms = new MemoryStream();
			using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(data);
			return ms.ToArray();
		}

		private static string PdfText(string s) => new string(s.Where(c => c >= 32 && c < 127).ToArray()).Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
	}
}
