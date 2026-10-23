using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TLV_Parser
{
	// Ctrl+K: type to jump to a screen or run an action. Matching is a simple
	// subsequence test so "crd rd" finds "Card Reader".
	public sealed class CommandPalette : Form
	{
		public sealed record Command(string Group, string Title, string Hint, Action Run);

		private readonly List<Command> _all;
		private List<Command> _shown;
		private readonly TextBox _query;
		private readonly PaintedPanel _list;
		private int _selected;

		private const int RowH = 42, MaxRows = 9;

		public CommandPalette(IEnumerable<Command> commands)
		{
			_all = commands.ToList();
			_shown = _all;

			FormBorderStyle = FormBorderStyle.None;
			StartPosition = FormStartPosition.Manual;
			ShowInTaskbar = false;
			MinimizeBox = MaximizeBox = false;
			BackColor = Theme.P.Surface;
			Width = 620;
			KeyPreview = true;

			var head = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Theme.P.Surface, Padding = new Padding(Theme.S.Lg, Theme.S.Md, Theme.S.Lg, 0) };
			_query = new TextBox
			{
				Dock = DockStyle.Fill,
				BorderStyle = BorderStyle.None,
				Font = UiFonts.Get("Segoe UI", 13f),
				BackColor = Theme.P.Surface,
				ForeColor = Theme.P.Ink,
				PlaceholderText = "Go to a screen or run a command…"
			};
			_query.TextChanged += (s, e) => { Filter(); };
			head.Controls.Add(_query);
			head.Paint += (s, e) =>
			{
				using var pen = new Pen(Theme.P.Line, 1);
				e.Graphics.DrawLine(pen, Theme.S.Lg, head.Height - 1, head.Width - Theme.S.Lg, head.Height - 1);
			};

			_list = new PaintedPanel { Dock = DockStyle.Fill, BackColor = Theme.P.Surface };
			_list.Paint += PaintList;
			_list.MouseMove += (s, e) =>
			{
				int i = e.Y / RowH;
				if (i >= 0 && i < _shown.Count && i != _selected) { _selected = i; _list.Invalidate(); }
			};
			_list.MouseClick += (s, e) => Accept();
			_list.Cursor = Cursors.Hand;

			Controls.Add(_list);
			Controls.Add(head);

			KeyDown += (s, e) =>
			{
				switch (e.KeyCode)
				{
					case Keys.Escape: Close(); e.Handled = true; break;
					case Keys.Down: Step(1); e.Handled = true; break;
					case Keys.Up: Step(-1); e.Handled = true; break;
					case Keys.Enter: Accept(); e.Handled = true; break;
				}
			};
			Deactivate += (s, e) => Close();
			Filter();
		}

		private void Step(int delta)
		{
			if (_shown.Count == 0) return;
			_selected = (_selected + delta + _shown.Count) % _shown.Count;
			_list.Invalidate();
		}

		private void Accept()
		{
			if (_selected < 0 || _selected >= _shown.Count) return;
			var cmd = _shown[_selected];
			Close();
			cmd.Run();
		}

		private void Filter()
		{
			string q = _query.Text.Trim();
			_shown = string.IsNullOrEmpty(q)
				? _all
				: _all.Where(c => Matches(c.Title, q) || Matches(c.Group, q))
					  .OrderByDescending(c => c.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase))
					  .ToList();
			_selected = 0;
			Height = 52 + Math.Max(RowH, Math.Min(MaxRows, Math.Max(_shown.Count, 1)) * RowH) + Theme.S.Sm;
			_list.Invalidate();
		}

		// Subsequence match, ignoring case and spaces, so short abbreviations work.
		private static bool Matches(string text, string query)
		{
			int i = 0;
			foreach (char q in query)
			{
				if (q == ' ') continue;
				int found = text.IndexOf(q.ToString(), i, StringComparison.OrdinalIgnoreCase);
				if (found < 0) return false;
				i = found + 1;
			}
			return true;
		}

		private void PaintList(object? sender, PaintEventArgs e)
		{
			var g = e.Graphics;
			g.Clear(Theme.P.Surface);
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

			if (_shown.Count == 0)
			{
				TextRenderer.DrawText(g, "No matches", UiFonts.Body, new Rectangle(0, 0, _list.Width, RowH),
					Theme.P.InkFaint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
				return;
			}

			for (int i = 0; i < Math.Min(_shown.Count, MaxRows); i++)
			{
				var c = _shown[i];
				var rect = new Rectangle(Theme.S.Sm, i * RowH, _list.Width - Theme.S.Md, RowH - 2);
				if (i == _selected)
				{
					using var path = UiKit.Rounded(rect, Theme.R.Button);
					using var b = new SolidBrush(Theme.P.AccentSubtle);
					g.FillPath(b, path);
					using var bar = new SolidBrush(Theme.P.Accent);
					g.FillRectangle(bar, rect.X, rect.Y + 7, 3, rect.Height - 14);
				}
				int x = rect.X + Theme.S.Md;
				TextRenderer.DrawText(g, c.Title, UiFonts.BodyStrong, new Rectangle(x, rect.Y + 5, rect.Width - Theme.S.Xxl, 18),
					i == _selected ? Theme.P.Accent : Theme.P.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
				TextRenderer.DrawText(g, string.IsNullOrEmpty(c.Hint) ? c.Group : c.Hint, UiFonts.Micro,
					new Rectangle(x, rect.Y + 22, rect.Width - Theme.S.Xxl, 16),
					Theme.P.InkFaint, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			}
		}

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			_query.Focus();
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			using var pen = new Pen(Theme.P.LineStrong, 1);
			e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
		}

		// Centred near the top of the owner, the way editors place it.
		public static void Show(IWin32Window owner, Rectangle ownerBounds, IEnumerable<Command> commands)
		{
			var palette = new CommandPalette(commands);
			palette.Location = new Point(
				ownerBounds.X + (ownerBounds.Width - palette.Width) / 2,
				ownerBounds.Y + Math.Max(40, ownerBounds.Height / 6));
			palette.Show(owner);
		}
	}
}
