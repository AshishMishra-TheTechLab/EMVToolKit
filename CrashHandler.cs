namespace TLV_Parser
{
	// Unhandled errors: written to %LOCALAPPDATA%\TLV_Parser\crash.log, then shown
	// in the tool's alert. If even the dialog cannot be drawn (for example when
	// Windows has run out of handles) the log still has the error.
	public static class CrashHandler
	{
		public static string LogPath { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TLV_Parser", "crash.log");
		private static bool _showing;

		public static void Log(Exception? ex)
		{
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
				File.AppendAllText(LogPath, $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} ====" + Environment.NewLine + ex + Environment.NewLine + Environment.NewLine);
			}
			catch { }
		}

		public static void Report(Exception? ex, bool canContinue)
		{
			Log(ex);
			if (_showing) return;
			_showing = true;
			try
			{
				AlertForm.Show(null, "EMV TLV Parser",
					canContinue ? "Something went wrong, but you can carry on." : "Something went wrong and the tool has to close.",
					$"{ex?.GetType().Name}: {ex?.Message}" + Environment.NewLine + Environment.NewLine + $"The details are in {LogPath}.");
			}
			catch { }
			finally { _showing = false; }
		}
	}
}
