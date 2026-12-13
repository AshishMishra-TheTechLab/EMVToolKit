using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// "Set up issuer…" on the Transaction tab: puts the selected transaction's
	// card on the issuer in one step (card range, card record, key profile,
	// PIN data). The PAN comes from the card read, never typed or shown in full;
	// the PVK and test PIN are typed here and never logged.
	public sealed class IssuerQuickSetupDialog : Form
	{
		private readonly TerminalOutcome _o;
		private readonly TextBox _pvk, _pin, _balance;
		private readonly Label _pvkLabel, _result;

		public IssuerQuickSetupDialog(TerminalOutcome o)
		{
			_o = o;
			var img = o.Txn!.Read.Image!;
			string pan = img.PanDigits!;
			Text = "Set up issuer for this card";
			FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(620, 470); Font = UiFonts.Body; BackColor = Theme.P.Surface; ForeColor = Theme.P.Ink;

			var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18), AutoScroll = true, BackColor = Color.Transparent };
			stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			void Row(Control c) { stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); stack.Controls.Add(c, 0, stack.RowCount++); }

			var keys = KeyProfileStore.Current.ForPan(pan);
			var range = IssuerStore.Current.BinFor(pan);
			Row(UiKit.Hint($"Card {Sensitive.Pan(pan)}{(img.Psn is { } psn ? ", PSN " + psn : "")}, {o.Txn.Read.Label} ({o.Txn.Read.Aid}).\n" +
				$"Card range: {(range != null ? range.Bin + " set up" : pan.Substring(0, 6) + " will be added")}.  Key profile: {(keys != null ? keys.Name + (keys.Pvk.Length == 32 ? ", has a PVK" : ", no PVK") : "will be created with the IMK typed on the terminal")}."));

			_pvkLabel = new Label { AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
			Row(UiKit.FieldLabel("PVK (32 hex, optional): the card's own test PVK. Leave empty and give a test PIN below to have a test PVK generated."));
			_pvk = new TextBox { BorderStyle = BorderStyle.None, UseSystemPasswordChar = true };
			Row(UiKit.InputShell(_pvk)); Row(_pvkLabel);
			KeyFieldCheck.Attach(_pvk, _pvkLabel, optional: true);

			Row(UiKit.FieldLabel("Test PIN (optional, 4 to 12 digits): sets the PVV on file, so this PIN is approved and any other gets 55. Leave empty to check against the PVV in track 2 with the card's own PVK."));
			_pin = new TextBox { BorderStyle = BorderStyle.None, UseSystemPasswordChar = true, MaxLength = 12 };
			Row(UiKit.InputShell(_pin));

			Row(UiKit.FieldLabel("Opening balance (" + TerminalEngine.Money(0, o.Request.Currency).Split(' ')[0] + ")"));
			_balance = new TextBox { BorderStyle = BorderStyle.None, Text = "1000.00" };
			Row(UiKit.InputShell(_balance));

			_result = new Label { AutoSize = true, MaximumSize = new Size(570, 0), Margin = new Padding(0, 10, 0, 0) };
			Row(_result);

			var ok = UiKit.PrimaryButton("Set up", 120); var close = UiKit.GhostButton("Close", 100);
			ok.Click += (s, e) => Apply();
			close.Click += (s, e) => Close();
			CancelButton = close; AcceptButton = ok;
			Row(UiKit.ButtonRow(ok, close));
			Controls.Add(stack);
		}

		private void Apply()
		{
			string pin = _pin.Text.Trim();
			_pin.Text = "";
			long? balance = null;
			if (_balance.Text.Trim().Length > 0)
			{
				if (!decimal.TryParse(_balance.Text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d)) { Show("The balance is a number like 1000.00.", true); return; }
				balance = (long)Math.Round(d * 100);
			}
			try
			{
				var lines = IssuerHost.SetUpFromCard(IssuerStore.Current, KeyProfileStore.Current, _o, _pvk.Text, pin, balance);
				bool failed = lines.Count == 1 && !lines[0].StartsWith("Card range");
				Show(string.Join("\n", lines.Select(l => (failed ? "✘ " : "✔ ") + l)) + (failed ? "" : "\n\nRun the transaction again: the issuer now checks the card, PIN, balance and limits."), failed);
			}
			catch (Exception ex) { Show("Could not save: " + ex.Message, true); }
			_pvk.Text = "";
		}

		private void Show(string text, bool error) { _result.Text = text; _result.ForeColor = Theme.Fg(error ? Theme.Status.Fail : Theme.Status.Pass); }
	}
}
