using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TLV_Parser
{
	// The screens of the main window, without a tab strip: the pages stay in a
	// TabControl (so each screen keeps its state and its controls) but the
	// header row is removed, and the nav rail chooses the page.
	public sealed class ScreenHost : TabControl
	{
		private const int TCM_ADJUSTRECT = 0x1328;

		public ScreenHost()
		{
			Appearance = TabAppearance.FlatButtons;
			ItemSize = new Size(0, 1);
			SizeMode = TabSizeMode.Fixed;
		}

		// The tab control asks how much room the header needs; answering for it
		// makes the page fill the whole control, with no header and no border.
		protected override void WndProc(ref Message m)
		{
			if (m.Msg == TCM_ADJUSTRECT && !DesignMode) { m.Result = (IntPtr)1; return; }
			base.WndProc(ref m);
		}
	}

	// One screen of the app, as shown in the nav rail and the command palette.
	public sealed class ScreenInfo
	{
		public TabPage Page = null!;
		public string Group = "", Title = "", Description = "";
		public string Glyph = "";
		public Keys Shortcut;
		public ToolStripMenuItem? MenuItem;

		public string ShortcutText => Shortcut == Keys.None ? "" : Format(Shortcut);

		private static string Format(Keys k)
		{
			var mods = "";
			if ((k & Keys.Control) != 0) mods += "Ctrl+";
			if ((k & Keys.Shift) != 0) mods += "Shift+";
			if ((k & Keys.Alt) != 0) mods += "Alt+";
			var key = k & Keys.KeyCode;
			string name = key switch
			{
				>= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
				_ => key.ToString()
			};
			return mods + name;
		}
	}

	// ── NAV RAIL ─────────────────────────────────────────────────────────
	// Grouped list of screens down the left edge: the selected row carries an
	// accent bar and a tinted fill, shortcuts sit right-aligned, and the whole
	// rail collapses to an icon strip. Drawn in one handler so rows, group
	// captions and hover share the same metrics.
	public sealed class NavRail : PaintedPanel
	{
		private const int RowH = 34, GroupH = 30, IconW = 28, GapY = 2;
		public const int Expanded = 232, Collapsed = 52;

		private sealed record Entry(ScreenInfo? Screen, string Group, int Y, int Height);

		private readonly List<Entry> _rows = new();
		private IReadOnlyList<ScreenInfo> _screens = Array.Empty<ScreenInfo>();
		private int _hover = -1;
		private ScreenInfo? _current;
		private readonly ToolTip _tips = new() { InitialDelay = 400, ReshowDelay = 100 };

		public event Action<ScreenInfo>? ScreenPicked;

		private bool _collapsed;
		public bool IsCollapsed
		{
			get => _collapsed;
			set
			{
				if (_collapsed == value) return;
				_collapsed = value;
				Width = value ? Collapsed : Expanded;
				MeasureRows();
				Invalidate();
			}
		}

		public NavRail()
		{
			Dock = DockStyle.Left;
			Width = Expanded;
			BackColor = Theme.P.NavBg;
			Padding = new Padding(0, Theme.S.Sm, 0, Theme.S.Sm);
			UiKit.Themed(this, c => { c.BackColor = Theme.P.NavBg; c.Invalidate(); });
		}

		public void Bind(IReadOnlyList<ScreenInfo> screens)
		{
			_screens = screens;
			MeasureRows();
			Invalidate();
		}

		public void SetCurrent(ScreenInfo? s) { _current = s; Invalidate(); }

		// Rows and group captions are measured once into a flat list so hit
		// testing and painting cannot disagree.
		private void MeasureRows()
		{
			_rows.Clear();
			int y = Theme.S.Sm;
			string? group = null;
			foreach (var s in _screens)
			{
				if (s.Group != group)
				{
					group = s.Group;
					if (!_collapsed) { _rows.Add(new Entry(null, group, y, GroupH)); y += GroupH; }
					else if (_rows.Count > 0) { _rows.Add(new Entry(null, "", y, Theme.S.Md)); y += Theme.S.Md; }
				}
				_rows.Add(new Entry(s, s.Group, y, RowH));
				y += RowH + GapY;
			}
		}

		private int HitTest(Point p)
		{
			for (int i = 0; i < _rows.Count; i++)
			{
				var r = _rows[i];
				if (r.Screen != null && p.Y >= r.Y && p.Y < r.Y + r.Height) return i;
			}
			return -1;
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			int h = HitTest(e.Location);
			if (h != _hover)
			{
				_hover = h;
				Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
				// Collapsed rows show only a glyph, so the name needs a tooltip.
				_tips.SetToolTip(this, h >= 0 && _collapsed ? _rows[h].Screen!.Title : "");
				Invalidate();
			}
			base.OnMouseMove(e);
		}

		protected override void OnMouseLeave(EventArgs e)
		{
			_hover = -1; Cursor = Cursors.Default; Invalidate();
			base.OnMouseLeave(e);
		}

		protected override void OnMouseClick(MouseEventArgs e)
		{
			int i = HitTest(e.Location);
			if (i >= 0 && _rows[i].Screen is { } s) ScreenPicked?.Invoke(s);
			base.OnMouseClick(e);
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			var g = e.Graphics;
			g.Clear(Theme.P.NavBg);
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

			using (var rule = new Pen(Theme.P.NavLine, 1))
				g.DrawLine(rule, Width - 1, 0, Width - 1, Height);

			for (int i = 0; i < _rows.Count; i++)
			{
				var row = _rows[i];
				if (row.Screen == null)
				{
					if (_collapsed || string.IsNullOrEmpty(row.Group)) continue;
					TextRenderer.DrawText(g, UiKit.Spaced(row.Group.ToUpperInvariant()), UiFonts.Caption,
						new Rectangle(Theme.S.Lg, row.Y, Width - Theme.S.Xl, GroupH), Theme.P.InkFaint,
						TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
					continue;
				}

				var s = row.Screen;
				bool selected = s == _current;
				bool hot = i == _hover && !selected;
				var rect = new Rectangle(Theme.S.Sm, row.Y, Math.Max(10, Width - Theme.S.Md - 1), RowH);

				if (selected || hot)
				{
					using var path = UiKit.Rounded(rect, Theme.R.Button);
					using var b = new SolidBrush(selected ? Theme.P.AccentSubtle : Theme.Mix(Theme.P.NavBg, Theme.P.Accent, 0.07));
					g.FillPath(b, path);
				}
				if (selected)
				{
					// A bar on the leading edge is the app's selection language,
					// in the rail, lists, trees and dropdowns alike.
					using var bar = new SolidBrush(Theme.P.Accent);
					using var path = UiKit.Rounded(new Rectangle(rect.X, rect.Y + 6, 3, rect.Height - 12), 2);
					g.FillPath(bar, path);
				}

				var fg = selected ? Theme.P.Accent : hot ? Theme.P.Ink : Theme.P.InkMuted;
				int x = rect.X + Theme.S.Sm;
				if (UiFonts.HasIconFont)
				{
					TextRenderer.DrawText(g, s.Glyph, UiFonts.Icon(14f), new Rectangle(x, rect.Y, IconW, RowH), fg,
						TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
				}
				x += IconW;
				if (_collapsed) continue;

				int shortcutW = 0;
				if (!string.IsNullOrEmpty(s.ShortcutText))
				{
					shortcutW = TextRenderer.MeasureText(g, s.ShortcutText, UiFonts.Micro).Width + Theme.S.Sm;
					TextRenderer.DrawText(g, s.ShortcutText, UiFonts.Micro,
						new Rectangle(rect.Right - shortcutW, rect.Y, shortcutW - Theme.S.Xs, RowH),
						selected ? Theme.Mix(Theme.P.Accent, Theme.P.NavBg, 0.35) : Theme.P.InkFaint,
						TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix);
				}
				TextRenderer.DrawText(g, s.Title, selected ? UiFonts.BodyStrong : UiFonts.Body,
					new Rectangle(x, rect.Y, Math.Max(10, rect.Right - x - shortcutW), RowH), fg,
					TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			}
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing) _tips.Dispose();
			base.Dispose(disposing);
		}
	}
}
