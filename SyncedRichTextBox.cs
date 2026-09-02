using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TLV_Parser
{
	/// <summary>
	/// RichTextBox that mirrors all scroll input (wheel, scrollbar, keyboard)
	/// to a paired SyncedRichTextBox without any event-loop hangups.
	/// </summary>
	public class SyncedRichTextBox : RichTextBox
	{
		public SyncedRichTextBox Peer { get; set; }

		private bool _isSyncing = false;

		private const int WM_VSCROLL = 0x0115;
		private const int WM_HSCROLL = 0x0114;
		private const int WM_MOUSEWHEEL = 0x020A;
		private const int WM_KEYDOWN = 0x0100;

		// Keys that cause scrolling
		private static readonly int[] ScrollKeys =
		{
			(int)Keys.Up,    (int)Keys.Down,
			(int)Keys.Left,  (int)Keys.Right,
			(int)Keys.PageUp,(int)Keys.PageDown,
			(int)Keys.Home,  (int)Keys.End
		};

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

		private const int EM_GETSCROLLPOS = 0x04DD;
		private const int EM_SETSCROLLPOS = 0x04DE;

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref System.Drawing.Point lParam);

		protected override void WndProc(ref Message m)
		{
			base.WndProc(ref m);   // process normally first

			if (_isSyncing || Peer == null || Peer.IsDisposed) return;

			bool shouldSync = false;

			switch (m.Msg)
			{
				case WM_VSCROLL:
				case WM_HSCROLL:
				case WM_MOUSEWHEEL:
					shouldSync = true;
					break;

				case WM_KEYDOWN:
					int key = (int)m.WParam;
					if (Array.IndexOf(ScrollKeys, key) >= 0)
						shouldSync = true;
					break;
			}

			if (shouldSync)
				SyncPeer();
		}

		private void SyncPeer()
		{
			if (_isSyncing || Peer == null) return;

			var pos = new System.Drawing.Point();
			SendMessage(this.Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref pos);

			Peer._isSyncing = true;
			try
			{
				SendMessage(Peer.Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref pos);
				Peer.Invalidate();
			}
			finally
			{
				Peer._isSyncing = false;
			}
		}
	}
}
