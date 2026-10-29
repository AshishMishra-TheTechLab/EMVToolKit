namespace TLV_Parser
{
	// A tag found in the card data, with where it was found.
	public sealed record CardTag(string Tag, string Value, string Location, string Parent, string Dgi);

	public enum CompareVerdict { Match, Mismatch, Missing, Present, NotPresent, Extra }

	public sealed class CompareRow
	{
		public string Tag = "", Name = "", Location = "", Expected = "", Actual = "";
		public CompareVerdict Verdict;
		public bool Mandatory;
		public string VerdictText => Verdict switch
		{
			CompareVerdict.NotPresent => "Not present",
			CompareVerdict.Present => "Present",
			_ => Verdict.ToString()
		};
	}

	public static class ProfileComparer
	{
		// Tags of XEMV / TLV personalisation data, each with its DGI.
		public static List<CardTag> FromXemv(string text, EmvTlvParser parser)
		{
			var list = new List<CardTag>();
			var nodes = parser.ParseEmvData(new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray()));
			void Walk(IEnumerable<EmvTlvParser.TlvData> items, string parent)
			{
				foreach (var n in items)
				{
					if (n.NotTlv || n.Tag == null) continue;
					if (n.Tag == n.Dgi && parser.SpecialDGIs.Contains(n.Dgi)) continue;   // a raw block, not a tag
					string section = string.IsNullOrEmpty(n.Section) || n.Section == "XEMV" ? "" : n.Section + " ";
					list.Add(new CardTag(n.Tag.ToUpperInvariant(), (n.RawValue ?? "").ToUpperInvariant(), $"{section}DGI {n.Dgi}", parent, n.Dgi ?? ""));
					if (n.Children.Count > 0) Walk(n.Children, n.Tag.ToUpperInvariant());
				}
			}
			Walk(nodes, "");
			return list;
		}

		// Tags of an ALU: card records, the DIR entry, the SELECT responses and
		// the internal-area fields a saved layout names (keys left out).
		public static List<CardTag> FromAlu(AluFile alu, AluLayout? layout)
		{
			var list = new List<CardTag>();
			void Walk(string hex, string location, string parent)
			{
				foreach (var (tag, value) in Ber.Walk(hex))
				{
					list.Add(new CardTag(tag, value.ToUpperInvariant(), location, parent, ""));
					if ((Convert.ToInt32(tag.Substring(0, 2), 16) & 0x20) != 0) Walk(value, location, tag);
				}
			}
			foreach (var r in alu.Records.Where(r => !r.Blank)) Walk(r.Body, $"Record {r.Number}", "70");
			Walk(alu.DirHex, "DIR", "");
			for (int i = 0; i < alu.FciEntries.Count; i++) Walk(alu.FciEntries[i], $"FCI {i + 1}", "");
			foreach (var f in layout?.Fields.Where(f => !f.Key && f.Offset + f.Length <= alu.Data.Length) ?? Enumerable.Empty<AluField>())
				list.Add(new CardTag(f.Tag.ToUpperInvariant(), HexUtil.Hex(alu.Data, f.Offset, f.Length), $"Internal 0x{f.Offset:X4}", "", ""));
			return list;
		}

		private static bool Constructed(string tag) => tag.Length >= 2 && (Convert.ToInt32(tag.Substring(0, 2), 16) & 0x20) != 0;

		// One row per profile entry, then one per card tag the profile does not name.
		// Values shown for PAN and track data are masked.
		public static List<CompareRow> Compare(CardProfile profile, IReadOnlyList<CardTag> card)
		{
			var rows = new List<CompareRow>();
			foreach (var e in profile.Entries)
			{
				var found = card.Where(c => c.Tag == e.Tag).ToList();
				if (e.ParentHint.Length > 0 && found.Any(c => c.Parent == e.ParentHint)) found = found.Where(c => c.Parent == e.ParentHint).ToList();
				if (e.DgiHint.Length > 0 && found.Any(c => c.Dgi == e.DgiHint)) found = found.Where(c => c.Dgi == e.DgiHint).ToList();
				var row = new CompareRow
				{
					Tag = e.Tag,
					Name = e.Category.Length > 0 ? $"{e.Name} ({e.Category})" : e.Name,
					Expected = e.Expected.Length > 0 ? e.Expected : e.ExpectedText,
					Mandatory = e.Mandatory
				};
				var hit = e.Expected.Length > 0 ? found.FirstOrDefault(c => c.Value == e.Expected) : null;
				if (found.Count == 0)
					row.Verdict = e.Mandatory ? CompareVerdict.Missing : CompareVerdict.NotPresent;
				else if (hit != null)
				{
					row.Verdict = CompareVerdict.Match;
					row.Location = hit.Location;
					row.Actual = Sensitive.Value(hit.Tag, hit.Value);
				}
				else
				{
					row.Verdict = e.Expected.Length > 0 ? CompareVerdict.Mismatch : CompareVerdict.Present;
					var distinct = found.GroupBy(c => c.Value).ToList();
					row.Location = string.Join(", ", found.Select(c => c.Location).Distinct());
					row.Actual = string.Join(" | ", distinct.Select(g => Sensitive.Value(e.Tag, g.Key)));
				}
				rows.Add(row);
			}
			var named = new HashSet<string>(profile.Entries.Select(e => e.Tag));
			foreach (var c in card.Where(c => !named.Contains(c.Tag) && !Constructed(c.Tag)))
				rows.Add(new CompareRow { Tag = c.Tag, Location = c.Location, Actual = Sensitive.Value(c.Tag, c.Value), Verdict = CompareVerdict.Extra });
			return rows;
		}
	}
}
