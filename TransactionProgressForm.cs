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
		private readonly Label _title, _footer;
		private readonly Button _close;
		private TreeNode? _pass, _current;
		private int _count;
		private bool _promptOn, _passMarked;

		public TransactionProgressForm(string title)
		{
			Text = title;
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(560, 520);
			BackColor = UiKit.Canvas;
			Font = new Font("Segoe UI", 9.75f);

			var card = UiKit.Card();
			card.Padding = new Padding(22, 18, 22, 16);
			_title = new Label { Dock = DockStyle.Top, Height = 34, Text = title.ToUpperInvariant(), Font = new Font("Segoe UI", 8.75f, FontStyle.Bold), ForeColor = UiKit.LabelCaption, TextAlign = ContentAlignment.MiddleLeft };
			_tree = new TreeView
			{
				Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = UiKit.TextPrimary,
				Font = new Font("Segoe UI", 9.75f), ShowLines = true, ShowPlusMinus = true, ShowRootLines = true, HideSelection = true,
				ItemHeight = 24, Indent = 22, FullRowSelect = true
			};
			_prompt = new CardPromptPanel { Dock = DockStyle.Top, Visible = false, Margin = new Padding(0) };
			_footer = new Label { Dock = DockStyle.Bottom, Height = 64, Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 10, 0), BackColor = UiKit.DisabledBg, ForeColor = UiKit.TextSecondary, Text = "Working…", AutoEllipsis = true };
			_close = UiKit.GhostButton("Close", 100);
			_close.Enabled = false;
			_close.Click += (s, e) => Close();
			var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, BackColor = Color.Transparent, Padding = new Padding(0, 10, 0, 0) };
			buttons.Controls.Add(_close);
			var treeWrap = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1) };
			treeWrap.Paint += (s, e) => { using var p = new Pen(UiKit.BorderInput, 1); e.Graphics.DrawRectangle(p, 0, 0, treeWrap.Width - 1, treeWrap.Height - 1); };
			treeWrap.Controls.Add(_tree);
			card.Controls.Add(treeWrap);
			card.Controls.Add(_prompt);
			card.Controls.Add(_title);
			card.Controls.Add(_footer);
			card.Controls.Add(buttons);
			treeWrap.BringToFront();
			var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = UiKit.Canvas };
			outer.Controls.Add(card);
			Controls.Add(outer);
			FormClosing += (s, e) => { if (!_close.Enabled) e.Cancel = true; };   // stays until the run is over
		}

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
			Color color = t.StartsWith("> ") ? UiKit.Primary : t.StartsWith("< ") ? Color.FromArgb(20, 110, 50) : t.StartsWith("!") || t.Contains("FAILED") ? Color.FromArgb(160, 30, 30) : UiKit.TextSecondary;
			if (text.Length > 110) text = text.Substring(0, 107) + "…";
			_current.Nodes.Add(new TreeNode(text) { ForeColor = color, NodeFont = new Font("Segoe UI", 9f) });
		}
		public int PassCount => _tree.Nodes.Count;
		public IEnumerable<string> StepTexts => _tree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Select(n => n.Text);

		// Called on the UI thread for every section the run enters. A title of
		// the form "PASS …" opens a new branch for the next pass over the card.
		public void Step(string title)
		{
			if (title.StartsWith("PASS RETRY", StringComparison.OrdinalIgnoreCase))
			{
				// The card left the field: the step is marked, the branch stays open for the retry.
				Finish(_current, "✖", Color.FromArgb(160, 30, 30));
				if (_current != null) { _current.Text += "  — card left the field"; _current.ForeColor = Color.FromArgb(160, 30, 30); }
				_current = null;
				if (_pass != null) { _pass.Text = "↻  " + _pass.Tag + "  — trying again"; _pass.ForeColor = Color.FromArgb(130, 80, 0); }
				_passMarked = false;
				return;
			}
			if (title.StartsWith("PASS RESULT ", StringComparison.OrdinalIgnoreCase))
			{
				// The branch's own verdict, sent when its pass over the card is complete.
				Finish(_current, "✔", Color.FromArgb(20, 110, 50)); _current = null;
				MarkPass(title.Substring(12).Trim().ToUpperInvariant());
				return;
			}
			if (title.StartsWith("PASS ", StringComparison.OrdinalIgnoreCase))
			{
				Finish(_current, "✔", Color.FromArgb(20, 110, 50)); _current = null;
				if (_pass != null && !_passMarked) MarkPass("PASS");
				_pass = new TreeNode("⏳  " + Pretty(title.Substring(5)) + " interface") { Tag = Pretty(title.Substring(5)) + " interface", NodeFont = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold), ForeColor = UiKit.Primary };
				_passMarked = false;
				_tree.Nodes.Add(_pass);
				_pass.Expand();
				return;
			}
			// The wait for the card on the other interface gets a moving picture, not just a line.
			if (title.StartsWith("TAP THE CARD", StringComparison.OrdinalIgnoreCase)) { _prompt.Show(CardPromptPanel.PromptMode.Tap, title.Contains("AGAIN") ? "Tap again and hold the card still until the steps finish" : "Tap the card on the contactless reader and hold it there"); _promptOn = true; }
			else if (title.StartsWith("INSERT THE CARD", StringComparison.OrdinalIgnoreCase)) { _prompt.Show(CardPromptPanel.PromptMode.Insert, title.Contains("AGAIN") ? "Insert the card again and leave it until the steps finish" : "Insert the card, chip first, and leave it in the reader"); _promptOn = true; }
			else if (_promptOn) { _prompt.Stop(); _promptOn = false; }

			Finish(_current, "✔", Color.FromArgb(20, 110, 50));
			if (_pass == null)
			{
				_pass = new TreeNode("⏳  Card") { Tag = "Card", NodeFont = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold), ForeColor = UiKit.Primary };
				_tree.Nodes.Add(_pass);
				_pass.Expand();
			}
			_count++;
			_current = new TreeNode($"⏳  {_count}. {Pretty(title)}") { Tag = $"{_count}. {Pretty(title)}", ForeColor = UiKit.Primary, NodeFont = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold) };
			_pass.Nodes.Add(_current);
			_current.EnsureVisible();
		}

		public void Done(string verdict, StageStatus status)
		{
			_prompt.Stop(); _promptOn = false;
			Finish(_current, status == StageStatus.Fail ? "✖" : "✔", status == StageStatus.Fail ? Color.FromArgb(160, 30, 30) : Color.FromArgb(20, 110, 50));
			_current = null;
			if (_pass != null && !_passMarked) MarkPass(status == StageStatus.Fail ? "FAIL" : status == StageStatus.Warn ? "WARN" : "PASS");
			_footer.Text = verdict;
			_footer.ForeColor = status switch { StageStatus.Pass => Color.FromArgb(20, 110, 50), StageStatus.Fail => Color.FromArgb(160, 30, 30), StageStatus.Warn => Color.FromArgb(130, 80, 0), _ => UiKit.Primary };
			_footer.BackColor = status switch { StageStatus.Pass => Color.FromArgb(209, 242, 220), StageStatus.Fail => Color.FromArgb(252, 215, 215), StageStatus.Warn => Color.FromArgb(255, 243, 205), _ => Color.FromArgb(226, 236, 250) };
			_close.Enabled = true;
			_close.Focus();
		}

		private void MarkPass(string verdict)
		{
			if (_pass == null) return;
			string glyph = verdict == "FAIL" ? "✖" : verdict == "WARN" ? "▲" : "✔";
			_pass.Text = $"{glyph}  {_pass.Tag}{(verdict == "FAIL" ? "  — failed" : verdict == "WARN" ? "  — passed with warnings" : "  — passed")}";
			_pass.ForeColor = verdict == "FAIL" ? Color.FromArgb(160, 30, 30) : verdict == "WARN" ? Color.FromArgb(130, 80, 0) : Color.FromArgb(20, 110, 50);
			_passMarked = true;
		}
		public IEnumerable<string> PassTexts => _tree.Nodes.Cast<TreeNode>().Select(n => n.Text);

		// Closes the window without a verdict: the run continues elsewhere (the selection box).
		public void Finish() { _prompt.Stop(); _promptOn = false; _close.Enabled = true; Close(); }

		private static void Finish(TreeNode? n, string glyph, Color glyphColor)
		{
			if (n == null) return;
			n.Text = $"{glyph}  {n.Tag}";
			n.ForeColor = UiKit.TextPrimary;
			n.NodeFont = new Font("Segoe UI", 9.75f);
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
