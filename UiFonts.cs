using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;

namespace TLV_Parser
{
	// Shared fonts for code that runs often (paint handlers, tree nodes, list
	// rows). A new Font per call holds a GDI handle until it is collected; a
	// tree view keeps one handle per distinct node font. Thousands of them
	// exhaust the process's GDI handles and Windows then fails even to draw
	// its error dialog. One cached instance per family, size and style avoids it.
	public static class UiFonts
	{
		private static readonly ConcurrentDictionary<(string, float, FontStyle), Font> _cache = new();
		public static Font Get(string family, float size, FontStyle style = FontStyle.Regular) => _cache.GetOrAdd((family, size, style), k => new Font(k.Item1, k.Item2, k.Item3));
		public static int Count => _cache.Count;

		// ── Families ─────────────────────────────────────────────────────
		private const string Sans = "Segoe UI";
		private const string SansSemi = "Segoe UI Semibold";

		// Cascadia ships with Windows Terminal and VS; it has a slashed zero and
		// clearer hex than Consolas. Fall back when it is not installed.
		private static readonly string MonoFamily = FirstInstalled("Cascadia Mono", "Cascadia Code", "Consolas", "Courier New");

		private static string FirstInstalled(params string[] candidates)
		{
			try
			{
				using var installed = new InstalledFontCollection();
				var names = installed.Families.Select(f => f.Name).ToHashSet(System.StringComparer.OrdinalIgnoreCase);
				foreach (var c in candidates) if (names.Contains(c)) return c;
			}
			catch { /* fall through */ }
			return candidates[^1];
		}

		// ── Named roles ──────────────────────────────────────────────────
		// Every size in the app comes from here, so density can be retuned in
		// one place.
		public static Font Display     => Get(SansSemi, 18f, FontStyle.Bold);
		public static Font Title       => Get(SansSemi, 13f, FontStyle.Bold);
		public static Font Subtitle    => Get(SansSemi, 11f, FontStyle.Bold);
		public static Font Caption     => Get(SansSemi, 8.5f, FontStyle.Bold);
		public static Font Body        => Get(Sans, 9.5f);
		public static Font BodyStrong  => Get(SansSemi, 9.5f, FontStyle.Bold);
		public static Font Micro       => Get(Sans, 8.5f);
		public static Font MicroStrong => Get(SansSemi, 8.5f, FontStyle.Bold);
		public static Font Numeric     => Get(SansSemi, 22f, FontStyle.Bold);

		public static Font Mono       => Get(MonoFamily, 9.5f);
		public static Font MonoStrong => Get(MonoFamily, 9.5f, FontStyle.Bold);
		public static Font MonoLarge  => Get(MonoFamily, 13f);
		public static Font MonoHuge   => Get(MonoFamily, 20f, FontStyle.Bold);

		// Segoe Fluent Icons (Win11) with the Win10 glyph font as fallback.
		private static readonly string IconFamily = FirstInstalled("Segoe Fluent Icons", "Segoe MDL2 Assets", Sans);
		public static Font Icon(float size) => Get(IconFamily, size);
		public static bool HasIconFont => !IconFamily.Equals(Sans, System.StringComparison.OrdinalIgnoreCase);
	}
}
