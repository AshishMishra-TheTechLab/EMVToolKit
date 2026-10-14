using System.Runtime.InteropServices;
using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The crash: the progress tree gave every trace line its own font, a tree view
// keeps one GDI handle per distinct node font, and a full two-interface read
// ran the process out of GDI handles. These runs must leave the count flat.
[Collection("SchemeFolder")]
public class GdiLeakTests
{
	[DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int flags);
	private static int Gdi() => GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, 0);

	private static void OnSta(Action body)
	{
		Exception? failure = null;
		var t = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
		t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	[Fact]
	public void A_long_two_interface_run_in_the_progress_window_does_not_leak_GDI_handles()
	{
		OnSta(() =>
		{
			Exception? inner = null;
			try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException, false); } catch (InvalidOperationException) { }
			Application.ThreadException += (o, e) => inner ??= e.Exception;
			using var p = new TransactionProgressForm("Reading the card") { StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-3000, -3000), ShowInTaskbar = false };
			p.Show();
			Application.DoEvents();
			int before = Gdi();
			foreach (var iface in new[] { "Contact", "Contactless" })
			{
				p.Step("PASS " + iface);
				for (int step = 0; step < 25; step++)
				{
					p.Step($"STEP {step}");
					for (int line = 0; line < 200; line++) { p.Line($"> READ RECORD SFI {step} record {line}"); p.Line("< 70 9000"); }
				}
				p.Step("PASS RESULT PASS");
			}
			Application.DoEvents();
			Assert.True(inner == null, inner?.ToString());
			int after = Gdi();
			Assert.True(after - before < 150, $"GDI handles grew from {before} to {after}");
			Assert.True(p.LineCount <= 2 * 25 * (TransactionProgressForm.MaxLinesPerStep + 1), $"{p.LineCount} lines kept in the tree");
			p.Done("CARD READ", StageStatus.Pass);
		});
	}

	[Fact]
	public void Shared_fonts_are_reused()
	{
		var a = UiFonts.Get("Segoe UI", 9f);
		Assert.Same(a, UiFonts.Get("Segoe UI", 9f));
		Assert.NotSame(a, UiFonts.Get("Segoe UI", 9f, System.Drawing.FontStyle.Bold));
	}

	[Fact]
	public void An_unhandled_error_is_written_to_the_crash_log()
	{
		string old = CrashHandler.LogPath;
		string path = Path.Combine(Path.GetTempPath(), "tlv_crash_" + Guid.NewGuid().ToString("N") + ".log");
		try
		{
			CrashHandler.LogPath = path;
			CrashHandler.Log(new InvalidOperationException("test failure"));
			Assert.Contains("InvalidOperationException: test failure", File.ReadAllText(path));
		}
		finally { CrashHandler.LogPath = old; if (File.Exists(path)) File.Delete(path); }
	}
}
