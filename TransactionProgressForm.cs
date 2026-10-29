using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// A small window that shows the run as a tree while it happens: one branch
	// per pass over the card (contact, contactless), the steps of the pass
	// beneath it, the current step with an hourglass, finished ones ticked,
	// the verdict at the end. The wait for the card on the other interface
	// shows a moving picture.
	public sealed class TransactionProgressForm : Form
	{
		private readonly TreeView _tree;
		private readonly CardPromptPanel _prompt;
		private readonly UiKit.Banner _footer;
		private readonly Button _close;
		private TreeNode? _pass, _current;
		private readonly Dictionary<TreeNode, List<(string Section, TreeNode Node)>> _steps = new();
		private int _count;
		private bool _promptOn, _passMarked, _detached;

		public bool Detached => _detached || IsDisposed;

		public TransactionProgressForm(string title)
		{
			Text = title;
			FormBorderStyle = FormBorderStyle.Sizable;
			MinimumSize = new Size(640, 520);
			MaximizeBox = MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(820, 720);
			BackColor = UiKit.Canvas;
			Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);

			_tree = new TreeView
			{
				Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.P.SurfaceSunken, ForeColor = Theme.P.Ink,
				Font = UiFonts.Body, ShowLines = true, ShowPlusMinus = true, ShowRootLines = true, HideSelection = true,
				ItemHeight = 26, Indent = 22, FullRowSelect = true, DrawMode = TreeViewDrawMode.OwnerDrawText
			};
			UiKit.Themed(_tree, c => { c.BackColor = Theme.P.SurfaceSunken; c.ForeColor = Theme.P.Ink; });
			// Node text drawn here with shared fonts: a node with its own NodeFont makes
			// the tree view create a GDI font handle on every repaint, which it never
			// frees; a long run then exhausts the process's handles. Style is in Name.
			_tree.DrawNode += (s, e) =>
			{
				if (e.Node == null) return;
				var font = e.Node.Name switch
				{
					"bold" => UiFonts.BodyStrong,
					"small-italic" => UiFonts.Get("Segoe UI", 8.5f, FontStyle.Italic),
					"small" => UiFonts.Micro,
					_ => UiFonts.Body
				};
				bool selected = (e.State & TreeNodeStates.Selected) != 0 && _tree.Focused;
				var bounds = new Rectangle(e.Bounds.X, e.Bounds.Y, Math.Max(e.Bounds.Width, _tree.ClientSize.Width - e.Bounds.X), e.Bounds.Height);
				using (var b = new SolidBrush(selected ? Theme.P.AccentSubtle : _tree.BackColor)) e.Graphics.FillRectangle(b, bounds);
				if (selected)
					using (var bar = new SolidBrush(Theme.P.Accent)) e.Graphics.FillRectangle(bar, bounds.X, bounds.Y + 4, 3, bounds.Height - 8);
				TextRenderer.DrawText(e.Graphics, e.Node.Text, font, bounds, e.Node.ForeColor.IsEmpty ? _tree.ForeColor : e.Node.ForeColor,
					TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
			};
			_prompt = new CardPromptPanel { Dock = DockStyle.Top, Visible = false, Margin = new Padding(0) };

			var card = UiKit.SectionCard(title, out var body);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);
			// Which reader the card is expected in, or being read in.
			_reader = new Label { Dock = DockStyle.Top, Height = 28, Font = UiFonts.BodyStrong, ForeColor = Theme.P.Accent, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Text = "" };
			UiKit.Themed(_reader, c => c.ForeColor = Theme.P.Accent);

			_footer = new UiKit.Banner { Dock = DockStyle.Bottom, Margin = new Padding(0, Theme.S.Md, 0, 0) };
			_footer.Set(Theme.Status.Info, "Working…");
			_close = UiKit.GhostButton("Close", 108, Glyph.Close, "Close the progress window; the card operation continues");
			_close.Click += (s, e) => { _detached = true; Close(); };
			var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, BackColor = Color.Transparent, Padding = new Padding(0, Theme.S.Md, 0, 0) };
			buttons.Controls.Add(_close);

			body.Controls.Add(UiKit.Sunken(_tree, Theme.S.Sm));
			body.Controls.Add(_prompt);
			body.Controls.Add(_reader);
			body.Controls.Add(_footer);
			body.Controls.Add(buttons);

			var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S.Md), BackColor = UiKit.Canvas };
			UiKit.Themed(outer, c => c.BackColor = Theme.P.Canvas);
			outer.Controls.Add(card);
			Controls.Add(outer);
			Theme.ApplyChrome(this);
			FormClosing += (s, e) =>
			{
				_detached = true;
				_prompt.Stop();
			};
		}

		// Verdict colours for tree nodes, from the shared semantic palette.
		private static Color Pass => Theme.Fg(Theme.Status.Pass);
		private static Color Fail => Theme.Fg(Theme.Status.Fail);
		private static Color Warn => Theme.Fg(Theme.Status.Warn);

		public const int MaxLinesPerStep = 120;
		public bool PromptShowing => _promptOn;
		public void ExpandSteps() => _tree.ExpandAll();
		public int LineCount => _tree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Sum(n => n.Nodes.Count);

		// A trace line of the running step: shown as a child of that step. Section
		// headers and blank lines are skipped; commands and responses are worded.
		public void Line(string line)
		{
			if (_current == null) return;
			string t = line.Trim();
			if (t.Length == 0 || t.StartsWith("────")) return;
			string text = t.StartsWith("> ") ? "Sent: " + t.Substring(2) : t.StartsWith("< ") ? "Received: " + t.Substring(2) : t;
			Color color = t.StartsWith("> ") ? Theme.P.Accent
				: t.StartsWith("< ") ? Pass
				: t.StartsWith("!") || t.Contains("FAILED", StringComparison.OrdinalIgnoreCase) || t.Contains("MISMATCH", StringComparison.OrdinalIgnoreCase) ? Fail
				: UiKit.TextSecondary;
			if (text.Length > 160) text = text.Substring(0, 157) + "…";
			// The APDU trace pane has every line; the tree keeps the first ones of each step.
			if (_current.Nodes.Count >= MaxLinesPerStep)
			{
				if (_current.Nodes.Count == MaxLinesPerStep) _current.Nodes.Add(new TreeNode("… more lines in the APDU trace") { ForeColor = UiKit.TextSecondary, Name = "small-italic" });
				return;
			}
			_current.Nodes.Add(new TreeNode(text) { ForeColor = color, Name = "small" });
		}
		public int PassCount => _tree.Nodes.Count;
		public IEnumerable<string> StepTexts => _tree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Select(n => n.Text);

		// Called on the UI thread for every section the run enters. A title of
		// the form "PASS …" opens a new branch for the next pass over the card.
		private readonly Label _reader;
		private string _waitFor = "";
		public string ReaderText => _reader.Text;

		// "Waiting for the card on: …" while the card is expected, "Reader: …" once it answers.
		public void SetReader(string reader, bool waiting)
		{
			if (waiting) _waitFor = reader;
			_reader.Text = reader.Length == 0 ? "" : waiting ? $"Waiting for the card on: {reader}" : $"Reader: {reader}";
		}

		private string OnReader() => _waitFor.Length > 0 ? $" ({_waitFor})" : "";

		public void Step(string title)
		{
			// Reader announcements from the run, not steps of their own.
			if (title.StartsWith("READER WAIT ", StringComparison.OrdinalIgnoreCase)) { SetReader(title.Substring(12), waiting: true); return; }
			if (title.StartsWith("READER ", StringComparison.OrdinalIgnoreCase)) { SetReader(title.Substring(7), waiting: false); return; }
			if (title.StartsWith("PASS RETRY", StringComparison.OrdinalIgnoreCase))
			{
				// The card left the field: the step is marked, the branch stays open for the retry.
				Finish(_current, "✖", Fail);
				if (_current != null) { _current.Text += "  — card left the field"; _current.ForeColor = Fail; }
				_current = null;
				if (_pass != null) { _pass.Text = "↻  " + _pass.Tag + "  — trying again"; _pass.ForeColor = Warn; }
				_passMarked = false;
				return;
			}
			if (title.StartsWith("PASS RESULT ", StringComparison.OrdinalIgnoreCase))
			{
				// The branch's own verdict, sent when its pass over the card is complete.
				Finish(_current, "✔", Pass); _current = null;
				MarkPass(title.Substring(12).Trim().ToUpperInvariant());
				return;
			}
			if (title.StartsWith("PASS ", StringComparison.OrdinalIgnoreCase))
			{
				Finish(_current, "✔", Pass); _current = null;
				if (_pass != null && !_passMarked) MarkPass("PASS");
				string branchName = title.StartsWith("PASS TEST ", StringComparison.OrdinalIgnoreCase) ? "Test " + title.Substring(10) : Pretty(title.Substring(5)) + " interface";
				_pass = new TreeNode("⏳  " + branchName) { Tag = branchName, Name = "bold", ForeColor = UiKit.Primary };
				_passMarked = false;
				_tree.Nodes.Add(_pass);
				_pass.Expand();
				return;
			}
			// The wait for the card on the other interface gets a moving picture, not just a line.
			if (title.StartsWith("TAP THE CARD", StringComparison.OrdinalIgnoreCase)) { _prompt.Show(CardPromptPanel.PromptMode.Tap, (title.Contains("AGAIN") ? "Tap again and hold the card still until the steps finish" : "Tap the card on the contactless reader and hold it there") + OnReader()); _promptOn = true; }
			else if (title.StartsWith("INSERT THE CARD", StringComparison.OrdinalIgnoreCase)) { _prompt.Show(CardPromptPanel.PromptMode.Insert, (title.Contains("AGAIN") ? "Insert the card again and leave it until the steps finish" : "Insert the card, chip first, and leave it in the reader") + OnReader()); _promptOn = true; }
			else if (_promptOn) { _prompt.Stop(); _promptOn = false; }

			Finish(_current, "✔", Pass);
			if (_pass == null)
			{
				_pass = new TreeNode("⏳  Card presentation") { Tag = "Card presentation", Name = "bold", ForeColor = UiKit.Primary };
				_tree.Nodes.Add(_pass);
				_pass.Expand();
			}
			_count++;
			_current = new TreeNode($"⏳  {_count}. {Pretty(title)}") { Tag = $"{_count}. {Pretty(title)}", ForeColor = UiKit.Primary, Name = "bold" };
			_pass.Nodes.Add(_current);
			if (!_steps.TryGetValue(_pass, out var list)) _steps[_pass] = list = new();
			list.Add((title.ToUpperInvariant(), _current));
			_current.EnsureVisible();
		}

		public void Done(string verdict, StageStatus status)
		{
			_prompt.Stop(); _promptOn = false;
			Finish(_current, status == StageStatus.Fail ? "✖" : "✔", status == StageStatus.Fail ? Fail : Pass);
			_current = null;
			if (_pass != null && !_passMarked) MarkPass(status == StageStatus.Fail ? "FAIL" : status == StageStatus.Warn ? "WARN" : "PASS");
			_footer.Set(CardReaderForm.Semantic(status), verdict,
				$"{_count} steps, {LineCount} trace lines");
			_close.Focus();
		}

		private void MarkPass(string verdict)
		{
			if (_pass == null) return;
			string glyph = verdict == "FAIL" ? "✖" : verdict == "WARN" ? "▲" : "✔";
			bool presentation = (_pass.Tag as string) == "Card presentation";
			_pass.Text = presentation ? $"✔  {_pass.Tag}" : $"{glyph}  {_pass.Tag}{(verdict == "FAIL" ? "  — failed" : verdict == "WARN" ? "  — passed with warnings" : "  — passed")}";
			_pass.ForeColor = verdict == "FAIL" ? Fail : verdict == "WARN" ? Warn : Pass;
			_passMarked = true;
		}
		public IEnumerable<string> PassTexts => _tree.Nodes.Cast<TreeNode>().Select(n => n.Text);
		public IEnumerable<TreeNode> AllNodes => _tree.Nodes.Cast<TreeNode>().SelectMany(n => new[] { n }.Concat(n.Nodes.Cast<TreeNode>()));

		// After the run: every failed (✖, red) or warning (▲, amber) stage is
		// marked on its step with the reason beneath it, and failed validation
		// checks are listed under their interface. Failed branches open; the
		// first failure is brought into view.
		public void MarkResults(CardReadResult r)
		{
			TreeNode? first = null, firstFail = null;
			TreeNode? Branch(string label)
			{
				var branches = _tree.Nodes.Cast<TreeNode>().Where(n => (n.Tag as string) != "Card presentation").ToList();
				if (label.Length == 0) return branches.LastOrDefault();
				return branches.FirstOrDefault(n => (n.Tag as string ?? "").Equals("Test " + label, StringComparison.OrdinalIgnoreCase))
					?? branches.FirstOrDefault(n => (n.Tag as string ?? "").StartsWith("Test " + label + " ", StringComparison.OrdinalIgnoreCase))
					?? branches.FirstOrDefault(n => (n.Tag as string ?? "").StartsWith(label + " ", StringComparison.OrdinalIgnoreCase)) ?? branches.LastOrDefault();
			}
			// "Contact · SDA · stage" (two passes, a test) → "SDA (contact)"; "SDA · stage" → "SDA";
			// "Contact · stage" → "Contact".
			static (string Label, string Tail) Split(string name)
			{
				var parts = name.Split(" · ");
				if (parts.Length >= 3 && parts[0] is "Contact" or "Contactless") return ($"{parts[1]} ({parts[0].ToLowerInvariant()})", string.Join(" · ", parts.Skip(2)));
				int d = name.IndexOf(" · ", StringComparison.Ordinal);
				return d > 0 ? (name.Substring(0, d), name.Substring(d + 3)) : ("", name);
			}
			void Mark(TreeNode node, bool fail, string reason, string? childText = null)
			{
				Color c = fail ? Fail : Warn;
				string tag = node.Tag as string ?? node.Text;
				node.Text = $"{(fail ? "✖" : "▲")}  {tag}";
				node.ForeColor = c;
				node.Name = "bold";
				node.Nodes.Insert(0, new TreeNode((fail ? "Failed: " : "Warning: ") + Shorten(reason)) { ForeColor = c, Name = "small-italic" });
				node.Expand();
				node.Parent?.Expand();
				first ??= node;
				if (fail) firstFail ??= node;
			}

			foreach (var s in r.Stages.Where(s => s.Status is StageStatus.Fail or StageStatus.Warn))
			{
				var (label, rest) = Split(s.Name);
				var branch = Branch(label);
				if (branch == null) continue;
				_steps.TryGetValue(branch, out var steps);
				string key = rest.Split(" (")[0].Split(" with ")[0].ToUpperInvariant();
				var node = steps?.FirstOrDefault(x => s.Section.Length > 0 && x.Section == s.Section.ToUpperInvariant()).Node
					?? steps?.FirstOrDefault(x => x.Section.StartsWith(key, StringComparison.Ordinal) || key.StartsWith(x.Section, StringComparison.Ordinal)).Node;
				if (node == null)
				{
					node = new TreeNode(rest) { Tag = rest };
					branch.Nodes.Add(node);
				}
				if (node.ForeColor == Fail && s.Status == StageStatus.Warn) continue;   // a failure on the same step wins
				Mark(node, s.Status == StageStatus.Fail, $"{rest}: {s.Summary}");
			}

			foreach (var test in r.OfflineTests.Where(t => t.Status is StageStatus.Fail or StageStatus.Warn))
			{
				var branch = Branch(test.Name + (test.Interface.Length > 0 ? $" ({test.Interface})" : "")) ?? Branch(test.Name);
				if (branch == null) continue;
				bool fail = test.Status == StageStatus.Fail;
				branch.Text = $"{(fail ? "✖" : "▲")}  {branch.Tag} — {Shorten(test.Summary)}";
				branch.ForeColor = fail ? Fail : Warn;
				branch.Name = "bold";
				branch.Expand();
				first ??= branch;
				if (fail) firstFail ??= branch;
			}

			foreach (var group in r.Checks.Where(c => c.Status == PvtStatus.Fail).GroupBy(c => Split(c.Group).Label))
			{
				var branch = Branch(group.Key);
				if (branch == null) continue;
				var node = new TreeNode($"✖  Validation checks: {group.Count()} failed") { ForeColor = Fail, Name = "bold" };
				foreach (var c in group)
					node.Nodes.Add(new TreeNode($"{c.Id}: {Shorten(c.Lines.FirstOrDefault(l => l.StartsWith("✘"))?.Substring(2) ?? c.Description)}") { ForeColor = Fail, Name = "small" });
				branch.Nodes.Add(node);
				node.Expand(); branch.Expand();
				first ??= node; firstFail ??= node;
			}
			(firstFail ?? first)?.EnsureVisible();
			if (first != null) _tree.SelectedNode = null;
		}

		private static string Shorten(string s) { s = s.Replace("\r", " ").Replace("\n", " ").Trim(); return s.Length > 180 ? s.Substring(0, 177) + "…" : s; }

		// Closes the window without a verdict: the run continues elsewhere (the selection box).
		public void Finish() { if (IsDisposed) return; _prompt.Stop(); _promptOn = false; Close(); }

		private static void Finish(TreeNode? n, string glyph, Color glyphColor)
		{
			if (n == null) return;
			n.Text = $"{glyph}  {n.Tag}";
			n.ForeColor = UiKit.TextPrimary;
			n.Name = "";
		}

		// Section titles are shouted in the trace; the popup speaks normally.
		private static string Pretty(string section)
		{
			string s = section.ToLowerInvariant();
			s = char.ToUpperInvariant(s[0]) + s.Substring(1);
			foreach (var word in new[] { "atr", "gpo", "cda", "dda", "oda", "ac", "arpc", "arqc", "tc", "cvm", "pin", "apdu" })
				s = System.Text.RegularExpressions.Regex.Replace(s, $@"\b{word}\b", word.ToUpperInvariant(), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
			return s.Replace("Generate AC", "GENERATE AC").Replace("Get data", "GET DATA");
		}
	}
}
