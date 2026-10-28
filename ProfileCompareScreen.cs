using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace TLV_Parser
{
	// Screens > Data > Profile Compare: card data (XEMV / TLV text or a MULTOS
	// ALU) against a card profile (Visa VPA Technical Report, scheme profile
	// specification PDF). Input on the first tab, the per-tag result on the second.
	public sealed class ProfileCompareScreen : UserControl
	{
		private readonly TextBox _data;
		private readonly TextBox _specPath;
		private readonly ComboBox _profiles;
		private readonly Label _dataNote;
		private readonly ListView _list;
		private readonly UiKit.Banner _banner;
		private readonly Button _export;
		private readonly Action<int> _selectView;
		private readonly EmvTlvParser _parser = new();
		private ProfileSpec? _spec;
		private AluFile? _alu;
		private string _aluName = "";
		private List<CompareRow> _rows = new();
		private readonly ToolTip _tips = new();

		public ProfileCompareScreen()
		{
			Dock = DockStyle.Fill; BackColor = UiKit.Canvas; Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);

			// The same segmented switch the Card Reader uses for its two result views.
			var input = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
			var result = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Visible = false };
			var views = UiKit.Segmented(new[] { "Input", "Comparison" }, i => { input.Visible = i == 0; result.Visible = i == 1; }, out _selectView);
			views.Dock = DockStyle.Left; views.Width = 360;
			var viewRow = new Panel { Dock = DockStyle.Top, Height = Theme.H.Default + Theme.S.Md, BackColor = Color.Transparent, Padding = new Padding(0, 0, 0, Theme.S.Md) };
			viewRow.Controls.Add(views);
			Controls.Add(input);
			Controls.Add(result);
			Controls.Add(viewRow);

			// ── Input tab ──
			var openAlu = UiKit.GhostButton("Open ALU…", 140, Glyph.Open, "Load a MULTOS ALU file as the card data", _tips);
			var openText = UiKit.GhostButton("Open XEMV…", 150, Glyph.Open, "Load XEMV / TLV data from a text file", _tips);
			var clear = UiKit.GhostButton("Clear", 110, Glyph.Clear, "Clear the card data and the comparison (the profile stays loaded)", _tips);
			openAlu.Click += (s, e) => OpenAlu();
			openText.Click += (s, e) => OpenText();
			clear.Click += (s, e) => Clear();
			var dataCard = UiKit.SectionCard("Card data · XEMV / TLV or ALU", out var dataBody, clear, openAlu, openText);
			_data = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Font = UiFonts.Mono, BorderStyle = BorderStyle.None, AcceptsReturn = true, MaxLength = 0 };
			UiKit.Themed(_data, c => { c.BackColor = Theme.P.SurfaceSunken; c.ForeColor = Theme.P.Ink; });
			_data.TextChanged += (s, e) => { if (_data.Focused && _alu != null) { _alu = null; _dataNote!.Text = DataHint; } };
			_dataNote = UiKit.Hint(DataHint);
			_dataNote.Dock = DockStyle.Bottom; _dataNote.AutoSize = false; _dataNote.Height = 24;
			dataBody.Controls.Add(UiKit.Sunken(_data));
			dataBody.Controls.Add(_dataNote);

			var browse = UiKit.GhostButton("Browse…", 120, Glyph.Open, "A VPA Technical Report (.html) or a profile specification (.pdf)", _tips);
			browse.Click += (s, e) => BrowseSpec();
			_specPath = UiKit.Field("VPA Technical Report (.html) or profile specification (.pdf)", 500);
			_specPath.ReadOnly = true;
			_profiles = UiKit.Dropdown();
			var compare = UiKit.PrimaryButton("Compare", 140, Glyph.Compare, "Compare the card data with the selected profile", _tips);
			compare.Click += (s, e) => RunCompare();

			var specCard = UiKit.SectionCard("Card profile · VPA / CPV", out var specBody);
			var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Color.Transparent };
			stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			var pathRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = UiKit.ControlHeight, ColumnCount = 2, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, Theme.S.Md) };
			pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
			var shell = UiKit.InputShell(_specPath); shell.Dock = DockStyle.Fill; shell.Margin = new Padding(0, 0, Theme.S.Sm, 0);
			browse.Dock = DockStyle.Fill; browse.Margin = new Padding(0);
			pathRow.Controls.Add(shell, 0, 0); pathRow.Controls.Add(browse, 1, 0);
			UiKit.AddRow(stack, UiKit.FieldLabel("Specification file"));
			UiKit.AddRow(stack, pathRow);
			UiKit.AddRow(stack, UiKit.FieldBlock(UiKit.FieldLabel("Profile"), UiKit.ComboShell(_profiles), "A specification with several profiles (e.g. Jaywan 001–013): pick the one this card follows."));
			compare.Margin = new Padding(0, Theme.S.Sm, 0, 0);
			UiKit.AddRow(stack, compare);
			specBody.Controls.Add(stack);
			specCard.Dock = DockStyle.Top; specCard.Height = 290;

			var inputWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
			dataCard.Dock = DockStyle.Fill;
			var gap = new Panel { Dock = DockStyle.Top, Height = Theme.S.Md, BackColor = Color.Transparent };
			inputWrap.Controls.Add(dataCard);
			inputWrap.Controls.Add(gap);
			inputWrap.Controls.Add(specCard);
			input.Controls.Add(inputWrap);

			// ── Comparison tab ──
			_export = UiKit.GhostButton("Export (masked)", 185, Glyph.Export, "Save the comparison as CSV, PAN and track data masked", _tips);
			_export.Enabled = false;
			_export.Click += (s, e) => Export();
			var resCard = UiKit.SectionCard("Comparison", out var resBody, _export);
			_banner = new UiKit.Banner { Dock = DockStyle.Top };
			_banner.Set(Theme.Status.Idle, "Nothing compared yet", "Load card data and a profile on the Input tab, then press Compare.");
			_list = new ListView { Dock = DockStyle.Fill, View = View.Details, HideSelection = false, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true };
			_list.Columns.Add("Tag", 70);
			_list.Columns.Add("Tag name", 260);
			_list.Columns.Add("DGI / record", 130);
			_list.Columns.Add("Profile value", 260);
			_list.Columns.Add("Card value", 260);
			_list.Columns.Add("Verdict", 110);
			_list.Resize += (s, e) => FitColumns();
			UiKit.StyleList(_list, 5, item => StatusOf((CompareRow)item.Tag!),
				cellColor: (item, col) => col == 4 && ((CompareRow)item.Tag!).Verdict == CompareVerdict.Mismatch ? Theme.Fg(Theme.Status.Fail) : null);
			var gap2 = new Panel { Dock = DockStyle.Top, Height = Theme.S.Md, BackColor = Color.Transparent };
			resBody.Controls.Add(UiKit.Sunken(_list, 1));
			resBody.Controls.Add(gap2);
			resBody.Controls.Add(_banner);
			result.Controls.Add(resCard);
		}

		private const string DataHint = "Paste XEMV / TLV data, open a text file, or open an ALU.";

		// Share of the width per column: tag, name, location, profile value, card value, verdict.
		private static readonly float[] ColumnShares = { 0.06f, 0.20f, 0.12f, 0.24f, 0.28f, 0.10f };

		private void FitColumns()
		{
			int width = _list.ClientSize.Width - 2;
			if (width < 200) return;
			_list.BeginUpdate();
			int used = 0;
			for (int i = 0; i < _list.Columns.Count; i++)
			{
				int w = i == _list.Columns.Count - 1 ? width - used : (int)(width * ColumnShares[i]);
				_list.Columns[i].Width = w;
				used += w;
			}
			_list.EndUpdate();
		}

		public void Clear()
		{
			_alu = null; _aluName = "";
			_data.Text = "";
			_dataNote.Text = DataHint;
			_rows = new();
			_list.Items.Clear();
			_export.Enabled = false;
			_banner.Set(Theme.Status.Idle, "Nothing compared yet", "Load card data and a profile on the Input tab, then press Compare.");
			_selectView(0);
		}

		private static Theme.Status StatusOf(CompareRow r) => r.Verdict switch
		{
			CompareVerdict.Match => Theme.Status.Pass,
			CompareVerdict.Mismatch or CompareVerdict.Missing => Theme.Status.Fail,
			CompareVerdict.Extra => Theme.Status.Warn,
			CompareVerdict.Present => Theme.Status.Info,
			_ => Theme.Status.Idle
		};

		public IReadOnlyList<CompareRow> Rows => _rows;
		public ProfileSpec? Spec => _spec;

		// ── Inputs ──
		private void OpenAlu()
		{
			using var dlg = new OpenFileDialog { Title = "Open ALU", Filter = "MULTOS ALU (*.alu)|*.alu|All files (*.*)|*.*" };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			try
			{
				if (!AluFile.TryParse(File.ReadAllBytes(dlg.FileName), out var alu, out var error)) { Msg.Show($"This is not a MULTOS ALU file.\n\n{error}", "Profile Compare", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
				LoadAlu(alu, Path.GetFileName(dlg.FileName));
			}
			catch (Exception ex) { Msg.Show($"The file could not be read.\n\n{ex.Message}", "Profile Compare", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
		}

		public void LoadAlu(AluFile alu, string name)
		{
			_alu = alu; _aluName = name;
			_data.Text = "";
			_dataNote.Text = $"ALU {System.Text.RegularExpressions.Regex.Replace(name, @"\d{13,19}", m => Sensitive.Pan(m.Value))} · {alu.Records.Count} records · AID {alu.Aid}. Pasting text replaces it.";
		}

		private void OpenText()
		{
			using var dlg = new OpenFileDialog { Title = "Open XEMV / TLV data", Filter = "Text (*.txt;*.xemv)|*.txt;*.xemv|All files (*.*)|*.*" };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			try { _alu = null; _data.Text = File.ReadAllText(dlg.FileName); _dataNote.Text = DataHint; }
			catch (Exception ex) { Msg.Show($"The file could not be read.\n\n{ex.Message}", "Profile Compare", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
		}

		private void BrowseSpec()
		{
			using var dlg = new OpenFileDialog { Title = "Open card profile", Filter = "VPA report or profile spec (*.html;*.htm;*.pdf)|*.html;*.htm;*.pdf|All files (*.*)|*.*" };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			LoadSpec(dlg.FileName);
		}

		public bool LoadSpec(string path)
		{
			try { _spec = ProfileSpec.Load(path); }
			catch (Exception ex) { Msg.Show($"The profile could not be read.\n\n{ex.Message}", "Profile Compare", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
			_specPath.Text = path;
			_profiles.Items.Clear();
			foreach (var p in _spec.Profiles) _profiles.Items.Add(p);
			_profiles.SelectedIndex = 0;
			return true;
		}

		public void SetData(string xemv) { _alu = null; _data.Text = xemv; }

		// ── Compare ──
		public void RunCompare()
		{
			if (_spec == null || _profiles.SelectedItem is not CardProfile profile) { Msg.Show("Browse a VPA Technical Report or a profile specification first.", "Profile Compare"); return; }
			List<CardTag> card;
			try
			{
				if (_alu != null) card = ProfileComparer.FromAlu(_alu, AluLayout.Load(_alu.AppletId));
				else if (_data.Text.Trim().Length > 0) card = ProfileComparer.FromXemv(_data.Text, _parser);
				else { Msg.Show("Paste XEMV / TLV data or open an ALU first.", "Profile Compare"); return; }
			}
			catch (Exception ex) { Msg.Show($"The card data could not be parsed.\n\n{ex.Message}", "Profile Compare", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

			_rows = ProfileComparer.Compare(profile, card);
			var names = new EmvTlvParser();
			_list.BeginUpdate();
			_list.Items.Clear();
			foreach (var r in _rows)
			{
				if (r.Name.Length == 0) r.Name = names.GetTagName(r.Tag);
				_list.Items.Add(new ListViewItem(new[] { r.Tag, r.Name, r.Location, Spaced(r.Expected), Spaced(r.Actual), r.VerdictText }) { Tag = r, ToolTipText = $"Profile: {r.Expected}\nCard: {r.Actual}" });
			}
			_list.EndUpdate();

			int Count(CompareVerdict v) => _rows.Count(r => r.Verdict == v);
			int bad = Count(CompareVerdict.Mismatch) + Count(CompareVerdict.Missing);
			string detail = $"{Count(CompareVerdict.Match)} match, {Count(CompareVerdict.Mismatch)} mismatch, {Count(CompareVerdict.Missing)} missing, {Count(CompareVerdict.Present)} issuer-defined present, {Count(CompareVerdict.NotPresent)} optional absent, {Count(CompareVerdict.Extra)} not in profile";
			_banner.Set(bad > 0 ? Theme.Status.Fail : Theme.Status.Pass, bad > 0 ? $"{bad} DIFFERENCES — {profile.Name}" : $"MATCHES — {profile.Name}", detail);
			_export.Enabled = true;
			_selectView(1);
			FitColumns();
		}

		private static string Spaced(string hex) =>
			hex.Length > 2 && HexUtil.IsHex(hex) ? string.Join(" ", Enumerable.Range(0, hex.Length / 2).Select(i => hex.Substring(i * 2, 2))) : hex;

		public string ExportCsv()
		{
			static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
			var sb = new StringBuilder();
			sb.AppendLine("Tag,Tag name,DGI / record,Profile value,Card value,Verdict");
			foreach (var r in _rows) sb.AppendLine(string.Join(",", new[] { r.Tag, r.Name, r.Location, r.Expected, r.Actual, r.VerdictText }.Select(Q)));
			return sb.ToString();
		}

		private void Export()
		{
			using var dlg = new SaveFileDialog { Title = "Export comparison (masked)", Filter = "CSV (*.csv)|*.csv", FileName = "profile-compare.csv" };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			File.WriteAllText(dlg.FileName, ExportCsv());
		}
	}
}
