using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace TLV_Parser
{
	// ── CARD FACE ────────────────────────────────────────────────────────
	// Draws the prepared data the way it will look on the plastic: product
	// name, scheme, chip, AID, CA index, PAN, dates, PSN and cardholder name.
	// Drawn at a fixed ID-1 aspect ratio (85.6 × 54 mm) in logical units and
	// scaled to the panel, so it never stretches with the window.
	public sealed class CardFacePanel : Panel
	{
		private const float LogicalW = 340f, LogicalH = 214f;   // 1.586 : 1, like a real card
		private CardImage? _img;

		public CardFacePanel()
		{
			DoubleBuffered = true;
			Dock = DockStyle.None;
			Anchor = AnchorStyles.Left | AnchorStyles.Top;
			Size = new Size((int)LogicalW, (int)LogicalH);
			Margin = new Padding(0, 0, 0, 8);
			BackColor = Color.Transparent;
		}

		public void Show(CardImage? img) { _img = img; Invalidate(); }

		private static string Ascii(string? hex)
		{
			if (hex == null || !HexUtil.IsHex(hex)) return "";
			return Encoding.ASCII.GetString(HexUtil.Bytes(hex)).Trim().Replace("/", " / ");
		}

		private static string GroupPan(string pan)
		{
			var sb = new StringBuilder();
			for (int i = 0; i < pan.Length; i++) { if (i > 0 && i % 4 == 0) sb.Append(' '); sb.Append(pan[i]); }
			return sb.ToString();
		}

		private static string MmYy(string? yymmdd) =>
			yymmdd is { Length: 6 } x ? $"{x.Substring(2, 2)}/{x.Substring(0, 2)}" : "—";

		protected override void OnPaint(PaintEventArgs e)
		{
			base.OnPaint(e);
			var g = e.Graphics;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

			// Everything below is laid out on the 340 × 214 logical card.
			float scale = Math.Min(Width / LogicalW, Height / LogicalH);
			g.ScaleTransform(scale, scale);

			var rect = new RectangleF(0.5f, 0.5f, LogicalW - 1, LogicalH - 1);
			using var path = Rounded(rect, 14);
			bool loaded = _img != null;

			// The empty card is a flat neutral plate; a read card gets the plastic.
			using (var bg = loaded
				? new LinearGradientBrush(rect, Color.FromArgb(58, 167, 199), Color.FromArgb(30, 120, 160), 35f)
				: new LinearGradientBrush(rect, Theme.P.SurfaceRaised, Theme.P.LineStrong, 35f))
				g.FillPath(bg, path);

			// Chip
			var chip = new RectangleF(22, 58, 44, 34);
			using (var chipPath = Rounded(chip, 6))
			using (var gold = new LinearGradientBrush(chip, Color.FromArgb(240, 214, 130), Color.FromArgb(200, 160, 60), 60f))
			using (var line = new Pen(Color.FromArgb(120, 100, 70, 20), 1))
			{
				g.FillPath(gold, chipPath);
				g.DrawPath(line, chipPath);
				g.DrawLine(line, chip.Left + 14, chip.Top, chip.Left + 14, chip.Bottom);
				g.DrawLine(line, chip.Right - 14, chip.Top, chip.Right - 14, chip.Bottom);
				g.DrawLine(line, chip.Left, chip.Top + 12, chip.Right, chip.Top + 12);
				g.DrawLine(line, chip.Left, chip.Bottom - 12, chip.Right, chip.Bottom - 12);
			}

			Color ink = loaded ? Color.White : Theme.P.InkMuted;
			Color dim = loaded ? Color.FromArgb(215, 240, 248) : Theme.P.InkFaint;
			var product = UiFonts.Get("Segoe UI Semibold", 12f, FontStyle.Bold);
			var small = UiFonts.Get("Segoe UI", 7.5f);
			var mono = UiFonts.Mono;
			var pan = UiFonts.Get(UiFonts.MonoLarge.FontFamily.Name, 15.5f, FontStyle.Bold);
			var value = UiFonts.Body;
			using var inkBrush = new SolidBrush(ink);
			using var dimBrush = new SolidBrush(dim);

			if (!loaded)
			{
				g.DrawString("No card loaded", product, inkBrush, 20, 18);
				g.DrawString("Run the checks to read the prepared data.", small, dimBrush, 20, 44);
				return;
			}

			// Top row: product name left, scheme right
			string productName = Ascii(_img!.First("9F12")) is { Length: > 0 } p ? p : Ascii(_img.First("50"));
			g.DrawString(productName.Length > 0 ? productName : "EMV application", product, inkBrush, 18, 14);
			DrawRight(g, _img.SchemeName, small, dimBrush, 20);

			// Right column: AID and CA index
			DrawRight(g, _img.Aid ?? "", mono, dimBrush, 62);
			DrawRight(g, "CA index " + (_img.First("8F") ?? "—"), small, dimBrush, 80);

			// PAN
			g.DrawString(GroupPan(_img.PanDigits ?? "—"), pan, inkBrush, 18, 104);

			// Dates and PSN
			g.DrawString("VALID FROM", small, dimBrush, 20, 140);
			g.DrawString(MmYy(_img.Effective), value, inkBrush, 20, 152);
			g.DrawString("VALID THRU", small, dimBrush, 110, 140);
			g.DrawString(MmYy(_img.Expiry), value, inkBrush, 110, 152);
			g.DrawString("PSN", small, dimBrush, 200, 140);
			g.DrawString(_img.Psn ?? "—", value, inkBrush, 200, 152);

			// Cardholder
			string holder = Ascii(_img.First("5F20"));
			g.DrawString(holder.Length > 0 ? holder : "(no cardholder name)", value, inkBrush, 18, LogicalH - 34);
		}

		private static void DrawRight(Graphics g, string text, Font font, Brush brush, float y)
		{
			var size = g.MeasureString(text, font);
			g.DrawString(text, font, brush, LogicalW - size.Width - 18, y);
		}

		private static GraphicsPath Rounded(RectangleF r, float radius)
		{
			float d = radius * 2;
			var p = new GraphicsPath();
			p.AddArc(r.X, r.Y, d, d, 180, 90);
			p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
			p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
			p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
			p.CloseFigure();
			return p;
		}
	}
}
