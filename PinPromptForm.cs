using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// Asked during Run Transaction when the card's CVM list selects an offline
	// PIN and none was typed in the selection box. The PIN is masked, never
	// logged and never reported; Skip continues with "PIN not entered".
	public sealed class PinPromptForm : Form
	{
		private readonly TextBox _pin;
		private readonly Label _problem;
		public string Pin { get; private set; } = "";

		public PinPromptForm(string message)
		{
			Text = "Offline PIN";
			FormBorderStyle = FormBorderStyle.FixedDialog;
			MaximizeBox = MinimizeBox = false;
			ShowInTaskbar = false;
			StartPosition = FormStartPosition.CenterParent;
			TopMost = true;
			ClientSize = new Size(460, 250);
			BackColor = UiKit.Canvas;
			Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);

			var card = UiKit.SectionCard("Enter the card's PIN", out var body);
			body.Padding = new Padding(Theme.S.Lg, Theme.S.Sm, Theme.S.Lg, Theme.S.Md);
			var text = new Label { Dock = DockStyle.Top, Height = 64, Text = message, ForeColor = UiKit.TextSecondary };
			_pin = UiKit.Field("4 to 12 digits", 12);
			_pin.PasswordChar = '•';
			_pin.Font = UiFonts.MonoLarge;
			_pin.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
			var shell = UiKit.InputShell(_pin, 44);
			shell.Dock = DockStyle.Top;
			_problem = new Label { Dock = DockStyle.Top, Height = 22, ForeColor = Theme.Fg(Theme.Status.Fail), Text = "" };

			var ok = UiKit.PrimaryButton("Verify PIN", 130);
			ok.Click += (s, e) => Accept();
			var skip = UiKit.GhostButton("Skip", 100);
			skip.Click += (s, e) => { Pin = ""; DialogResult = DialogResult.Cancel; Close(); };
			var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, BackColor = Color.Transparent };
			buttons.Controls.Add(ok); buttons.Controls.Add(skip);

			body.Controls.Add(_problem);
			body.Controls.Add(shell);
			body.Controls.Add(text);
			body.Controls.Add(buttons);
			var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S.Md), BackColor = UiKit.Canvas };
			outer.Controls.Add(card);
			Controls.Add(outer);
			AcceptButton = ok; CancelButton = skip;
			Shown += (s, e) => _pin.Focus();
		}

		// Tests and the harness: type and accept without showing.
		public bool Accept(string pin) { _pin.Text = pin; return Accept(); }

		private bool Accept()
		{
			string p = new string(_pin.Text.Where(char.IsDigit).ToArray());
			if (p.Length is < 4 or > 12) { _problem.Text = "The PIN is 4 to 12 digits."; return false; }
			Pin = p;
			DialogResult = DialogResult.OK;
			Close();
			return true;
		}

		// The question the transaction asks: which PIN method, and the tries left.
		public static string Message(bool enciphered, string? tryCounter) =>
			$"The card's CVM list asks for {(enciphered ? "an enciphered" : "a plaintext")} offline PIN." +
			(tryCounter is { Length: 2 } ptc ? $" PIN tries left: {Convert.ToInt32(ptc, 16)}." : "") +
			" A wrong PIN uses up a try. Skip to continue without one (PIN not entered).";
	}
}
