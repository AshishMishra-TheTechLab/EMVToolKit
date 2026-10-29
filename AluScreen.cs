using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace TLV_Parser
{
	// Screens > Data > ALU Viewer: a MULTOS ALU file. The tree on the left is
	// the ALU's structure; the pane on the right shows the selected part in the
	// Parser's format and colours ("Tag: …, Tag Name: …, Length: …, Value: hex
	// --> decoded [state]"), decoded by the Parser itself. PANs are masked
	// (52904272XXXX3856); keys are never shown, only their length and KCV; the
	// application's internal area (where the keys live) is not displayed.
	public sealed class AluScreen : UserControl
	{
		private readonly TreeView _tree;
		private readonly RichTextBox _output;
		private readonly Label _summary;
		private readonly Button _export, _map;
		private AluLayout? _layout;
		private readonly EmvTlvParser _parser = new();
		private AluFile? _alu;
		private string _name = "";
		public KeyProfileStore KeyStore { get; set; } = KeyProfileStore.Current;

		public AluScreen()
		{
			Dock = DockStyle.Fill; BackColor = UiKit.Canvas; Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
			var open = UiKit.PrimaryButton("Open ALU…", 150, Glyph.Open, "Open a MULTOS ALU file (.alu)");
			_export = UiKit.GhostButton("Export (masked)", 185, Glyph.Export, "Save the decoded data as text, with sensitive values masked");
			_export.Enabled = false;
			_map = UiKit.GhostButton("Map from XEMV…", 190, Glyph.Open, "Load the XEMV / TLV data this ALU was personalised from (or a card's XEMV) to name the fields of its internal area");
			_map.Enabled = false;
			_map.Click += (s, e) => MapFromFile();
			open.Click += (s, e) => OpenFile();
			_export.Click += (s, e) => Export();
			var card = UiKit.SectionCard("ALU file", out var body, _export, _map, open);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);

			_summary = new Label { Dock = DockStyle.Top, Height = 40, ForeColor = UiKit.TextSecondary, Text = "Open a MULTOS ALU file, or drop one here. The PAN is masked; keys show only their KCV.", AutoEllipsis = true };
			_tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, Font = UiFonts.Body, BorderStyle = BorderStyle.None, FullRowSelect = true };
			_output = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, WordWrap = false, Font = UiFonts.Mono, BorderStyle = BorderStyle.None, DetectUrls = false };
			// No ForeColor: on a RichTextBox it recolours every character; the view is redrawn instead.
			UiKit.Themed(_output, c => { c.BackColor = Theme.P.Surface; if (_tree?.SelectedNode is { } n) Show(n); });
			UiKit.ThemedTree(_tree);
			_tree.AfterSelect += (s, e) => Show(e.Node);
			var split = new SplitContainer { Dock = DockStyle.Fill, BackColor = UiKit.Canvas };
			UiKit.ThemedSplit(split);
			// Tree 32 %, decoded data 68 %, once the screen has its size.
			bool placed = false;
			split.SizeChanged += (s, e) => { if (!placed && split.Width > 400) { split.SplitterDistance = (int)(split.Width * 0.32); placed = true; } };
			split.Panel1.Controls.Add(UiKit.Sunken(_tree, 1));
			split.Panel2.Controls.Add(UiKit.Sunken(_output, 1));
			body.Controls.Add(split);
			body.Controls.Add(_summary);
			Controls.Add(card);

			AllowDrop = true;
			DragEnter += (s, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
			DragDrop += (s, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } f) LoadFile(f[0]); };
		}

		private void OpenFile()
		{
			using var dlg = new OpenFileDialog { Title = "Open ALU", Filter = "MULTOS ALU (*.alu)|*.alu|All files (*.*)|*.*" };
			if (dlg.ShowDialog(this) == DialogResult.OK) LoadFile(dlg.FileName);
		}

		public bool LoadFile(string path)
		{
			try { return Load(File.ReadAllBytes(path), Path.GetFileName(path)); }
			catch (Exception ex) { Msg.Show($"The file could not be read.\n\n{ex.Message}", "ALU Viewer", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
		}

		// Shows an ALU; false (and a message) when the bytes are not one.
		public bool Load(byte[] bytes, string name, bool quiet = false)
		{
			if (!AluFile.TryParse(bytes, out var alu, out var error))
			{
				if (!quiet) Msg.Show($"This is not a MULTOS ALU file.\n\n{error}", "ALU Viewer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return false;
			}
			alu.FindKeys(alu.Pan.Length > 0 ? KeyStore.ForPan(alu.Pan) : null);
			_alu = alu; _name = MaskedName(name);
			_layout = AluLayout.Load(alu.AppletId);
			_parser.UseScheme(Scheme);
			Build();
			_export.Enabled = true; _map.Enabled = true;
			return true;
		}

		// A file name that carries a full PAN shows it masked (first 6 and last 4
		// digits on their own, as job file names use, are allowed).
		private static string MaskedName(string name) =>
			System.Text.RegularExpressions.Regex.Replace(name, @"\d{13,19}", m => TransactionReport.MaskPan(m.Value) ?? m.Value);

		public AluFile? Alu => _alu;
		public string Summary => _summary.Text;
		public TreeNodeCollection Nodes => _tree.Nodes;

		private SchemeCatalog? Scheme => _alu == null ? null : TagCatalog.Current.FindByAid(_alu.Aid);

		// ── The tree: structure only; each node knows what to show ──────────
		private sealed class NodeInfo
		{
			public Action<Writer> Render = _ => { };
		}

		private static TreeNode Node(string text, Action<Writer> render) => new(text) { Tag = new NodeInfo { Render = render } };

		private void Build()
		{
			var a = _alu!;
			_tree.BeginUpdate();
			_tree.Nodes.Clear();
			var root = Node($"ALU  {_name}", WriteAll);
			_tree.Nodes.Add(root);
			root.Nodes.Add(Node($"Header · {(a.Protected ? "protected" : "unprotected: data and keys in clear")}", WriteHeader));
			root.Nodes.Add(Node($"Code record · {a.Code.Length} bytes", w => WriteCode(w)));

			var dir = Node($"DIR record · {a.Dir.Length} bytes", WriteDir);
			AddTlvNodes(dir, a.DirHex);
			root.Nodes.Add(dir);

			var fci = Node($"FCI record · {a.FciEntries.Count} SELECT response(s)", WriteFci);
			for (int i = 0; i < a.FciEntries.Count; i++)
			{
				int k = i;
				var n = Node($"SELECT response {i + 1}{FciKind(i)}", w => WriteFciEntry(w, k));
				AddTlvNodes(n, a.FciEntries[i]);
				fci.Nodes.Add(n);
			}
			root.Nodes.Add(fci);

			var data = Node($"Data record · {a.Data.Length} bytes", WriteRecords);
			var recs = Node($"Card records ({a.Records.Count})", WriteRecords);
			foreach (var r in a.Records)
			{
				var rec = r;
				var rn = Node($"Record {r.Number}{(r.Blank ? " · not personalised" : "")}", w => WriteRecord(w, rec));
				AddTlvNodes(rn, r.Body);
				recs.Nodes.Add(rn);
			}
			data.Nodes.Add(recs);
			data.Nodes.Add(Node(a.KeyProfileName.Length > 0 ? $"Keys · profile {a.KeyProfileName}" : "Keys · not identified", WriteKeys));
			data.Nodes.Add(Node("Application internal area · not shown", WriteInternal));
			root.Nodes.Add(data);
			root.Nodes.Add(Node(a.Signature.Length > 0 ? $"Application signature · {a.Signature.Length} bytes" : "Application signature · absent", WriteHeader));
			root.Nodes.Add(Node(a.Ktu.Length > 0 ? $"KTU · {a.Ktu.Length} bytes" : "KTU · absent", WriteHeader));

			root.Expand();
			foreach (TreeNode n in root.Nodes) if (n.Text.StartsWith("Data record")) n.Expand();
			recs.Expand();
			_tree.EndUpdate();
			_tree.SelectedNode = root;

			var sch = Scheme;
			_summary.Text = $"{_name}  ·  AID {(a.Aid.Length > 0 ? a.Aid : "—")}{(sch != null ? $" ({sch.Name})" : "")}  ·  PAN {(a.Pan.Length > 0 ? Sensitive.Pan(a.Pan) : "—")}  ·  {a.Records.Count} records  ·  "
				+ (a.Protected ? "protected ALU" : "unprotected ALU (no signature, no KTU)");
		}

		private string FciKind(int i)
		{
			string pdol = Ber.Find(Ber.Find(Ber.Inner6F(_alu!.FciEntries[i]), "A5") ?? "", "9F38") ?? "";
			return pdol.Contains("9F66", StringComparison.OrdinalIgnoreCase) ? " (contactless)" : i == 0 ? " (contact)" : "";
		}

		// A TLV node selects its own subtree in the pane.
		private void AddTlvNodes(TreeNode parent, string hex)
		{
			foreach (var (tag, value) in Ber.Walk(hex))
			{
				string t = tag, v = value;
				var n = Node($"{tag}  {_parser.GetTagName(tag)}", w => WriteTlv(w, t + HexUtil.BerLength(v.Length / 2) + v, 0));
				parent.Nodes.Add(n);
				if (Constructed(tag)) AddTlvNodes(n, value);
			}
		}

		private static bool Constructed(string tag) => (Convert.ToInt32(tag.Substring(0, 2), 16) & 0x20) != 0;

		// ── Rendering in the Parser's format ─────────────────────────────────
		private sealed class Writer
		{
			public readonly List<(string Text, Color Color, bool Bold)> Segs = new();
			public void Add(string text, Color color, bool bold = true) => Segs.Add((text, color, bold));
			public void Line() => Segs.Add((Environment.NewLine, Color.Empty, false));
			public string Plain => string.Concat(Segs.Select(s => s.Text));
		}

		// The Parser's palette (EmvTlvParser.FormatOutputColored), light and dark.
		private static bool Dark => Theme.IsDark;
		private static Color ColSection => Dark ? Color.FromArgb(109, 166, 240) : Color.FromArgb(58, 120, 210);
		private static Color ColLabel => Dark ? Color.FromArgb(197, 143, 226) : Color.FromArgb(148, 0, 211);
		private static Color ColTag => Dark ? Color.FromArgb(226, 161, 90) : Color.FromArgb(180, 80, 0);
		private static Color ColName => Dark ? Color.FromArgb(122, 197, 138) : Color.FromArgb(0, 100, 0);
		private static Color ColLength => Dark ? Color.FromArgb(160, 148, 226) : Color.FromArgb(100, 80, 180);
		private static Color ColValue => Dark ? Color.FromArgb(240, 145, 104) : Color.FromArgb(255, 69, 0);
		private static Color ColDecoded => Dark ? Color.FromArgb(232, 128, 126) : Color.FromArgb(160, 30, 30);
		private static Color ColRecord => Dark ? Color.FromArgb(232, 143, 93) : Color.FromArgb(211, 84, 0);
		private static Color ColText => Theme.P.Ink;
		private static Color ColNote => Theme.P.InkMuted;

		private void Show(TreeNode? node)
		{
			if (node?.Tag is not NodeInfo info) return;
			var w = new Writer();
			info.Render(w);
			Paint(w);
		}

		private void Paint(Writer w)
		{
			_output.SuspendLayout();
			_output.Clear();
			var regular = UiFonts.Mono; var bold = UiFonts.MonoStrong;
			foreach (var (text, color, b) in w.Segs)
			{
				_output.SelectionStart = _output.TextLength;
				_output.SelectionLength = 0;
				_output.SelectionColor = color.IsEmpty ? ColText : color;
				_output.SelectionFont = b ? bold : regular;
				_output.AppendText(text);
			}
			_output.SelectionStart = 0;
			_output.ResumeLayout();
		}

		private static void Section(Writer w, string title) { if (w.Segs.Count > 0) w.Line(); w.Add(title, ColSection); w.Line(); }
		private static void Note(Writer w, string text) { w.Add(text, ColNote, bold: false); w.Line(); }

		// "Record: n, Offset: 0C90, Length: 34", in the style of the Parser's DGI header.
		private static void RecordHeader(Writer w, string label, string id, string? offset, int length)
		{
			w.Add($"{label}: ", ColLabel); w.Add(id, ColRecord);
			if (offset != null) { w.Add(", Offset: ", ColLabel); w.Add(offset, ColRecord); }
			w.Add(", Length: ", ColLabel); w.Add(length.ToString("X2"), ColLength);
			w.Line();
		}

		// decode = false: a spare template (zero values) is listed without the
		// Parser's decoding, which would only report its zeros as invalid data.
		private void WriteTlv(Writer w, string hex, int depth, bool decode = true)
		{
			foreach (var (tag, value) in Ber.Walk(hex))
			{
				w.Add(new string('\t', depth + 1), ColText);
				w.Add("Tag: ", ColLabel); w.Add(tag.PadLeft(4), ColTag);
				w.Add(", Tag Name: ", ColLabel); w.Add(_parser.GetTagName(tag), ColName);
				w.Add(", Length: ", ColLabel); w.Add((value.Length / 2).ToString("X2"), ColLength);
				w.Add(", Value: ", ColLabel);
				if (Constructed(tag)) { w.Add(Sensitive.MaskTlvHex(value), ColValue); w.Line(); WriteTlv(w, value, depth + 1, decode); continue; }
				if (decode) ValueSegments(w, DescribeMasked(tag, value));
				else w.Add(Sensitive.IsSensitive(tag) ? Sensitive.Value(tag, value) : value, ColNote, bold: false);
				w.Line();
			}
		}

		// "hex  -->  decoded [state]": the state green, or red for a failure.
		private void ValueSegments(Writer w, string v)
		{
			int arrow = v.IndexOf("-->", StringComparison.Ordinal);
			if (arrow < 0) { w.Add(v, ColValue); return; }
			w.Add(v.Substring(0, arrow), ColValue);
			string decoded = v.Substring(arrow);
			int bs = decoded.LastIndexOf('['), be = decoded.LastIndexOf(']');
			if (bs < 0 || be < bs) { w.Add(decoded, ColDecoded); return; }
			if (bs > 0) w.Add(decoded.Substring(0, bs), ColDecoded);
			string state = decoded.Substring(bs, be - bs + 1);
			w.Add(state, Theme.Bar(_parser.IsFailureState(state) ? Theme.Status.Fail : Theme.Status.Pass));
			if (be + 1 < decoded.Length) w.Add(decoded.Substring(be + 1), ColDecoded);
		}

		// The Parser's decoding, with every PAN masked and the effective and
		// expiry dates checked against each other.
		public string DescribeMasked(string tag, string value)
		{
			string s = _parser.Describe(tag, value);
			if (Sensitive.PanOf(tag, value) is { Length: > 0 } pan)
			{
				string masked = Sensitive.Pan(pan);
				s = s.Replace(_parser.PanText(pan), masked).Replace(pan, masked)
					 .Replace(HexUtil.Hex(Encoding.ASCII.GetBytes(pan)), HexUtil.Hex(Encoding.ASCII.GetBytes(masked)));
			}
			if (tag is "5F24" or "5F25" && CrossDateProblem(tag, value) is { } problem && s.LastIndexOf(']') is int end and > 0)
				s = s.Substring(0, end) + " · Invalid: " + problem + s.Substring(end);
			return s;
		}

		private string? CrossDateProblem(string tag, string value)
		{
			if (Date(value) is not { } d) return null;
			if (tag == "5F24" && OtherDate("5F25") is { } eff && eff >= d) return "expiry not after the effective date";
			if (tag == "5F25" && OtherDate("5F24") is { } exp && d >= exp) return "effective date not before the expiry";
			return null;
		}

		private static DateTime? Date(string yymmdd) =>
			yymmdd.Length == 6 && yymmdd.All(char.IsDigit) && DateTime.TryParseExact("20" + yymmdd, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var d) ? d : null;

		// The card's other date, from its personalised records.
		private DateTime? OtherDate(string tag) =>
			_alu?.Records.Where(r => !r.Blank).Select(r => Ber.Find(r.Body, tag)).Where(v => v != null).Select(v => Date(v!)).FirstOrDefault(d => d != null);

		// ── The parts ────────────────────────────────────────────────────────
		private void WriteAll(Writer w)
		{
			WriteHeader(w);
			WriteCode(w);
			WriteDir(w);
			WriteFci(w);
			WriteRecords(w);
			WriteKeys(w);
			WriteInternal(w);
		}

		private void WriteHeader(Writer w)
		{
			var a = _alu!;
			Section(w, "MULTOS Application Load Unit");
			void Row(string k, string v) { w.Add(k.PadRight(18), ColLabel); w.Add(v, ColRecord); w.Line(); }
			Row("MCD number", a.McdBound ? a.Mcd : $"{a.Mcd} (not bound to one card)");
			Row("Code record", $"{a.Code.Length} bytes ({a.CodeKind})");
			Row("Data record", $"{a.Data.Length} bytes");
			Row("DIR record", $"{a.Dir.Length} bytes");
			Row("FCI record", $"{a.Fci.Length} bytes, {a.FciEntries.Count} SELECT response(s)");
			Row("Signature", a.Signature.Length > 0 ? $"{a.Signature.Length} bytes" : "absent");
			Row("KTU", a.Ktu.Length > 0 ? $"{a.Ktu.Length} bytes (encrypted)" : "absent");
			Row("AID", a.Aid.Length > 0 ? a.Aid + (Scheme != null ? $" ({Scheme.Name})" : "") : "—");
			Row("PAN / PSN", $"{(a.Pan.Length > 0 ? Sensitive.Pan(a.Pan) : "—")} / {(a.Psn.Length > 0 ? a.Psn : "—")}");
			Note(w, a.Protected ? "Protected ALU: parts are signed or encrypted." : "Unprotected ALU: no signature and no KTU, so the personalisation data, keys included, is in clear. Handle the file as sensitive.");
		}

		private void WriteCode(Writer w)
		{
			var a = _alu!;
			Section(w, "Code record");
			RecordHeader(w, "Code", a.CodeKind, null, a.Code.Length);
		}

		private void WriteDir(Writer w)
		{
			var a = _alu!;
			Section(w, "DIR record (EF DIR entry)");
			RecordHeader(w, "DIR", "61", null, a.Dir.Length);
			WriteTlv(w, a.DirHex, 0);
		}

		private void WriteFci(Writer w) { for (int i = 0; i < _alu!.FciEntries.Count; i++) WriteFciEntry(w, i); }

		private void WriteFciEntry(Writer w, int i)
		{
			string f = _alu!.FciEntries[i];
			Section(w, $"FCI record · SELECT response {i + 1}{FciKind(i)}");
			RecordHeader(w, "FCI", (i + 1).ToString(), null, f.Length / 2);
			WriteTlv(w, f, 0);
		}

		private void WriteRecords(Writer w)
		{
			Section(w, $"Card records ({_alu!.Records.Count})");
			foreach (var r in _alu.Records) WriteRecord(w, r, header: false);
		}

		private void WriteRecord(Writer w, AluRecord r) => WriteRecord(w, r, header: true);

		private void WriteRecord(Writer w, AluRecord r, bool header)
		{
			if (header) Section(w, $"Card record {r.Number}");
			RecordHeader(w, "Record", r.Number.ToString(), r.Offset.ToString("X4"), r.Length);
			if (r.Blank) Note(w, "\tNot personalised: a spare template with zero values (listed, not decoded). The card's data is in the personalised records.");
			WriteTlv(w, HexUtil.Hex(_alu!.Data, r.Offset, r.Length), 0, decode: !r.Blank);
		}

		private void WriteKeys(Writer w)
		{
			var a = _alu!;
			Section(w, "Keys");
			if (a.KeyProfileName.Length == 0)
			{
				Note(w, $"No issuer key profile matches BIN {(a.Pan.Length >= 6 ? a.Pan.Substring(0, 6) : "—")}. Add one under Settings > Issuer Keys: the card's master keys are then derived from the IMKs, located in the data record and shown here by KCV only.");
				return;
			}
			Note(w, $"Derived from the IMKs of the profile {a.KeyProfileName} with this PAN and PSN, and searched for in the data record. Values are never shown.");
			foreach (var k in a.Keys)
			{
				w.Add("\t" + k.Name.PadRight(34), ColName); w.Add(Sensitive.Key(k.Length, k.Kcv), ColValue);
				w.Add(k.Found ? $"  [Found at data offset 0x{k.Offset:X4}]" : "  [Invalid: NOT found in the data]", Theme.Bar(k.Found ? Theme.Status.Pass : Theme.Status.Fail));
				w.Line();
			}
		}

		private void WriteInternal(Writer w)
		{
			var a = _alu!;
			Section(w, "Application internal area");
			if (_layout is { Fields.Count: > 0 } lay)
			{
				Note(w, $"Fields mapped for {lay.Applet} (learnt {lay.Learnt}); the bytes in between stay hidden. Keys show by KCV only.");
				foreach (var f in lay.Fields.Where(f => f.Offset + f.Length <= a.Data.Length))
				{
					string v = HexUtil.Hex(a.Data, f.Offset, f.Length);
					w.Add($"\t0x{f.Offset:X4}  ", ColRecord);
					w.Add("Tag: ", ColLabel); w.Add(f.Tag.PadLeft(4), ColTag);
					w.Add(", Tag Name: ", ColLabel); w.Add(f.Name, ColName);
					w.Add(", Length: ", ColLabel); w.Add(f.Length.ToString("X2"), ColLength);
					w.Add(", Value: ", ColLabel);
					if (f.Key) w.Add(Sensitive.Key(f.Length, KcvOf(v)), ColValue);
					else ValueSegments(w, DescribeMasked(f.Tag, v));
					w.Line();
				}
			}
			else Note(w, "The application's own parameters, counters and keys. Not shown: it holds secret keys in clear. Map from XEMV… names its fields from the data this ALU was personalised from.");
			foreach (var (s, l) in a.InternalAreas()) { w.Add($"\t0x{s:X4}–0x{s + l - 1:X4}", ColRecord); w.Add($"  ({l} bytes)  unmapped bytes not shown", ColNote, bold: false); w.Line(); }
		}

		private static string KcvOf(string key) { try { return key.Length is 32 or 48 ? EmvCrypto.Kcv(key) : "—"; } catch { return "—"; } }

		// Learn the internal layout from the perso data and keep it for this applet.
		public int MapFrom(string persoText)
		{
			if (_alu == null) return 0;
			var learnt = AluMapper.Learn(_alu, persoText, _alu.AppletId);
			if (learnt.Fields.Count == 0) return 0;
			learnt.Save();
			_layout = learnt;
			Build();
			return learnt.Fields.Count;
		}

		private void MapFromFile()
		{
			using var dlg = new OpenFileDialog { Title = "XEMV / TLV data of this card", Filter = "Text (*.txt;*.xemv)|*.txt;*.xemv|All files (*.*)|*.*" };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			int n;
			try { n = MapFrom(File.ReadAllText(dlg.FileName)); }
			catch (Exception ex) { Msg.Show($"The data could not be read.\n\n{ex.Message}", "ALU Viewer", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
			Msg.Show(n > 0 ? $"{n} fields of the internal area were named and saved for {_alu!.AppletId}. Later ALUs of this applet show them too." : "No value of that data was found exactly once in the internal area: check it belongs to this card.", "ALU Viewer", MessageBoxButtons.OK, n > 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
		}

		// ── Export and tests ─────────────────────────────────────────────────
		// What the pane shows for a node, as plain text.
		public string TextOf(TreeNode node)
		{
			var w = new Writer();
			(node.Tag as NodeInfo)?.Render(w);
			return w.Plain;
		}

		// The whole ALU decoded, masked as shown on screen.
		public string ExportText()
		{
			if (_alu == null) return "";
			var w = new Writer();
			WriteAll(w);
			return "ALU Viewer export — PAN masked, keys shown by KCV only" + Environment.NewLine + _summary.Text + Environment.NewLine + w.Plain;
		}

		private void Export()
		{
			if (_alu == null) return;
			using var dlg = new SaveFileDialog { Title = "Export ALU (masked)", Filter = "Text (*.txt)|*.txt", FileName = Path.GetFileNameWithoutExtension(_name) + "_masked.txt" };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			File.WriteAllText(dlg.FileName, ExportText());
		}
	}
}
