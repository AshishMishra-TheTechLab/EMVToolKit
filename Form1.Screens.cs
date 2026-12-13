using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	public partial class Form1
	{
		private SchemesScreen? schemesCtrl;
		private IssuerKeysScreen? keysCtrl;
		private IssuerSetupScreen? issuerCtrl;
		private CaKeysScreen? caKeysCtrl;
		private GlossaryScreen? glossaryCtrl;
		private StatusWordsScreen? swCtrl;
		private AluScreen? aluCtrl;
		private ProfileCompareScreen? profileCtrl;
		private TransactionScreen? txnCtrl;

		// Screens added after the original seven: the settings the user maintains
		// (schemes, issuer keys, CA keys) and the glossary.
		private void AddExtraScreens()
		{
			TabPage Page(Control c, string title)
			{
				var p = new TabPage(title) { BackColor = Canvas, Padding = new Padding(0), UseVisualStyleBackColor = false };
				p.Controls.Add(c);
				UiKit.Themed(p, x => x.BackColor = Theme.P.Canvas);
				return p;
			}
			aluCtrl = new AluScreen();
			RegisterScreen(Page(aluCtrl, "ALU Viewer"), "Data", "ALU Viewer", "Open a MULTOS ALU file and see its records, FCI and directory entry as a tree. PAN, track data and names are masked; keys show only their KCV.", Keys.Control | Keys.Shift | Keys.A, Glyph.Alu);
			profileCtrl = new ProfileCompareScreen();
			RegisterScreen(Page(profileCtrl, "Profile Compare"), "Data", "Profile Compare", "Compare XEMV / TLV data or an ALU with a card profile: a Visa VPA Technical Report or a scheme profile specification (PDF). PAN and track data are masked.", Keys.Control | Keys.Shift | Keys.P, Glyph.Profile);
			txnCtrl = new TransactionScreen();
			RegisterScreen(Page(txnCtrl, "Transaction"), "Card", "Transaction", "Run a card transaction like a POS terminal: key in the amount, insert or tap the card on the reader, enter the PIN if asked, and get the result and receipt. Test cards and test keys only.", Keys.Control | Keys.Shift | Keys.X, Glyph.Transaction);
			schemesCtrl = new SchemesScreen();
			keysCtrl = new IssuerKeysScreen();
			caKeysCtrl = new CaKeysScreen();
			glossaryCtrl = new GlossaryScreen();
			RegisterScreen(Page(schemesCtrl, "Schemes"), "Settings", "Schemes", "Schemes, their AIDs and the data elements their test cases check. Add your own (closed loop, domestic) or adjust a shipped one.", Keys.Control | Keys.D8, Glyph.Schemes);
			RegisterScreen(Page(keysCtrl, "Issuer Keys"), "Settings", "Issuer Keys", "Key profiles (IMK-AC, IMK-SMI, IMK-SMC, KMC, CVK) per scheme and BIN, picked by the Card Reader from the card's PAN.", Keys.Control | Keys.D9, Glyph.IssuerKeys);
			issuerCtrl = new IssuerSetupScreen();
			RegisterScreen(Page(issuerCtrl, "Issuer Setup"), "Settings", "Issuer Setup", "The issuer behind the Transaction tab's test host: card ranges, test card records (status, PIN data, balance, limits, scripts) and the host log.", Keys.Control | Keys.Shift | Keys.I, Glyph.Issuer);
			RegisterScreen(Page(caKeysCtrl, "CA Keys"), "Settings", "CA Keys", "The scheme CA public keys used to verify certificates, DDA and CDA. Add the test keys of your schemes.", Keys.Control | Keys.D0, Glyph.CaKeys);
			swCtrl = new StatusWordsScreen();
			RegisterScreen(Page(swCtrl, "Status Words"), "Help", "Status Words", "Type a card response status word (for example 6988) to see its meaning, the commands that return it, the likely cause and what to do.", Keys.F2, Glyph.StatusWords);
			RegisterScreen(Page(glossaryCtrl, "Glossary"), "Help", "Glossary", "The abbreviations used in the tool and its reports.", Keys.F1, Glyph.Glossary);

			// A scheme saved on the Schemes screen reaches every screen at once.
			Action onReload = () =>
			{
				if (keysCtrl is { IsDisposed: false }) keysCtrl.TagCatalogChanged();
				if (caKeysCtrl is { IsDisposed: false }) caKeysCtrl.Rebuild();
			};
			TagCatalog.Reloaded += onReload;
			Disposed += (s, e) => TagCatalog.Reloaded -= onReload;
		}
	}
}
