using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TLV_Parser
{
	// One line of the terminal's screen.
	public enum PosSize { Small, Normal, Large }
	public enum PosInk { Normal, Dim, Ok, Fail, Accent }
	public sealed record PosLine(string Text, PosSize Size = PosSize.Normal, HorizontalAlignment Align = HorizontalAlignment.Center, PosInk Ink = PosInk.Normal);

	// A generic handheld payment terminal, drawn: dark body, four contactless
	// status lights and the contactless symbol above a colour screen, a
	// keypad with red Cancel, yellow Clear and green Enter, and the chip card
	// slot at the bottom. Keys are raised through KeyPressed ("0".."9",
	// "CANCEL", "CLEAR", "ENTER", "*", "#"); the physical keyboard maps to
	// them (digits, Esc, Backspace, Enter).
	public sealed class PosTerminalView : Control
	{
		public event Action<string>? KeyPressed;

		private string _title = "TEST TERMINAL";
		private IReadOnlyList<PosLine> _lines = Array.Empty<PosLine>();
		private int _leds;            // lights lit, 0..4
		private bool _ledsFail;
		private bool _slotLit, _nfcPulse;
		private int _tick;
		private string? _down;
		private readonly System.Windows.Forms.Timer _anim = new() { Interval = 120 };
		private readonly Dictionary<string, RectangleF> _keys = new();

		public const int DeviceWidth = 360, DeviceHeight = 700;

		public PosTerminalView()
		{
			SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
			TabStop = true;
			MinimumSize = new Size(DeviceWidth + 20, DeviceHeight + 20);
			_anim.Tick += (s, e) => { _tick++; if (_slotLit || _nfcPulse || _ledsCycling) Invalidate(); };
			_anim.Start();
			Disposed += (s, e) => _anim.Dispose();
		}

		public string Title { get => _title; set { _title = value; Invalidate(); } }
		public IReadOnlyList<PosLine> Lines => _lines;
		public string ScreenText => string.Join(" | ", _lines.Where(l => l.Text.Length > 0).Select(l => l.Text));
		public void SetScreen(params PosLine[] lines) { _lines = lines; Invalidate(); }

		// Contactless status lights: 1 lit while waiting, then one per step,
		// all four green on success (or red on failure).
		private bool _ledsCycling;
		public void SetLeds(int lit, bool fail = false, bool cycling = false) { _leds = Math.Clamp(lit, 0, 4); _ledsFail = fail; _ledsCycling = cycling; Invalidate(); }
		public void SetPrompt(bool slot, bool nfc) { _slotLit = slot; _nfcPulse = nfc; Invalidate(); }

		public void Press(string key) => KeyPressed?.Invoke(key);

		protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Escape or Keys.Back || base.IsInputKey(keyData);
		protected override void OnKeyDown(KeyEventArgs e)
		{
			string? k = e.KeyCode switch
			{
				>= Keys.D0 and <= Keys.D9 when !e.Shift => ((int)(e.KeyCode - Keys.D0)).ToString(),
				>= Keys.NumPad0 and <= Keys.NumPad9 => ((int)(e.KeyCode - Keys.NumPad0)).ToString(),
				Keys.Enter => "ENTER", Keys.Escape => "CANCEL", Keys.Back or Keys.Delete => "CLEAR",
				_ => null
			};
			if (k != null) { Flash(k); Press(k); e.Handled = true; }
			base.OnKeyDown(e);
		}

		private void Flash(string key)
		{
			_down = key; Invalidate();
			var t = new System.Windows.Forms.Timer { Interval = 110 };
			t.Tick += (s, e) => { t.Stop(); t.Dispose(); if (_down == key) { _down = null; Invalidate(); } };
			t.Start();
		}

		protected override void OnMouseDown(MouseEventArgs e)
		{
			Focus();
			_down = _keys.FirstOrDefault(k => k.Value.Contains(e.Location)).Key;
			Invalidate();
			base.OnMouseDown(e);
		}

		protected override void OnMouseUp(MouseEventArgs e)
		{
			string? k = _down;
			_down = null; Invalidate();
			if (k != null && _keys.TryGetValue(k, out var r) && r.Contains(e.Location)) Press(k);
			base.OnMouseUp(e);
		}

		protected override void OnMouseMove(MouseEventArgs e)
		{
			Cursor = _keys.Values.Any(r => r.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
			base.OnMouseMove(e);
		}

		private static GraphicsPath Round(RectangleF r, float rad)
		{
			var p = new GraphicsPath();
			float d = rad * 2;
			p.AddArc(r.X, r.Y, d, d, 180, 90);
			p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
			p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
			p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
			p.CloseFigure();
			return p;
		}

		protected override void OnPaint(PaintEventArgs e)
		{
			var g = e.Graphics;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
			g.Clear(BackColor);

			float x0 = (Width - DeviceWidth) / 2f, y0 = Math.Max(6, (Height - DeviceHeight) / 2f);
			var body = new RectangleF(x0, y0, DeviceWidth, DeviceHeight);

			// Shadow and body.
			using (var sh = Round(new RectangleF(body.X + 6, body.Y + 10, body.Width, body.Height), 34))
			using (var shb = new SolidBrush(Color.FromArgb(50, 0, 0, 0))) g.FillPath(shb, sh);
			using (var bp = Round(body, 34))
			{
				using var bb = new LinearGradientBrush(body, Color.FromArgb(58, 63, 72), Color.FromArgb(26, 28, 33), LinearGradientMode.Vertical);
				g.FillPath(bb, bp);
				using var edge = new Pen(Color.FromArgb(90, 96, 108), 2f);
				g.DrawPath(edge, bp);
			}

			// Contactless lights and symbol.
			float ly = body.Y + 26;
			for (int i = 0; i < 4; i++)
			{
				var led = new RectangleF(body.X + 112 + i * 38, ly, 14, 14);
				bool lit = _ledsCycling ? i == _tick % 4 || i < _leds : i < _leds;
				Color c = !lit ? Color.FromArgb(60, 66, 74) : _ledsFail && !_ledsCycling ? Color.FromArgb(240, 70, 60) : Color.FromArgb(80, 230, 110);
				using var lb = new SolidBrush(c);
				g.FillEllipse(lb, led);
				if (lit) { using var glow = new Pen(Color.FromArgb(90, c), 4f); g.DrawEllipse(glow, RectangleF.Inflate(led, 2, 2)); }
			}
			DrawContactless(g, new PointF(body.X + DeviceWidth / 2f - 12, body.Y + 64), _nfcPulse ? _tick % 4 : 4);

			// Screen.
			var scr = new RectangleF(body.X + 26, body.Y + 96, DeviceWidth - 52, 236);
			using (var bezel = Round(RectangleF.Inflate(scr, 6, 6), 10)) using (var bz = new SolidBrush(Color.FromArgb(12, 13, 16))) g.FillPath(bz, bezel);
			using (var sp = Round(scr, 6)) using (var sb = new SolidBrush(Color.FromArgb(246, 248, 250))) g.FillPath(sb, sp);
			var head = new RectangleF(scr.X, scr.Y, scr.Width, 24);
			using (var hp = new GraphicsPath())
			{
				hp.AddArc(head.X, head.Y, 12, 12, 180, 90); hp.AddArc(head.Right - 12, head.Y, 12, 12, 270, 90);
				hp.AddLine(head.Right, head.Bottom, head.X, head.Bottom); hp.CloseFigure();
				using var hb = new SolidBrush(Color.FromArgb(24, 58, 92)); g.FillPath(hb, hp);
			}
			using (var hf = UiFonts.Get("Segoe UI", 8.5f, FontStyle.Bold))
			{
				TextRenderer.DrawText(g, _title, hf, Rectangle.Round(new RectangleF(head.X + 8, head.Y, head.Width - 70, head.Height)), Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
				TextRenderer.DrawText(g, DateTime.Now.ToString("HH:mm"), hf, Rectangle.Round(new RectangleF(head.Right - 60, head.Y, 52, head.Height)), Color.White, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
			}
			DrawLines(g, new RectangleF(scr.X + 10, head.Bottom + 6, scr.Width - 20, scr.Bottom - head.Bottom - 12));

			// Keypad.
			_keys.Clear();
			float kx = body.X + 34, ky = body.Y + 356, kw = 86, kh = 46, gap = 12;
			string[] digits = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "*", "0", "#" };
			for (int i = 0; i < digits.Length; i++)
				Key(g, digits[i], new RectangleF(kx + (i % 3) * (kw + gap), ky + (i / 3) * (kh + 10), kw, kh), Color.FromArgb(236, 238, 241), Color.FromArgb(30, 32, 36));
			float fy = ky + 4 * (kh + 10) + 4;
			Key(g, "CANCEL", new RectangleF(kx, fy, kw, kh), Color.FromArgb(214, 48, 49), Color.White, "✕");
			Key(g, "CLEAR", new RectangleF(kx + kw + gap, fy, kw, kh), Color.FromArgb(246, 196, 40), Color.FromArgb(40, 34, 10), "‹");
			Key(g, "ENTER", new RectangleF(kx + 2 * (kw + gap), fy, kw, kh), Color.FromArgb(36, 166, 82), Color.White, "○");

			// Chip card slot.
			var slot = new RectangleF(body.X + 60, body.Bottom - 30, DeviceWidth - 120, 12);
			using (var slp = Round(slot, 6)) using (var slb = new SolidBrush(Color.FromArgb(8, 9, 11))) g.FillPath(slb, slp);
			if (_slotLit && _tick % 6 < 4)
			{
				using var glow = new Pen(Color.FromArgb(200, 80, 170, 255), 3f);
				using var gp = Round(RectangleF.Inflate(slot, 2, 2), 7);
				g.DrawPath(glow, gp);
			}
			using (var lf = UiFonts.Get("Segoe UI", 7f))
				TextRenderer.DrawText(g, _slotLit ? "INSERT CHIP CARD" : "", lf, Rectangle.Round(new RectangleF(slot.X, slot.Y - 18, slot.Width, 16)), Color.FromArgb(150, 190, 230), TextFormatFlags.HorizontalCenter);
		}

		private void Key(Graphics g, string id, RectangleF r, Color face, Color ink, string? sub = null)
		{
			_keys[id] = r;
			bool down = _down == id;
			var rr = down ? new RectangleF(r.X, r.Y + 2, r.Width, r.Height - 2) : r;
			using (var sp = Round(new RectangleF(r.X, r.Y + 3, r.Width, r.Height), 10)) using (var sb = new SolidBrush(Color.FromArgb(120, 0, 0, 0))) g.FillPath(sb, sp);
			using (var kp = Round(rr, 10))
			{
				using var kb = new LinearGradientBrush(rr, down ? ControlPaint.Dark(face, 0.08f) : ControlPaint.Light(face, 0.15f), down ? ControlPaint.Dark(face, 0.15f) : face, LinearGradientMode.Vertical);
				g.FillPath(kb, kp);
			}
			string label = id is "CANCEL" or "CLEAR" or "ENTER" ? id : id;
			var f = id.Length == 1 ? UiFonts.Get("Segoe UI", 16f, FontStyle.Bold) : UiFonts.Get("Segoe UI", 9f, FontStyle.Bold);
			TextRenderer.DrawText(g, label, f, Rectangle.Round(rr), ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
		}

		private static void DrawContactless(Graphics g, PointF c, int arcs)
		{
			for (int i = 0; i < 4; i++)
			{
				float r = 6 + i * 6;
				var alpha = i < arcs ? 255 : 60;
				using var p = new Pen(Color.FromArgb(alpha, 230, 236, 244), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
				g.DrawArc(p, c.X - r, c.Y - r, r * 2, r * 2, -50, 100);
			}
		}

		private void DrawLines(Graphics g, RectangleF area)
		{
			float y = area.Y;
			foreach (var l in _lines)
			{
				var f = l.Size switch
				{
					PosSize.Large => UiFonts.Get("Segoe UI", 17f, FontStyle.Bold),
					PosSize.Small => UiFonts.Get("Segoe UI", 8.5f),
					_ => UiFonts.Get("Segoe UI", 11f, FontStyle.Bold)
				};
				Color ink = l.Ink switch
				{
					PosInk.Dim => Color.FromArgb(100, 108, 118),
					PosInk.Ok => Color.FromArgb(20, 140, 60),
					PosInk.Fail => Color.FromArgb(200, 40, 40),
					PosInk.Accent => Color.FromArgb(24, 58, 92),
					_ => Color.FromArgb(20, 24, 30)
				};
				var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | (l.Align switch { HorizontalAlignment.Left => TextFormatFlags.Left, HorizontalAlignment.Right => TextFormatFlags.Right, _ => TextFormatFlags.HorizontalCenter });
				var size = TextRenderer.MeasureText(g, l.Text.Length == 0 ? " " : l.Text, f, new Size((int)area.Width, 1000), flags);
				if (y + size.Height > area.Bottom + 2) break;
				TextRenderer.DrawText(g, l.Text, f, Rectangle.Round(new RectangleF(area.X, y, area.Width, size.Height)), ink, flags);
				y += size.Height + (l.Size == PosSize.Large ? 4 : 1);
			}
		}
	}
}
