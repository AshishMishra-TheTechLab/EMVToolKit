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
			Font = UiFonts.Body;

			var (state, glyph, caption) = kind switch
			{
				AlertKind.Error    => (Theme.Status.Fail, Glyph.Fail, "Something went wrong"),
				AlertKind.Warning  => (Theme.Status.Warn, Glyph.Warn, "Please check"),
				AlertKind.Question => (Theme.Status.Info, "\uE897",   "Please confirm"),
				_                  => (Theme.Status.Info, Glyph.Info, "Information")
			};
			// Fallbacks when the Windows glyph font is missing.
			string fallback = kind switch { AlertKind.Error => "✖", AlertKind.Warning => "▲", AlertKind.Question => "?", _ => "i" };

			var card = UiKit.SectionCard(caption, out var cardBody);
			cardBody.Padding = new Padding(Theme.S.Lg, Theme.S.Md, Theme.S.Lg, Theme.S.Md);

			var body = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, BackColor = Color.Transparent, Padding = new Padding(0, Theme.S.Xs, 0, Theme.S.Sm) };
			body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
			body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			var icon = new Panel { Width = 40, Height = 40, Margin = new Padding(0, 2, 0, 0), BackColor = Color.Transparent };
			icon.Paint += (s, e)
				=>
			{
				e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
				using var b = new SolidBrush(Theme.Bg(state));
				e.Graphics.FillEllipse(b, 0, 0, 39, 39);
				bool hasFont = UiFonts.HasIconFont;
				TextRenderer.DrawText(e.Graphics, hasFont ? glyph : fallback,
					hasFont ? UiFonts.Icon(16f) : UiFonts.Subtitle,
					new Rectangle(0, 0, 40, 40), Theme.Bar(state),
					TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
			};
			UiKit.Themed(icon, c => c.Invalidate());
			var text = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, BackColor = Color.Transparent, Margin = new Padding(0), Dock = DockStyle.Fill };
			var headline = new Label { Text = message, AutoSize = true, MaximumSize = new Size(420, 0), Font = UiFonts.Subtitle, ForeColor = UiKit.TextPrimary, Margin = new Padding(0, Theme.S.Xs, 0, Theme.S.Xs + 2) };
			UiKit.Themed(headline, c => c.ForeColor = Theme.P.Ink);
			text.Controls.Add(headline);
			if (!string.IsNullOrWhiteSpace(detail))
			{
				var det = new Label { Text = detail, AutoSize = true, MaximumSize = new Size(420, 0), Font = UiFonts.Body, ForeColor = UiKit.TextSecondary, Margin = new Padding(0, 0, 0, Theme.S.Xs) };
				UiKit.Themed(det, c => c.ForeColor = Theme.P.InkMuted);
				text.Controls.Add(det);
			}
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
			var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, BackColor = Color.Transparent, Padding = new Padding(0, Theme.S.Md, 0, 0) };
			var made = new List<Button>();
			for (int i = specs.Length - 1; i >= 0; i--)
			{
				var (label, result) = specs[i];
				var b = i == 0 ? UiKit.PrimaryButton(label, 110) : UiKit.GhostButton(label, 100);
				b.Margin = new Padding(Theme.S.Sm, 0, 0, 0);
				b.Click += (s, e) => { DialogResult = result; Close(); };
				row.Controls.Add(b);
				made.Insert(0, b);
			}
			int def = defaultButton switch { MessageBoxDefaultButton.Button2 => 1, MessageBoxDefaultButton.Button3 => 2, _ => 0 };
			AcceptButton = made[Math.Min(def, made.Count - 1)];
			var cancel = specs.Select((s, i) => (s, i)).FirstOrDefault(x => x.s.Item2 is DialogResult.Cancel or DialogResult.No);
			CancelButton = specs.Length == 1 ? made[0] : made[cancel.s.Item1 != null ? cancel.i : made.Count - 1];
			Shown += (s, e) => made[Math.Min(def, made.Count - 1)].Focus();

			cardBody.Controls.Add(body);
			cardBody.Controls.Add(row);
			body.BringToFront();
			var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S.Md), BackColor = UiKit.Canvas };
			UiKit.Themed(outer, c => c.BackColor = Theme.P.Canvas);
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);
			outer.Controls.Add(card);
			Controls.Add(outer);
			Theme.ApplyChrome(this);
			ClientSize = new Size(560, 100);
			// 38px card header + body + buttons + the card and outer padding.
			Load += (s, e) => ClientSize = new Size(560, Math.Max(196, 38 + body.PreferredSize.Height + row.Height + Theme.S.Xl + Theme.S.Xxl));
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
