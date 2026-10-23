using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TLV_Parser
{
	// An animated prompt drawn by the tool itself (no image files): a card
	// tapping a contactless reader, with the field arcs pulsing, or a card
	// sliding into a chip reader's slot. Shown while the run waits for the
	// card on the other interface.
	public sealed class CardPromptPanel : Panel
	{
		public enum PromptMode { Tap, Insert }
		private readonly System.Windows.Forms.Timer _timer = new() { Interval = 50 };
		private int _tick;
		public PromptMode Mode { get; private set; } = PromptMode.Tap;
		public string Caption { get; private set; } = "";

		public CardPromptPanel()
		{
			DoubleBuffered = true;
			BackColor = Theme.P.SurfaceRaised;
			UiKit.Themed(this, c => c.BackColor = Theme.P.SurfaceRaised);
			Height = 150;
			_timer.Tick += (s, e) => { _tick++; Invalidate(); };
		}

		public void Show(PromptMode mode, string caption)
		{
			Mode = mode; Caption = caption; _tick = 0;
			Visible = true;
			_timer.Start();
		}

		public void Stop() { _timer.Stop(); Visible = false; }

		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			var g = e.Graphics;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			using (var border = new Pen(UiKit.BorderSubtle)) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
			float t = (_tick % 40) / 40f;   // one cycle every two seconds
			int cx = Width / 2, cy = Height / 2 - 8;
			if (Mode == PromptMode.Tap) DrawTap(g, cx, cy, t); else DrawInsert(g, cx, cy, t);
			TextRenderer.DrawText(g, Caption, UiFonts.Get("Segoe UI Semibold", 10f, FontStyle.Bold), new Rectangle(0, Height - 30, Width, 26), UiKit.Primary, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
		}

		private static void DrawCard(Graphics g, RectangleF r, float angle)
		{
			var state = g.Save();
			g.TranslateTransform(r.X + r.Width / 2, r.Y + r.Height / 2);
			g.RotateTransform(angle);
			var local = new RectangleF(-r.Width / 2, -r.Height / 2, r.Width, r.Height);
			using var path = UiKit.Rounded(Rectangle.Round(local), 6);
			using (var fill = new LinearGradientBrush(local, Color.FromArgb(24, 92, 160), Color.FromArgb(40, 140, 180), 30f)) g.FillPath(fill, path);
			using (var chip = new SolidBrush(Color.FromArgb(240, 200, 90))) g.FillRectangle(chip, local.X + 10, local.Y + 12, 14, 11);
			using (var pen = new Pen(Color.FromArgb(180, 255, 255, 255), 1.5f)) { g.DrawLine(pen, local.X + 10, local.Y + 34, local.X + 46, local.Y + 34); g.DrawLine(pen, local.X + 10, local.Y + 40, local.X + 36, local.Y + 40); }
			g.Restore(state);
		}

		// The card descends onto the reader and the field arcs ripple outwards.
		private static void DrawTap(Graphics g, int cx, int cy, float t)
		{
			// reader: a flat pad with the contactless symbol
			var pad = new Rectangle(cx - 70, cy + 22, 140, 26);
			using (var padBrush = new SolidBrush(Color.FromArgb(70, 80, 100))) using (var padPath = UiKit.Rounded(pad, 6)) g.FillPath(padBrush, padPath);
			using (var pen = new Pen(Color.FromArgb(120, 200, 255), 2f))
				for (int i = 1; i <= 3; i++)
				{
					float phase = ((t * 3) + i) % 3 / 3f;            // staggered ripples
					int r = (int)(8 + phase * 36);
					pen.Color = Color.FromArgb((int)(220 * (1 - phase)), 90, 170, 255);
					g.DrawArc(pen, cx - r, cy + 34 - r, r * 2, r * 2, 215, 110);
				}
			// card: eases down, pauses, lifts
			float y = t < 0.4f ? Ease(t / 0.4f) : t < 0.7f ? 1f : 1f - Ease((t - 0.7f) / 0.3f);
			var card = new RectangleF(cx - 32, cy - 60 + y * 44, 64, 42);
			DrawCard(g, card, -12f);
		}

		// The card slides into the slot of a chip reader, chip first.
		private static void DrawInsert(Graphics g, int cx, int cy, float t)
		{
			var body = new Rectangle(cx - 20, cy - 10, 100, 48);
			using (var readerBrush = new SolidBrush(Color.FromArgb(70, 80, 100))) using (var path = UiKit.Rounded(body, 8)) g.FillPath(readerBrush, path);
			using (var slot = new SolidBrush(Color.FromArgb(25, 30, 40))) g.FillRectangle(slot, cx - 20, cy + 4, 8, 22);
			using (var led = new SolidBrush(t > 0.55f && t < 0.9f ? Color.FromArgb(60, 200, 90) : Color.FromArgb(120, 120, 120))) g.FillEllipse(led, cx + 62, cy - 2, 8, 8);
			float x = t < 0.55f ? Ease(t / 0.55f) : t < 0.8f ? 1f : 1f - Ease((t - 0.8f) / 0.2f);
			var card = new RectangleF(cx - 120 + x * 64, cy - 6, 64, 42);
			// the part of the card inside the reader is hidden
			var clip = g.Clip;
			g.SetClip(new Rectangle(0, 0, cx - 18, 1000));
			DrawCard(g, card, 0f);
			g.Clip = clip;
		}

		private static float Ease(float x) => x < 0 ? 0 : x > 1 ? 1 : (float)(0.5 - 0.5 * Math.Cos(x * Math.PI));
	}
}
