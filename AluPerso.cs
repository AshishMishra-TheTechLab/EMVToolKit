namespace TLV_Parser
{
	// An ALU rebuilt as the prepared data (XEMV / XPSE) the certification checks
	// read: FCI as DGI 9102, AIP / AFL as DGI 9104, the card records as SFI
	// DGIs in AFL order, the DIR entry as the PSE, and the ICC master keys as
	// DGI 8000 / 8001. Kept in memory only: it holds the keys in clear.
	public static class AluPerso
	{
		public sealed record Result(string Xemv, List<string> Notes, bool HasKeys, bool HasAfl);

		private static string L(int n) => n < 0x80 ? n.ToString("X2") : n <= 0xFF ? "81" + n.ToString("X2") : "82" + n.ToString("X4");
		private static string D(string dgi, string body) => dgi + L(body.Length / 2) + body;
		private static string T(string tag, string value) => tag + L(value.Length / 2) + value;

		public static Result ToXemv(AluFile alu, AluLayout? layout, KeyProfile? keys)
		{
			var notes = new List<string>();
			var dgis = new List<string>();

			// Internal-area fields a learnt layout names (Map from XEMV… in the ALU Viewer).
			var fields = layout?.Fields.Where(f => f.Offset + f.Length <= alu.Data.Length).ToList() ?? new();
			var internalTags = fields.Where(f => !f.Key && f.Tag.Length is 2 or 4 && HexUtil.IsHex(f.Tag))
				.GroupBy(f => f.Tag.ToUpperInvariant()).ToDictionary(g => g.Key, g => HexUtil.Hex(alu.Data, g.First().Offset, g.First().Length));
			if (layout == null) notes.Add($"No internal-area layout for {alu.AppletId}: AIP, AFL and keys come from the records only. Map from XEMV… in the ALU Viewer names them.");

			if (alu.FciEntries.Count > 0) dgis.Add(D("9102", Ber.Inner6F(alu.FciEntries[0])));

			internalTags.TryGetValue("82", out var aip);
			internalTags.TryGetValue("94", out var afl);
			if (aip != null || afl != null) dgis.Add(D("9104", (aip != null ? T("82", aip) : "") + (afl != null ? T("94", afl) : "")));

			// Records: numbered by the AFL in the order the ALU stores them.
			var all = alu.Records.ToList();
			var live = all.Where(r => !r.Blank).ToList();
			var slots = AflSlots(afl);
			List<AluRecord> recs;
			if (slots.Count > 0 && slots.Count == all.Count) recs = all;
			else
			{
				recs = live;
				if (slots.Count == 0) notes.Add("No AFL (94) known: records numbered SFI 1 record 1, 2, … in the order the ALU holds them.");
				else if (slots.Count != live.Count) notes.Add($"The AFL lists {slots.Count} records, the ALU holds {live.Count}: numbered in order, extra records go to SFI 1.");
			}
			int extra = slots.Count(s => s.Sfi == 1);
			for (int i = 0; i < recs.Count; i++)
			{
				var (sfi, num) = i < slots.Count ? slots[i] : (1, ++extra);
				string body = recs[i].Raw;
				if (body.Length / 2 > 0xFF) body = recs[i].Body;   // the parser's DGI length reads 1 byte or 81 xx
				dgis.Add(D(sfi.ToString("X2") + num.ToString("X2"), body));
			}

			var other = string.Concat(internalTags.Where(kv => kv.Key is not ("82" or "94")).Select(kv => T(kv.Key, kv.Value)));
			if (other.Length > 0) dgis.Add(D("9200", other));

			bool hasKeys = false;
			foreach (var dgi in new[] { "8000", "8001" })
			{
				var parts = fields.Where(f => f.Key && f.Tag.Equals(dgi, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
				if (parts.Count == 0) continue;
				dgis.Add(D(dgi, string.Concat(parts.Select(p => HexUtil.Hex(alu.Data, p.Offset, p.Length)))));
				hasKeys = true;
			}
			if (!hasKeys && keys != null && alu.Pan.Length > 0)
			{
				// No layout for the keys: find the ICC master keys the typed IMKs derive.
				alu.FindKeys(keys);
				if (alu.Keys.Count == 3 && alu.Keys.All(k => k.Found))
				{
					dgis.Add(D("8000", string.Concat(alu.Keys.Select(k => HexUtil.Hex(alu.Data, k.Offset, k.Length)))));
					hasKeys = true;
					notes.Add("ICC master keys found in the internal area from the IMKs typed: used as DGI 8000.");
				}
				else notes.Add($"The ICC master keys the IMKs typed derive were not all found in the ALU ({alu.Keys.Count(k => k.Found)} of 3): key checks will fail or not run.");
			}

			string xemv = "XEMV" + string.Join("~", dgis);
			if (alu.Dir.Length > 0) xemv += "XPSE" + D("0101", T("70", alu.DirHex));
			return new Result(xemv, notes, hasKeys, afl != null);
		}

		// (SFI, record) for every record the AFL lists, in order.
		private static List<(int Sfi, int Number)> AflSlots(string? afl)
		{
			var list = new List<(int, int)>();
			if (afl == null || afl.Length % 8 != 0) return list;
			for (int i = 0; i < afl.Length; i += 8)
			{
				int sfi = Convert.ToInt32(afl.Substring(i, 2), 16) >> 3;
				int first = Convert.ToInt32(afl.Substring(i + 2, 2), 16), last = Convert.ToInt32(afl.Substring(i + 4, 2), 16);
				for (int n = first; n <= last && n > 0; n++) list.Add((sfi, n));
			}
			return list;
		}
	}
}
