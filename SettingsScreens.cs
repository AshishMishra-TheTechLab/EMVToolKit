using System.Drawing;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace TLV_Parser
{
	// Shared layout of the settings screens: a list on the left, the editor on
	// the right, the buttons and a status line under the editor.
	public abstract class ListEditorScreen : UserControl
	{
		protected readonly ListBox List;
		protected readonly TableLayoutPanel Stack;
		protected readonly Label Status;
		protected readonly FlowLayoutPanel Buttons;

		protected ListEditorScreen(string listCaption, string editorCaption)
		{
			Dock = DockStyle.Fill;
			BackColor = UiKit.Canvas;
			Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
			var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = UiKit.Canvas };
			UiKit.Themed(grid, c => c.BackColor = Theme.P.Canvas);
			grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
			grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

			List = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = UiFonts.Body, IntegralHeight = false, BackColor = Theme.P.Surface, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34 };
			UiKit.Themed(List, c => { c.BackColor = Theme.P.Surface; c.Invalidate(); });
			// Selection uses the same accent bar and tint as the nav rail.
			List.DrawItem += (s, e) =>
			{
				if (e.Index < 0) return;
				bool sel = (e.State & DrawItemState.Selected) != 0;
				using (var b = new SolidBrush(Theme.P.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
				if (sel)
				{
					var row = new Rectangle(e.Bounds.X + Theme.S.Xs, e.Bounds.Y + 1, e.Bounds.Width - Theme.S.Sm, e.Bounds.Height - 2);
					e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
					using var path = UiKit.Rounded(row, Theme.R.Button);
					using (var b = new SolidBrush(Theme.P.AccentSubtle)) e.Graphics.FillPath(b, path);
					using (var b = new SolidBrush(Theme.P.Accent)) e.Graphics.FillRectangle(b, row.X, row.Y + 5, 3, row.Height - 10);
				}
				TextRenderer.DrawText(e.Graphics, List.Items[e.Index]?.ToString() ?? "", sel ? UiFonts.BodyStrong : List.Font,
					new Rectangle(e.Bounds.X + Theme.S.Md, e.Bounds.Y, e.Bounds.Width - Theme.S.Lg, e.Bounds.Height),
					sel ? Theme.P.Accent : Theme.P.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
			};
			var left = UiKit.SectionCard(listCaption, out var listBody);
			left.Margin = new Padding(0, 0, Theme.S.Md, 0);
			listBody.Padding = new Padding(Theme.S.Xs, Theme.S.Xs, Theme.S.Xs, Theme.S.Sm);
			listBody.Controls.Add(List);

			var right = UiKit.Card();
			Stack = UiKit.FormStack(right);
			UiKit.AddHeader(Stack, editorCaption, "");
			Buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent, Padding = new Padding(Theme.S.Xl, Theme.S.Sm, Theme.S.Xl, Theme.S.Xs) };
			Status = new Label { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(Theme.S.Xl + 2, Theme.S.Xs, Theme.S.Xl, 0), ForeColor = UiKit.TextSecondary, Font = UiFonts.Micro };
			right.Controls.Add(Buttons);
			right.Controls.Add(Status);
			Buttons.SendToBack(); Status.SendToBack();

			grid.Controls.Add(left, 0, 0);
			grid.Controls.Add(right, 1, 0);
			Controls.Add(grid);
		}

		protected static TextBox Field(string placeholder, int max = 200) => UiKit.Field(placeholder, max);
		protected static TextBox Multi(string placeholder)
		{
			var t = UiKit.Field(placeholder, 20000);
			t.Multiline = true; t.ScrollBars = ScrollBars.Vertical; t.AcceptsReturn = true; t.WordWrap = false;
			return t;
		}
		protected void Row(string label, Control input, int height = 0)
			=> UiKit.AddRow(Stack, UiKit.FieldBlock(UiKit.FieldLabel(label), input is TextBox tb ? UiKit.InputShell(tb, height > 0 ? height : UiKit.ControlHeight) : input, ""));
		protected void Row2(string l1, TextBox a, string l2, TextBox b, int height = 0)
			=> UiKit.AddRow(Stack, UiKit.TwoColumns(UiKit.FieldBlock(UiKit.FieldLabel(l1), UiKit.InputShell(a, height > 0 ? height : UiKit.ControlHeight), ""), UiKit.FieldBlock(UiKit.FieldLabel(l2), UiKit.InputShell(b, height > 0 ? height : UiKit.ControlHeight), "")));
		protected void Say(string text, bool error = false) { Status.Text = text; Status.ForeColor = Theme.Fg(error ? Theme.Status.Fail : Theme.Status.Pass); }

		protected static List<string> Items(string text) =>
			Regex.Split(text ?? "", @"[\s,;]+").Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToList();
	}

	// ── Schemes ──────────────────────────────────────────────────────────
	// Every scheme the tool knows: its RID and AIDs (used to find the card's
	// application), the IAD layout and the data elements its test cases check,
	// the GET DATA objects of a full read, and its proprietary tag names. A
	// shipped scheme can be overridden; the user's schemes live in their profile.
	public sealed class SchemesScreen : ListEditorScreen
	{
		private readonly TextBox _name, _rid, _aids, _iadPrefixes, _iadLengths, _reqContact, _reqContactless, _recContact, _recContactless, _getData, _tags, _note;
		private readonly Button _new, _save, _delete;
		private SchemeCatalog? _current;

		public SchemesScreen() : base("SCHEMES", "SCHEME DEFINITION")
		{
			_name = Field("Scheme name, for example Metro Transit"); _rid = Field("A000000003  (5 bytes, empty for closed loop)", 10);
			_aids = Multi("One AID per line, for example A0000000031010");
			_iadPrefixes = Field("First byte(s) of the IAD, for example 06, 1F"); _iadLengths = Field("IAD lengths in bytes, for example 18, 32");
			_reqContact = Field("Tags, for example 9F07 9F08 8E"); _reqContactless = Field("Tags, for example 57 9F10 9F26");
			_recContact = Field("Tags"); _recContactless = Field("Tags");
			_getData = Field("Tags fetched with GET DATA, for example DF13 DF34");
			_tags = Multi("One per line: TAG = Name   or   TAG = Name [dol]");
			_note = Field("Notes");
			Row2("Name", _name, "RID", _rid);
			Row("AIDs (tried when the card has no payment directory)", _aids, 90);
			Row2("IAD first bytes", _iadPrefixes, "IAD lengths", _iadLengths);
			Row2("Required on contact (missing = FAIL)", _reqContact, "Required on contactless (missing = FAIL)", _reqContactless);
			Row2("Recommended on contact (missing = observation)", _recContact, "Recommended on contactless (missing = observation)", _recContactless);
			Row("GET DATA objects (read by Read Card)", _getData);
			Row("Proprietary tag names", _tags, 130);
			Row("Notes", _note);

			_new = UiKit.GhostButton("New scheme", 120); _save = UiKit.PrimaryButton("Save", 110); _delete = UiKit.GhostButton("Delete", 100, UiKit.Danger);
			Buttons.Controls.AddRange(new Control[] { _save, _new, _delete });
			_new.Click += (s, e) => Edit(null);
			_save.Click += (s, e) => Save();
			_delete.Click += (s, e) => Delete();
			List.SelectedIndexChanged += (s, e) => { if (List.SelectedItem is SchemeItem it) Edit(it.Scheme); };
			Fill();
		}

		private sealed class SchemeItem
		{
			public SchemeCatalog Scheme = null!;
			public override string ToString() => $"{Scheme.Name}{(Scheme.IsUser ? "   (yours)" : "")}";
		}

		public IReadOnlyList<string> SchemeNames => List.Items.Cast<SchemeItem>().Select(i => i.Scheme.Name).ToList();

		private void Fill(string? select = null)
		{
			List.Items.Clear();
			foreach (var s in TagCatalog.Current.Schemes) List.Items.Add(new SchemeItem { Scheme = s });
			int at = select == null ? 0 : List.Items.Cast<SchemeItem>().ToList().FindIndex(i => i.Scheme.Name.Equals(select, StringComparison.OrdinalIgnoreCase));
			if (List.Items.Count > 0) List.SelectedIndex = Math.Max(0, at);
		}

		public void Edit(SchemeCatalog? s)
		{
			_current = s;
			_name.Text = s?.Name ?? ""; _rid.Text = s?.Rid ?? "";
			_aids.Text = string.Join(Environment.NewLine, s?.Aids ?? Array.Empty<string>());
			_iadPrefixes.Text = string.Join(", ", s?.IadPrefixes ?? Array.Empty<string>());
			_iadLengths.Text = string.Join(", ", s?.IadLengths ?? Array.Empty<int>());
			_reqContact.Text = string.Join(" ", s?.RequiredContact ?? Array.Empty<string>());
			_reqContactless.Text = string.Join(" ", s?.RequiredContactless ?? Array.Empty<string>());
			_recContact.Text = string.Join(" ", s?.RecommendedContact ?? Array.Empty<string>());
			_recContactless.Text = string.Join(" ", s?.RecommendedContactless ?? Array.Empty<string>());
			_getData.Text = string.Join(" ", s?.GetData ?? Array.Empty<string>());
			_tags.Text = string.Join(Environment.NewLine, (s?.Tags.Values ?? Enumerable.Empty<TagEntry>()).Select(t => $"{t.Tag} = {t.Name}{(t.Kind != TagKind.Binary ? $" [{t.Kind.ToString().ToLowerInvariant()}]" : "")}"));
			_note.Text = s?.Note ?? "";
			_delete.Enabled = s?.IsUser == true;
			_delete.Text = s?.IsUser == true && TagCatalog.Load(TagCatalog.DefaultDirectory).Schemes.Any(x => !x.IsUser && x.Name == s.Name) ? "Restore shipped" : "Delete";
			Say(s == null ? "New scheme: fill in the name and its AIDs or RID, then Save." : s.IsUser ? $"Your definition ({s.FilePath})." : "Shipped definition. Saving it keeps your copy in your profile and leaves the shipped file as it is.", false);
			Status.ForeColor = UiKit.TextSecondary;
		}

		// Validates the editor and writes the scheme to the user folder.
		public bool Save()
		{
			string name = _name.Text.Trim();
			string rid = _rid.Text.Trim().ToUpperInvariant();
			var aids = Items(_aids.Text);
			string? problem = name.Length == 0 ? "Give the scheme a name."
				: rid.Length > 0 && (rid.Length != 10 || !HexUtil.IsHex(rid)) ? "The RID is 5 bytes: 10 hex characters."
				: rid.Length == 0 && aids.Count == 0 ? "Give the scheme a RID or at least one AID, so cards can be matched to it."
				: aids.FirstOrDefault(a => !HexUtil.IsHex(a) || a.Length % 2 != 0 || a.Length is < 10 or > 32) is { } bad ? $"AID {bad} is not 5 to 16 bytes of hex."
				: null;
			var lengths = new List<int>();
			foreach (var l in Items(_iadLengths.Text)) { if (int.TryParse(l, out int n) && n > 0 && n <= 32) lengths.Add(n); else problem ??= $"IAD length {l} is not a number of bytes (1-32)."; }
			var tagLists = new[] { _reqContact, _reqContactless, _recContact, _recContactless, _getData, _iadPrefixes }.SelectMany(t => Items(t.Text));
			if (tagLists.FirstOrDefault(t => !HexUtil.IsHex(t) || t.Length % 2 != 0) is { } badTag) problem ??= $"{badTag} is not a hex tag.";
			var tags = new List<object>();
			foreach (var raw in (_tags.Text ?? "").Split('\n'))
			{
				string line = raw.Trim();
				if (line.Length == 0) continue;
				var m = Regex.Match(line, @"^([0-9A-Fa-f]{2,6})\s*[=:]\s*(.+?)\s*(?:\[(\w+)\])?$");
				if (!m.Success) { problem ??= $"Tag line \"{line}\" is not TAG = Name."; continue; }
				var entry = new Dictionary<string, string> { ["tag"] = m.Groups[1].Value.ToUpperInvariant(), ["name"] = m.Groups[2].Value };
				if (m.Groups[3].Success) entry["kind"] = m.Groups[3].Value.ToLowerInvariant();
				tags.Add(entry);
			}
			if (problem != null) { Say(problem, error: true); return false; }

			var doc = new Dictionary<string, object>
			{
				["name"] = name, ["rid"] = rid, ["_note"] = _note.Text.Trim(), ["aids"] = aids,
				["iad"] = new Dictionary<string, object> { ["prefixes"] = Items(_iadPrefixes.Text), ["lengths"] = lengths },
				["required"] = new Dictionary<string, object> { ["contact"] = Items(_reqContact.Text), ["contactless"] = Items(_reqContactless.Text) },
				["recommended"] = new Dictionary<string, object> { ["contact"] = Items(_recContact.Text), ["contactless"] = Items(_recContactless.Text) },
				["getData"] = Items(_getData.Text), ["tags"] = tags
			};
			Directory.CreateDirectory(TagCatalog.UserDirectory);
			string file = Path.Combine(TagCatalog.UserDirectory, Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9]+", "_").Trim('_') + ".json");
			if (_current is { IsUser: true } && !_current.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && File.Exists(_current.FilePath)) File.Delete(_current.FilePath);   // renamed
			File.WriteAllText(file, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
			TagCatalog.Reload();
			Fill(name);
			Say($"Saved {name}. The reader, the checks and the parser use it from now on.");
			return true;
		}

		private void Delete()
		{
			if (_current is not { IsUser: true } s) return;
			if (Msg.Show($"Remove your definition of {s.Name}?", "Schemes", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
			try { File.Delete(s.FilePath); } catch (Exception ex) { Say("Could not delete: " + ex.Message, true); return; }
			TagCatalog.Reload();
			Fill(s.Name);
			Say($"Removed your definition of {s.Name}.");
		}

		// Tests: fill the editor without the UI.
		public void SetFields(string name, string rid, string aids, string required = "", string tags = "")
		{
			Edit(null);
			_name.Text = name; _rid.Text = rid; _aids.Text = aids; _reqContactless.Text = required; _tags.Text = tags;
		}
		public string StatusText => Status.Text;
	}

	// ── Issuer keys ──────────────────────────────────────────────────────
	public sealed class IssuerKeysScreen : ListEditorScreen
	{
		private readonly TextBox _name, _bins, _imkAc, _imkSmi, _imkSmc, _kmc, _cvk, _cvcOffset, _pvk, _notes;
		private readonly ComboBox _scheme;
		private readonly Label _kcv;
		private readonly Button _new, _save, _delete;
		private readonly KeyProfileStore _store;
		private KeyProfile? _current;

		public IssuerKeysScreen(KeyProfileStore? store = null) : base("KEY PROFILES", "ISSUER KEYS (TEST KEYS ONLY)")
		{
			_store = store ?? KeyProfileStore.Current;
			_name = Field("Profile name, for example Visa test BIN 476134");
			_scheme = UiKit.Dropdown();
			_bins = Field("BINs this profile applies to, for example 476134 541333");
			_imkAc = Field("32 or 48 hex characters", 48); _imkSmi = Field("32 or 48 hex characters (empty = IMK-AC)", 48); _imkSmc = Field("32 or 48 hex characters (empty = IMK-AC)", 48);
			_kmc = Field("Card manufacturer key (KMC), 32 or 48 hex characters", 48); _cvk = Field("CVK, 32 hex characters", 48);
			_cvcOffset = Field("position of the CVC in the track 2 discretionary data, 0 = first digit", 2);
			_pvk = Field("PVK (PIN verification key), 32 hex characters", 48);
			_notes = Field("Notes");
			Row("Profile name", _name);
			UiKit.AddRow(Stack, UiKit.TwoColumns(UiKit.FieldBlock(UiKit.FieldLabel("Scheme"), UiKit.ComboShell(_scheme), ""), UiKit.FieldBlock(UiKit.FieldLabel("BINs (the Card Reader picks the profile by the card's PAN)"), UiKit.InputShell(_bins), "")));
			Row("IMK-AC (application cryptograms)", _imkAc);
			Row2("IMK-SMI (script MAC)", _imkSmi, "IMK-SMC (script encryption)", _imkSmc);
			Row2("KMC (personalisation secure channel)", _kmc, "CVK (CVV / iCVV)", _cvk);
			Row2("PVK (PVV)", _pvk, "CVC offset", _cvcOffset);
			Row("Notes", _notes);
			_kcv = new Label { AutoSize = true, ForeColor = UiKit.TextSecondary, Font = UiFonts.Mono, Margin = new Padding(0, 0, 0, Theme.S.Sm) };
			UiKit.AddRow(Stack, _kcv);
			foreach (var t in new[] { _imkAc, _imkSmi, _imkSmc, _kmc, _cvk, _pvk }) t.TextChanged += (s, e) => ShowKcv();
			KeyFieldCheck.Attach(_imkAc); KeyFieldCheck.Attach(_imkSmi); KeyFieldCheck.Attach(_imkSmc);

			_new = UiKit.GhostButton("New profile", 120); _save = UiKit.PrimaryButton("Save", 110); _delete = UiKit.GhostButton("Delete", 100, UiKit.Danger);
			Buttons.Controls.AddRange(new Control[] { _save, _new, _delete });
			_new.Click += (s, e) => Edit(null);
			_save.Click += (s, e) => Save();
			_delete.Click += (s, e) => Delete();
			List.SelectedIndexChanged += (s, e) => { if (List.SelectedItem is KeyProfile p) Edit(p); };
			TagCatalogChanged();
			Fill();
		}

		public void TagCatalogChanged()
		{
			string keep = _scheme.SelectedItem as string ?? "";
			_scheme.Items.Clear();
			_scheme.Items.Add("(any)");
			foreach (var s in TagCatalog.Current.Schemes) _scheme.Items.Add(s.Name);
			_scheme.SelectedItem = _scheme.Items.Contains(keep) ? keep : "(any)";
		}

		private void Fill(string? select = null)
		{
			List.Items.Clear();
			foreach (var p in _store.Profiles) List.Items.Add(p);
			int at = select == null ? 0 : _store.Profiles.FindIndex(p => p.Name.Equals(select, StringComparison.OrdinalIgnoreCase));
			if (List.Items.Count > 0) List.SelectedIndex = Math.Max(0, at); else Edit(null);
		}

		public void Edit(KeyProfile? p)
		{
			_current = p;
			_name.Text = p?.Name ?? ""; _bins.Text = string.Join(" ", p?.Bins ?? new List<string>());
			_scheme.SelectedItem = p != null && _scheme.Items.Contains(p.Scheme) ? p.Scheme : "(any)";
			_imkAc.Text = p?.ImkAc ?? ""; _imkSmi.Text = p?.ImkSmi ?? ""; _imkSmc.Text = p?.ImkSmc ?? ""; _kmc.Text = p?.Kmc ?? ""; _cvk.Text = p?.Cvk ?? ""; _pvk.Text = p?.Pvk ?? "";
			_cvcOffset.Text = p?.CvcOffset?.ToString() ?? ""; _notes.Text = p?.Notes ?? "";
			_delete.Enabled = p != null;
			Status.Text = p == null ? "New profile: test keys only, never production keys." : "Stored encrypted for your Windows account.";
			Status.ForeColor = UiKit.TextSecondary;
			ShowKcv();
		}

		private void ShowKcv()
		{
			string K(string label, TextBox t) { string v = Hex(t.Text); string kcv = KeyProfileStore.Kcv(v); return kcv.Length > 0 ? $"{label} KCV {kcv}" : ""; }
			_kcv.Text = string.Join("    ", new[] { K("IMK-AC", _imkAc), K("IMK-SMI", _imkSmi), K("IMK-SMC", _imkSmc), K("KMC", _kmc), K("CVK", _cvk), K("PVK", _pvk) }.Where(x => x.Length > 0));
		}

		private static string Hex(string s) => new string((s ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();

		public bool Save()
		{
			var p = new KeyProfile
			{
				Name = _name.Text.Trim(), Scheme = _scheme.SelectedItem as string is { } sc && sc != "(any)" ? sc : "",
				Bins = Items(_bins.Text), ImkAc = Hex(_imkAc.Text), ImkSmi = Hex(_imkSmi.Text), ImkSmc = Hex(_imkSmc.Text), Kmc = Hex(_kmc.Text), Cvk = Hex(_cvk.Text), Pvk = Hex(_pvk.Text),
				CvcOffset = int.TryParse(_cvcOffset.Text.Trim(), out int off) && off >= 0 ? off : null, Notes = _notes.Text.Trim()
			};
			string? problem = p.Name.Length == 0 ? "Give the profile a name."
				: p.ImkAc.Length == 0 && p.Kmc.Length == 0 && p.Cvk.Length == 0 && p.Pvk.Length == 0 ? "Enter at least one key."
				: p.Bins.FirstOrDefault(b => !b.All(char.IsDigit) || b.Length is < 4 or > 11) is { } bad ? $"BIN {bad} is not 4 to 11 digits."
				: KeyProfileStore.KeyProblem("IMK-AC", p.ImkAc) ?? KeyProfileStore.KeyProblem("IMK-SMI", p.ImkSmi) ?? KeyProfileStore.KeyProblem("IMK-SMC", p.ImkSmc) ?? KeyProfileStore.KeyProblem("KMC", p.Kmc) ?? KeyProfileStore.KeyProblem("CVK", p.Cvk) ?? KeyProfileStore.KeyProblem("PVK", p.Pvk)
				?? (_cvcOffset.Text.Trim().Length > 0 && p.CvcOffset == null ? "The CVC offset is 0 or more (0 = first digit of the discretionary data)." : null);
			if (problem != null) { Say(problem, error: true); return false; }
			if (_current != null && !_current.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) _store.Remove(_current.Name);
			_store.Upsert(p);
			try { _store.Save(); } catch (Exception ex) { Say("Could not save: " + ex.Message, true); return false; }
			Fill(p.Name);
			Say($"Saved {p.Name}.");
			return true;
		}

		private void Delete()
		{
			if (_current == null) return;
			if (Msg.Show($"Delete the key profile {_current.Name}?", "Issuer keys", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
			_store.Remove(_current.Name);
			_store.Save();
			Fill();
			Say("Profile deleted.");
		}

		// Tests: fill the editor without the UI.
		public void SetFields(string name, string bins, string imkAc, string kmc = "")
		{
			Edit(null);
			_name.Text = name; _bins.Text = bins; _imkAc.Text = imkAc; _kmc.Text = kmc;
		}
		public string StatusText => Status.Text;
		public string KcvText => _kcv.Text;
	}

	// ── CA keys ──────────────────────────────────────────────────────────
	// The CA dictionary manager as a screen (the same editor the Certification
	// screen opens as a dialog), rebuilt when the schemes change.
	public sealed class CaKeysScreen : UserControl
	{
		private CaKeyManagerForm? _manager;
		public CaKeysScreen() { Dock = DockStyle.Fill; BackColor = UiKit.Canvas; Rebuild(); }
		public void Rebuild()
		{
			_manager?.Dispose();
			_manager = new CaKeyManagerForm(CaKeyStore.Current) { TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill, Visible = true };
			Controls.Clear();
			Controls.Add(_manager);
		}
	}

	// ── Glossary ─────────────────────────────────────────────────────────
	public sealed class GlossaryScreen : UserControl
	{
		private readonly TextBox _search;
		private readonly ListView _list;
		public GlossaryScreen()
		{
			Dock = DockStyle.Fill; BackColor = UiKit.Canvas; Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
			var card = UiKit.SectionCard("Glossary", out var body);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);
			_search = UiKit.Field("Search an abbreviation, for example TAC", 60);
			_search.Font = UiFonts.Body;
			var shell = UiKit.InputShell(_search);
			shell.Dock = DockStyle.Top;
			_list = new ListView { Dock = DockStyle.Fill, View = View.Details, HeaderStyle = ColumnHeaderStyle.Nonclickable };
			_list.Columns.Add("Term", 120);
			_list.Columns.Add("Meaning", 1200);
			// No status column: every row is plain reference text.
			UiKit.StyleList(_list, -1, _ => Theme.Status.Idle);
			var gap = new Panel { Dock = DockStyle.Top, Height = Theme.S.Md, BackColor = Color.Transparent };
			body.Controls.Add(UiKit.Sunken(_list, 1));
			body.Controls.Add(gap);
			body.Controls.Add(shell);
			Controls.Add(card);
			_search.TextChanged += (s, e) => Fill();
			Fill();
		}
		public int Count => _list.Items.Count;
		public IReadOnlyList<string> Terms => _list.Items.Cast<ListViewItem>().Select(i => i.Text).ToList();
		public void Search(string text) => _search.Text = text;
		private void Fill()
		{
			string q = _search.Text.Trim();
			_list.BeginUpdate();
			_list.Items.Clear();
			// The search looks at the abbreviation only: an exact match first, then those starting with it, then those containing it.
			var hits = Glossary.Terms
				.Where(t => q.Length == 0 || t.Term.Contains(q, StringComparison.OrdinalIgnoreCase))
				.OrderBy(t => q.Length == 0 ? 0 : t.Term.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0 : t.Term.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1 : 2);
			foreach (var (term, meaning) in hits)
				_list.Items.Add(new ListViewItem(new[] { term, meaning }));
			_list.EndUpdate();
		}
	}

	// ── Status words ─────────────────────────────────────────────────────
	// Type a card response status word (6988, 63C2, 6C10 …) and read what it
	// means, which commands return it, the likely cause and what to do. The
	// full table is listed underneath and filters as you type.
	public sealed class StatusWordsScreen : UserControl
	{
		private readonly TextBox _input;
		private readonly Label _code, _category, _meaning, _commands, _cause, _action, _source;
		private readonly ListView _list;

		public StatusWordsScreen()
		{
			Dock = DockStyle.Fill; BackColor = UiKit.Canvas; Font = UiFonts.Get("Segoe UI", 9.75f);
			var grid = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, BackColor = UiKit.Canvas };
			grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 340));
			grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

			var top = UiKit.SectionCard("Status word (SW1 SW2)", out var topBody);
			top.Margin = new Padding(0, 0, 0, Theme.S.Md);
			topBody.Padding = new Padding(Theme.S.Xl, Theme.S.Md, Theme.S.Xl, Theme.S.Md);
			var lay = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Color.Transparent };
			lay.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
			lay.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			var left = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.Transparent };
			_input = UiKit.Field("6988", 6);
			_input.Font = UiFonts.MonoHuge;
			_input.CharacterCasing = CharacterCasing.Upper;
			var shell = UiKit.InputShell(_input, 60);
			shell.Dock = DockStyle.None; shell.Width = 240;
			left.Controls.Add(shell);
			_code = new Label { AutoSize = true, Font = UiFonts.Subtitle, ForeColor = UiKit.TextSecondary, Margin = new Padding(0, Theme.S.Lg, 0, 0) };
			UiKit.Themed(_code, c => c.ForeColor = Theme.P.InkMuted);
			left.Controls.Add(_code);

			var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Color.Transparent, Padding = new Padding(Theme.S.Md, 0, 0, 0), AutoScroll = true };
			right.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
			right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			Label Value()
			{
				var l = new Label { AutoSize = true, MaximumSize = new Size(1000, 0), Font = UiFonts.Body, ForeColor = UiKit.TextPrimary, Margin = new Padding(0, Theme.S.Xs, 0, Theme.S.Sm) };
				UiKit.Themed(l, c => { if (c.Tag == null) c.ForeColor = Theme.P.Ink; });
				return l;
			}
			void Row(string caption, Label value)
			{
				var cap = new Label { Text = caption, AutoSize = true, Font = UiFonts.BodyStrong, ForeColor = UiKit.LabelCaption, Margin = new Padding(0, 5, 0, Theme.S.Sm) };
				UiKit.Themed(cap, c => c.ForeColor = Theme.P.InkFaint);
				right.Controls.Add(cap);
				right.Controls.Add(value);
			}
			_category = Value(); _meaning = Value(); _commands = Value(); _cause = Value(); _action = Value(); _source = Value();
			_meaning.Font = UiFonts.Subtitle;
			// Meaning and category take the semantic colour, so they opt out of
			// the plain-ink theme refresh.
			_meaning.Tag = _category.Tag = "semantic";
			Row("Meaning", _meaning); Row("Category", _category); Row("Returned by", _commands); Row("Likely cause", _cause); Row("What to do", _action); Row("Reference", _source);
			lay.Controls.Add(left, 0, 0);
			lay.Controls.Add(right, 1, 0);
			topBody.Controls.Add(lay);

			var bottom = UiKit.SectionCard("All status words (filtered by what you type)", out var listBody);
			listBody.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);
			_list = new ListView { Dock = DockStyle.Fill, View = View.Details, HeaderStyle = ColumnHeaderStyle.Nonclickable, MultiSelect = false };
			_list.Columns.Add("SW", 80); _list.Columns.Add("Category", 230); _list.Columns.Add("Meaning", 1100);
			UiKit.StyleList(_list, 1, item => item.Tag is StatusWord sw
				? sw.Category == StatusWords.Success ? Theme.Status.Pass
					: sw.Category == StatusWords.Warning ? Theme.Status.Warn
					: sw.Category == "Unknown" ? Theme.Status.Idle : Theme.Status.Fail
				: Theme.Status.Idle);
			_list.SelectedIndexChanged += (s, e) => { if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is StatusWord w) Show(w, w.Code); };
			listBody.Controls.Add(UiKit.Sunken(_list, 1));

			grid.Controls.Add(top, 0, 0);
			grid.Controls.Add(bottom, 0, 1);
			Controls.Add(grid);
			_input.TextChanged += (s, e) => Lookup(_input.Text);
			Lookup("");
		}

		public string MeaningText => _meaning.Text;
		public string CauseText => _cause.Text;
		public string ActionText => _action.Text;
		public int ListedCount => _list.Items.Count;
		public void Type(string sw) => _input.Text = sw;

		private void Lookup(string text)
		{
			string sw = new string((text ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
			if (sw.Length > 4) sw = sw.Substring(0, 4);
			Fill(sw);
			if (sw.Length < 4)
			{
				Clear(sw.Length == 0 ? "Type the four hex digits of a status word, for example 6988." : "Keep typing: a status word is four hex digits.");
				return;
			}
			var w = StatusWords.Find(sw);
			if (w == null) { Clear("Not a status word."); return; }
			Show(w, sw);
		}

		private void Show(StatusWord w, string sw)
		{
			bool pattern = w.IsPattern && !sw.Contains('X');
			_code.Text = pattern ? $"SW {sw}  (entry {w.Code})" : $"SW {sw}";
			_meaning.Text = pattern ? StatusWords.Explain(w, sw) : w.Meaning;
			_category.Text = w.Category;
			_commands.Text = w.Commands; _cause.Text = w.Cause; _action.Text = w.Action; _source.Text = w.Source;
			Color c = Theme.Bar(
				w.Category == StatusWords.Success ? Theme.Status.Pass :
				w.Category == StatusWords.Warning ? Theme.Status.Warn :
				w.Category == "Unknown" ? Theme.Status.Idle : Theme.Status.Fail);
			_category.ForeColor = c; _meaning.ForeColor = c;
		}

		private void Clear(string hint)
		{
			_code.Text = ""; _meaning.Text = hint; _meaning.ForeColor = UiKit.TextSecondary;
			_category.Text = _commands.Text = _cause.Text = _action.Text = _source.Text = "";
		}

		// The table, narrowed to the codes that match what was typed so far.
		private void Fill(string prefix)
		{
			_list.BeginUpdate();
			_list.Items.Clear();
			foreach (var w in StatusWords.All)
			{
				bool match = prefix.Length == 0 || Enumerable.Range(0, prefix.Length).All(i => w.Code[i] == 'X' || w.Code[i] == prefix[i]);
				if (match) _list.Items.Add(new ListViewItem(new[] { w.Code, w.Category, w.Meaning }) { Tag = w });
			}
			_list.EndUpdate();
		}
	}

}
