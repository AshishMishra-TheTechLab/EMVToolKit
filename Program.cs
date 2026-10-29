using System.Threading;

namespace TLV_Parser
{
	internal static class Program
	{
		// Per-user mutex — a different Windows user can still run their own copy.
		private const string SingleInstanceMutexName = @"Local\TLV_Parser.SingleInstance";

		[STAThread]
		static void Main()
		{
			using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool acquired);
			if (!acquired)
			{
				ActivateExistingInstance();
				Msg.Show(
					"EMV TLV Parser is already running.\nOnly one instance is allowed at a time.",
					"Already Running",
					MessageBoxButtons.OK,
					MessageBoxIcon.Information);
				return;
			}

			try
			{
				ApplicationConfiguration.Initialize();
				Theme.Load();
				// Any error the screens do not catch is logged and shown in the tool's own
				// dialog; the app stays open instead of falling into the Windows crash dialog.
				Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
				Application.ThreadException += (s, e) => CrashHandler.Report(e.Exception, canContinue: true);
				AppDomain.CurrentDomain.UnhandledException += (s, e) => CrashHandler.Report(e.ExceptionObject as Exception, canContinue: false);
				TaskScheduler.UnobservedTaskException += (s, e) => { CrashHandler.Log(e.Exception); e.SetObserved(); };
				Application.Run(new Form1());
			}
			finally
			{
				mutex.ReleaseMutex();
			}
		}

		// ── Best-effort: bring the already-running window to the foreground ──
		private static void ActivateExistingInstance()
		{
			try
			{
				var current = System.Diagnostics.Process.GetCurrentProcess();
				var peers = System.Diagnostics.Process.GetProcessesByName(current.ProcessName);
				foreach (var p in peers)
				{
					if (p.Id == current.Id) continue;
					var h = p.MainWindowHandle;
					if (h == IntPtr.Zero) continue;
					if (NativeMethods.IsIconic(h)) NativeMethods.ShowWindow(h, NativeMethods.SW_RESTORE);
					NativeMethods.SetForegroundWindow(h);
					break;
				}
			}
			catch { /* non-fatal — the message box is still shown */ }
		}

		private static class NativeMethods
		{
			public const int SW_RESTORE = 9;

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
			public static extern bool SetForegroundWindow(IntPtr hWnd);

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
			public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

			[System.Runtime.InteropServices.DllImport("user32.dll")]
			[return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
			public static extern bool IsIconic(IntPtr hWnd);
		}
	}
}
