using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TLV_Parser
{
	// Non-blocking outcome notice ("Saved to…", "Copied"), bottom-right of the
	// owner window. Replaces the modal dialog for results that need no answer.
	public sealed class Toast : Form
	{
		private const int W = 340, H = 64, Gap = 10;
		private static readonly List<Toast> _open = new();

		private readonly Theme.Status _status;
		private readonly string _headline, _detail;
		private readonly System.Windows.Forms.Timer _life = new();

		private Toast(Theme.Status status, string headline, string detail, int ms)
		{
			_status = status; _headline = headline; _detail = detail;

			FormBorderStyle = FormBorderStyle.None;
			StartPosition = FormStartPosition.Manual;
			ShowInTaskbar = false;
			MinimizeBox = MaximizeBox = false;
			Size = new Size(W, H);
			BackColor = Theme.Bg(status);
			SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

			_life.Interval = ms;
			_life.Tick += (s, e) => Close();
			Click += (s, e) => Close();
			Cursor = Cursors.Hand;
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			var g = e.Graphics;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
			g.Clear(Theme.Bg(_status));

			using (var path = UiKit.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Theme.R.Card))
			{
				using var b = new SolidBrush(Theme.Bg(_status));
				g.FillPath(b, path);
				using var pen = new Pen(Theme.Bar(_status), 1);
				g.DrawPath(pen, path);
				g.SetClip(path);
				using var bar = new SolidBrush(Theme.Bar(_status));
				g.FillRectangle(bar, 0, 0, 4, Height);
				g.ResetClip();
			}

			int x = Theme.S.Lg;
			if (UiFonts.HasIconFont)
			{
				string glyph = _status switch
				{
					Theme.Status.Pass => Glyph.Pass, Theme.Status.Fail => Glyph.Fail,
					Theme.Status.Warn => Glyph.Warn, _ => Glyph.Info
				};
				TextRenderer.DrawText(g, glyph, UiFonts.Icon(15f), new Rectangle(x, 0, 22, Height),
					Theme.Bar(_status), TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
				x += 22 + Theme.S.Md;
			}

			int width = Math.Max(10, Width - x - Theme.S.Md);
			if (string.IsNullOrEmpty(_detail))
				TextRenderer.DrawText(g, _headline, UiFonts.BodyStrong, new Rectangle(x, 0, width, Height),
					Theme.Fg(_status), TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			else
			{
				TextRenderer.DrawText(g, _headline, UiFonts.BodyStrong, new Rectangle(x, 13, width, 18),
					Theme.Fg(_status), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
				TextRenderer.DrawText(g, _detail, UiFonts.Micro, new Rectangle(x, 33, width, 18),
					Theme.Mix(Theme.Fg(_status), Theme.Bg(_status), 0.25),
					TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			}
		}

		protected override void OnShown(EventArgs e)
		{
			base.OnShown(e);
			_life.Start();
		}

		protected override void OnFormClosed(FormClosedEventArgs e)
		{
			_life.Stop();
			_life.Dispose();
			_open.Remove(this);
			Restack();
			base.OnFormClosed(e);
		}

		// Toasts stack upward from the bottom-right corner of the owner.
		private static void Restack()
		{
			for (int i = 0; i < _open.Count; i++)
			{
				var t = _open[i];
				if (t.Owner == null) continue;
				var b = t.Owner.Bounds;
				t.Location = new Point(b.Right - W - Theme.S.Xl, b.Bottom - (H + Gap) * (i + 1) - Theme.S.Xxl);
			}
		}

		public static void Show(Form owner, Theme.Status status, string headline, string detail = "", int ms = 4000)
		{
			if (owner == null || owner.IsDisposed) return;
			var toast = new Toast(status, headline, detail, ms) { Owner = owner };
			_open.Add(toast);
			Restack();
			toast.Show(owner);
			owner.Activate();   // the toast must not steal focus from the screen
		}

		// Convenience wrappers used by the screens.
		public static void Ok(Form owner, string headline, string detail = "") => Show(owner, Theme.Status.Pass, headline, detail);
		public static void Info(Form owner, string headline, string detail = "") => Show(owner, Theme.Status.Info, headline, detail);
		public static void Warn(Form owner, string headline, string detail = "") => Show(owner, Theme.Status.Warn, headline, detail);
		public static void Error(Form owner, string headline, string detail = "") => Show(owner, Theme.Status.Fail, headline, detail, 6000);
	}
}
