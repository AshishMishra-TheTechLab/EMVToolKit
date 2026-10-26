using System.Text.Json;
using System.Text.Json.Serialization;

namespace TLV_Parser
{
	// The layout of an applet's internal area in an ALU's data record: which
	// offset holds which data element. Learnt by matching an ALU against the
	// XEMV / TLV data it was personalised from (or a card read), saved per
	// applet (the DIR's DF14 version string, e.g. "vsdc_6.1.2") and applied to
	// every later ALU of that applet.
	public sealed class AluLayout
	{
		[JsonPropertyName("applet")] public string Applet { get; set; } = "";
		[JsonPropertyName("learnt")] public string Learnt { get; set; } = "";
		[JsonPropertyName("fields")] public List<AluField> Fields { get; set; } = new();

		public static string Directory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TLV_Parser", "alu-layouts");

		private static string PathFor(string applet) =>
			Path.Combine(Directory, string.Concat(applet.Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_')) + ".json");

		public static AluLayout? Load(string applet)
		{
			if (applet.Length == 0) return null;
			try { string p = PathFor(applet); return File.Exists(p) ? JsonSerializer.Deserialize<AluLayout>(File.ReadAllText(p)) : null; }
			catch { return null; }
		}

		public void Save()
		{
			System.IO.Directory.CreateDirectory(Directory);
			File.WriteAllText(PathFor(Applet), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
		}
	}

	public sealed class AluField
	{
		[JsonPropertyName("offset")] public int Offset { get; set; }
		[JsonPropertyName("length")] public int Length { get; set; }
		[JsonPropertyName("tag")] public string Tag { get; set; } = "";
		[JsonPropertyName("name")] public string Name { get; set; } = "";
		[JsonPropertyName("key")] public bool Key { get; set; }   // secret key material: shown by KCV only
	}

	public static class AluMapper
	{
		// Every value of the personalisation data that occurs exactly once in the
		// ALU's internal area becomes a field. Values shorter than 2 bytes, or of
		// one repeated byte (00 00, FF FF), say nothing and are skipped; a value
		// found at several places is ambiguous and skipped. Key DGIs (8000, 8001,
		// 8201-8205, A0xx, B0xx) are searched 16 bytes at a time and kept as keys.
		public static AluLayout Learn(AluFile alu, string persoText, string applet)
		{
			var parser = new EmvTlvParser();
			var nodes = parser.ParseEmvData(new string(persoText.Where(c => !char.IsWhiteSpace(c)).ToArray()));
			var areas = alu.InternalAreas().ToList();
			string data = HexUtil.Hex(alu.Data);
			var layout = new AluLayout { Applet = applet, Learnt = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
			var taken = new HashSet<int>();

			void Add(string tag, string name, string value, bool key)
			{
				if (value.Length < 4) return;
				if (Enumerable.Range(0, value.Length / 2).Select(i => value.Substring(i * 2, 2)).Distinct().Count() == 1) return;   // 0000, FFFF: says nothing
				var at = Occurrences(data, value).Where(o => areas.Any(a => o >= a.Start && o + value.Length / 2 <= a.Start + a.Length)).ToList();
				if (at.Count != 1 || taken.Contains(at[0])) return;
				taken.Add(at[0]);
				layout.Fields.Add(new AluField { Offset = at[0], Length = value.Length / 2, Tag = tag, Name = name, Key = key });
			}

			void Walk(IEnumerable<EmvTlvParser.TlvData> list)
			{
				foreach (var n in list)
				{
					if (n.Children.Count > 0) { Walk(n.Children); continue; }
					string v = (n.RawValue ?? "").ToUpperInvariant();
					bool keyDgi = IsKeyDgi(n.Dgi) && (n.Tag == n.Dgi || n.NotTlv || parser.SpecialDGIs.Contains(n.Dgi));
					if (keyDgi)
					{
						for (int i = 0; i + 32 <= v.Length; i += 32) Add(n.Dgi, $"DGI {n.Dgi} key {i / 32 + 1}", v.Substring(i, 32), key: true);
						continue;
					}
					if (HexUtil.IsHex(v)) Add(n.Tag, parser.GetTagName(n.Tag), v, key: false);
				}
			}
			Walk(nodes);
			layout.Fields = layout.Fields.OrderBy(f => f.Offset).ToList();
			return layout;
		}

		public static bool IsKeyDgi(string? dgi) =>
			dgi is { Length: 4 } d && (d.StartsWith("80") || d.StartsWith("82") || d.StartsWith("A0") || d.StartsWith("B0"));

		private static IEnumerable<int> Occurrences(string data, string needle)
		{
			for (int i = data.IndexOf(needle, StringComparison.OrdinalIgnoreCase); i >= 0; i = data.IndexOf(needle, i + 1, StringComparison.OrdinalIgnoreCase))
				if (i % 2 == 0) yield return i / 2;
		}
	}
}
