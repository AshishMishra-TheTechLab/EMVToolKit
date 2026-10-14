using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TLV_Parser
{
	public enum AlertKind { Error, Warning, Info, Question }

	// The tool's own message box: the same card, caption and buttons as the
	// rest of the screens, a coloured badge for the kind, the message in plain
	// words and the detail (reader names, codes) underneath in grey. Used for
	// every message in the application, through AlertForm.Show or Msg.Show.
	public sealed class AlertForm : Form
	{
		public static void Show(IWin32Window? owner, string title, string message, string? detail = null, AlertKind kind = AlertKind.Error)
			=> Ask(owner, title, message, detail, kind, MessageBoxButtons.OK);

		public static DialogResult Ask(IWin32Window? owner, string title, string message, string? detail, AlertKind kind, MessageBoxButtons buttons, MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
		{
			using var f = new AlertForm(title, message, detail, kind, buttons, defaultButton);
			owner ??= Form.ActiveForm;
			return owner != null && owner is Control { IsHandleCreated: true } ? f.ShowDialog(owner) : f.ShowDialog();
		}

		// For screenshots and tests: the dialog without showing it modally.
		public static AlertForm Create(string title, string message, string? detail = null, AlertKind kind = AlertKind.Error, MessageBoxButtons buttons = MessageBoxButtons.OK) => new(title, message, detail, kind, buttons, MessageBoxDefaultButton.Button1);

		public IReadOnlyList<string> ButtonTexts { get; }
		public string MessageText { get; }

		private AlertForm(string title, string message, string? detail, AlertKind kind, MessageBoxButtons buttonSet, MessageBoxDefaultButton defaultButton)
		{
			Text = title;
			MessageText = message;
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
				AlertKind.Question => (UiKit.Primary, "?", "PLEASE CONFIRM"),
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
				TextRenderer.DrawText(e.Graphics, glyph, new Font("Segoe UI Semibold", kind is AlertKind.Info or AlertKind.Question ? 16f : 15f, FontStyle.Bold), new Rectangle(0, 0, 44, 44), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
			};
			var text = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Color.Transparent, Margin = new Padding(0), Dock = DockStyle.Fill };
			text.Controls.Add(new Label { Text = message, AutoSize = true, MaximumSize = new Size(420, 0), Font = new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold), ForeColor = UiKit.TextPrimary, Margin = new Padding(0, 4, 0, 6) });
			if (!string.IsNullOrWhiteSpace(detail))
				text.Controls.Add(new Label { Text = detail, AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = UiKit.TextSecondary, Margin = new Padding(0, 0, 0, 4) });
			body.Controls.Add(icon, 0, 0);
			body.Controls.Add(text, 1, 0);

			// Buttons in the Windows order, the first one primary.
			var specs = buttonSet switch
			{
				MessageBoxButtons.OKCancel => new[] { ("OK", DialogResult.OK), ("Cancel", DialogResult.Cancel) },
				MessageBoxButtons.YesNo => new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No) },
				MessageBoxButtons.YesNoCancel => new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No), ("Cancel", DialogResult.Cancel) },
				MessageBoxButtons.RetryCancel => new[] { ("Retry", DialogResult.Retry), ("Cancel", DialogResult.Cancel) },
				MessageBoxButtons.AbortRetryIgnore => new[] { ("Abort", DialogResult.Abort), ("Retry", DialogResult.Retry), ("Ignore", DialogResult.Ignore) },
				_ => new[] { ("OK", DialogResult.OK) }
			};
			ButtonTexts = specs.Select(s => s.Item1).ToList();
			var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, BackColor = Color.Transparent, Padding = new Padding(0, 10, 0, 0) };
			var made = new List<Button>();
			for (int i = specs.Length - 1; i >= 0; i--)
			{
				var (label, result) = specs[i];
				var b = i == 0 ? UiKit.PrimaryButton(label, 110) : UiKit.GhostButton(label, 100);
				b.Margin = new Padding(8, 0, 0, 0);
				b.Click += (s, e) => { DialogResult = result; Close(); };
				row.Controls.Add(b);
				made.Insert(0, b);
			}
			int def = defaultButton switch { MessageBoxDefaultButton.Button2 => 1, MessageBoxDefaultButton.Button3 => 2, _ => 0 };
			AcceptButton = made[Math.Min(def, made.Count - 1)];
			var cancel = specs.Select((s, i) => (s, i)).FirstOrDefault(x => x.s.Item2 is DialogResult.Cancel or DialogResult.No);
			CancelButton = specs.Length == 1 ? made[0] : made[cancel.s.Item1 != null ? cancel.i : made.Count - 1];
			Shown += (s, e) => made[Math.Min(def, made.Count - 1)].Focus();

			card.Controls.Add(body);
			card.Controls.Add(cap);
			card.Controls.Add(row);
			body.BringToFront();
			var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = UiKit.Canvas };
			outer.Controls.Add(card);
			Controls.Add(outer);
			ClientSize = new Size(560, 100);
			Load += (s, e) => { ClientSize = new Size(560, Math.Max(190, cap.Height + body.PreferredSize.Height + row.Height + 24 + 36 + 12)); };
		}
	}

	// Drop-in for MessageBox.Show with the same arguments, drawn as AlertForm.
	// The first paragraph of the text is the message, the rest the detail.
	public static class Msg
	{
		public static DialogResult Show(string text) => Show(null, text, "EMV TLV Parser", MessageBoxButtons.OK, MessageBoxIcon.Information);
		public static DialogResult Show(string text, string caption) => Show(null, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
		public static DialogResult Show(string text, string caption, MessageBoxButtons buttons) => Show(null, text, caption, buttons, MessageBoxIcon.Information);
		public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon) => Show(null, text, caption, buttons, icon);
		public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def) => Show(null, text, caption, buttons, icon, def);
		public static DialogResult Show(IWin32Window? owner, string text) => Show(owner, text, "EMV TLV Parser", MessageBoxButtons.OK, MessageBoxIcon.Information);
		public static DialogResult Show(IWin32Window? owner, string text, string caption) => Show(owner, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
		public static DialogResult Show(IWin32Window? owner, string text, string caption, MessageBoxButtons buttons) => Show(owner, text, caption, buttons, MessageBoxIcon.Information);
		public static DialogResult Show(IWin32Window? owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def = MessageBoxDefaultButton.Button1)
		{
			var (message, detail) = Split(text ?? "");
			var kind = icon switch
			{
				MessageBoxIcon.Error => AlertKind.Error,          // also Hand / Stop
				MessageBoxIcon.Warning => AlertKind.Warning,      // also Exclamation
				MessageBoxIcon.Question => AlertKind.Question,
				_ => buttons is MessageBoxButtons.YesNo or MessageBoxButtons.YesNoCancel ? AlertKind.Question : AlertKind.Info
			};
			return AlertForm.Ask(owner, caption ?? "", message, detail, kind, buttons, def);
		}

		public static (string Message, string? Detail) Split(string text)
		{
			string t = text.Replace("\r\n", "\n").Trim();
			int cut = t.IndexOf("\n\n", StringComparison.Ordinal);
			if (cut < 0) return (t, null);
			return (t.Substring(0, cut).Trim(), t.Substring(cut + 2).Trim());
		}
	}
}
