using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TLV_Parser
{
	public enum AlertKind { Error, Warning, Info }

	// The tool's own message box: the same card, caption and buttons as the
	// rest of the screens, a coloured badge for the kind, the message in plain
	// words and the detail (reader names, codes) underneath in grey.
	public sealed class AlertForm : Form
	{
		public static void Show(IWin32Window? owner, string title, string message, string? detail = null, AlertKind kind = AlertKind.Error)
		{
			using var f = new AlertForm(title, message, detail, kind);
			if (owner != null) f.ShowDialog(owner); else f.ShowDialog();
		}

		// For screenshots and tests: the dialog without showing it modally.
		public static AlertForm Create(string title, string message, string? detail = null, AlertKind kind = AlertKind.Error) => new(title, message, detail, kind);

		private AlertForm(string title, string message, string? detail, AlertKind kind)
		{
			Text = title;
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			BackColor = UiKit.Canvas;
			Font = new Font("Segoe UI", 9.75f);

			var (badge, glyph, caption) = kind switch
			{
				AlertKind.Error => (Color.FromArgb(183, 69, 69), "✖", "SOMETHING WENT WRONG"),
				AlertKind.Warning => (Color.FromArgb(200, 130, 0), "▲", "PLEASE CHECK"),
				_ => (UiKit.Primary, "i", "INFORMATION")
			};

			var card = UiKit.Card();
			card.Padding = new Padding(22, 18, 22, 16);
			var cap = new Label { Dock = DockStyle.Top, Height = 30, Text = caption, Font = new Font("Segoe UI", 8.75f, FontStyle.Bold), ForeColor = UiKit.LabelCaption, TextAlign = ContentAlignment.MiddleLeft };

			var body = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, BackColor = Color.Transparent, Padding = new Padding(0, 6, 0, 6) };
			body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
			body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			var icon = new Panel { Width = 44, Height = 44, Margin = new Padding(0, 2, 0, 0), BackColor = Color.Transparent };
			icon.Paint += (s, e) =>
			{
				e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
				using var b = new SolidBrush(badge); e.Graphics.FillEllipse(b, 0, 0, 43, 43);
				TextRenderer.DrawText(e.Graphics, glyph, new Font("Segoe UI Semibold", kind == AlertKind.Info ? 16f : 15f, FontStyle.Bold), new Rectangle(0, 0, 44, 44), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
			};
			var text = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Color.Transparent, Margin = new Padding(0), Dock = DockStyle.Fill };
			text.Controls.Add(new Label { Text = message, AutoSize = true, MaximumSize = new Size(380, 0), Font = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold), ForeColor = UiKit.TextPrimary, Margin = new Padding(0, 4, 0, 6) });
			if (!string.IsNullOrWhiteSpace(detail))
				text.Controls.Add(new Label { Text = detail, AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = UiKit.TextSecondary, Margin = new Padding(0, 0, 0, 4) });
			body.Controls.Add(icon, 0, 0);
			body.Controls.Add(text, 1, 0);

			var ok = UiKit.PrimaryButton("OK", 110);
			ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
			var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, BackColor = Color.Transparent, Padding = new Padding(0, 10, 0, 0) };
			buttons.Controls.Add(ok);
			card.Controls.Add(body);
			card.Controls.Add(cap);
			card.Controls.Add(buttons);
			body.BringToFront();
			var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = UiKit.Canvas };
			outer.Controls.Add(card);
			Controls.Add(outer);
			AcceptButton = ok; CancelButton = ok;
			ClientSize = new Size(520, 100);
			Load += (s, e) => { ClientSize = new Size(520, Math.Max(190, cap.Height + body.PreferredSize.Height + buttons.Height + 24 + 36 + 12)); };
		}
	}
}
