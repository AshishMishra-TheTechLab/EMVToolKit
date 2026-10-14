using System.Collections.Concurrent;
using System.Drawing;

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
	}
}
