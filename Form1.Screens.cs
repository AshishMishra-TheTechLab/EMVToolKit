using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	public partial class Form1
	{
		private SchemesScreen? schemesCtrl;
		private IssuerKeysScreen? keysCtrl;
		private CaKeysScreen? caKeysCtrl;
		private GlossaryScreen? glossaryCtrl;
		private StatusWordsScreen? swCtrl;

		// Screens added after the original seven: the settings the user maintains
		// (schemes, issuer keys, CA keys) and the glossary.
		private void AddExtraScreens()
		{
			TabPage Page(Control c, string title) { var p = new TabPage(title) { BackColor = Canvas, Padding = new Padding(8), UseVisualStyleBackColor = true }; p.Controls.Add(c); return p; }
			schemesCtrl = new SchemesScreen();
			keysCtrl = new IssuerKeysScreen();
			caKeysCtrl = new CaKeysScreen();
			glossaryCtrl = new GlossaryScreen();
			RegisterScreen(Page(schemesCtrl, "Schemes"), "Settings", "Schemes", "Schemes, their AIDs and the data elements their test cases check. Add your own (closed loop, domestic) or adjust a shipped one.", Keys.Control | Keys.D8);
			RegisterScreen(Page(keysCtrl, "Issuer Keys"), "Settings", "Issuer Keys", "Key profiles (IMK-AC, IMK-SMI, IMK-SMC, KMC, CVK) per scheme and BIN, picked by the Card Reader from the card's PAN.", Keys.Control | Keys.D9);
			RegisterScreen(Page(caKeysCtrl, "CA Keys"), "Settings", "CA Keys", "The scheme CA public keys used to verify certificates, DDA and CDA. Add the test keys of your schemes.", Keys.Control | Keys.D0);
			swCtrl = new StatusWordsScreen();
			RegisterScreen(Page(swCtrl, "Status Words"), "Help", "Status Words", "Type a card response status word (for example 6988) to see its meaning, the commands that return it, the likely cause and what to do.", Keys.F2);
			RegisterScreen(Page(glossaryCtrl, "Glossary"), "Help", "Glossary", "The abbreviations used in the tool and its reports.", Keys.F1);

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
