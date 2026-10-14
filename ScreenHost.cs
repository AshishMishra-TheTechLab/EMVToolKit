using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// The screens of the main window, without a tab strip: the pages stay in a
	// TabControl (so each screen keeps its state and its controls) but the
	// header row is removed, and the Screens menu chooses the page.
	public sealed class ScreenHost : TabControl
	{
		private const int TCM_ADJUSTRECT = 0x1328;

		public ScreenHost()
		{
			Appearance = TabAppearance.FlatButtons;
			ItemSize = new Size(0, 1);
			SizeMode = TabSizeMode.Fixed;
		}

		// The tab control asks how much room the header needs; answering for it
		// makes the page fill the whole control, with no header and no border.
		protected override void WndProc(ref Message m)
		{
			if (m.Msg == TCM_ADJUSTRECT && !DesignMode) { m.Result = (IntPtr)1; return; }
			base.WndProc(ref m);
		}
	}

	// One entry of the Screens menu.
	public sealed class ScreenInfo
	{
		public TabPage Page = null!;
		public string Group = "", Title = "", Description = "";
		public Keys Shortcut;
		public ToolStripMenuItem? MenuItem;
	}
}
