using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TLV_Parser
{
	public sealed class CardRecord
	{
		public int Sfi, Number;
		public string Dgi = "";
		public bool Wrapped70;              // record arrived as a 70 template
		public string ContentHex = "";      // inside the 70 template (what SFI 1-10 static data uses)
		public string FullHex = "";         // 70 || len || content (what SFI 11-30 static data uses)
		public List<EmvTlvParser.TlvData> Roots = new();
	}

	public sealed class TagOccurrence
	{
		public string Tag = "", Value = "", Dgi = "", Section = "";
	}

	// ── CARD IMAGE ───────────────────────────────────────────────────────
	// What the prepared data puts on the card, organised the way a terminal
	// sees it: files and records (from the DGI codes), the FCI and GPO data,
	// and every tag with the DGI it came from. Built from the parser output.
	public sealed class CardImage
	{
		public SchemeCatalog? Scheme;
		public string SchemeName => Scheme?.Name ?? "not detected";

		public readonly List<TagOccurrence> Tags = new();
		public readonly HashSet<string> Dgis = new(StringComparer.OrdinalIgnoreCase);
		public readonly SortedDictionary<(int Sfi, int Number), CardRecord> Records = new();

		public bool HasContact, HasContactless, HasPse, HasPpse;

		// ── Convenience accessors (first occurrence) ─────────────────────
		public string? First(string tag) => Tags.FirstOrDefault(t => t.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase))?.Value;
		public IEnumerable<string> All(string tag) => Tags.Where(t => t.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase)).Select(t => t.Value);
		public bool Has(string tag) => Tags.Any(t => t.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase));

		public string? Aid => First("4F") ?? First("84");
		// Contactless profiles (Visa qVSDC / MSD among them) often carry the PAN
		// and expiry only inside track 2 equivalent data (57); the terminal is
		// allowed to take them from there. 5A / 5F24 win when present.
		public string? Pan => First("5A") ?? Track2Pan;
		public string? PanDigits => Pan?.TrimEnd('F', 'f');
		public bool PanFromTrack2 => First("5A") == null && Track2Pan != null;
		public string? Track2Pan { get { string? t = Track2?.ToUpperInvariant(); int d = t?.IndexOf('D') ?? -1; return d > 0 ? t!.Substring(0, d) : null; } }
		public string? Expiry => First("5F24") ?? Track2Expiry;
		public bool ExpiryFromTrack2 => First("5F24") == null && Track2Expiry != null;
		// YYMM from track 2 as YYMMDD with the last day of the month, as a terminal applies it.
		public string? Track2Expiry
		{
			get
			{
				string? t = Track2?.ToUpperInvariant(); int d = t?.IndexOf('D') ?? -1;
				if (t == null || d < 0 || t.Length < d + 5) return null;
				string yymm = t.Substring(d + 1, 4);
				if (!yymm.All(char.IsDigit) || int.Parse(yymm.Substring(2)) is < 1 or > 12) return null;
				return yymm + DateTime.DaysInMonth(2000 + int.Parse(yymm.Substring(0, 2)), int.Parse(yymm.Substring(2))).ToString("00");
			}
		}
		public string? Effective => First("5F25");
		public string? Psn => First("5F34");
		public string? Track2 => First("57");
		public string? Aip => First("82");
		public string? Afl => First("94");

		public IEnumerable<TagOccurrence> Occurrences(string tag) => Tags.Where(t => t.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase));

		// Contactless AFL: a scheme tag marked "afl" in the catalogue (Maal D8,
		// MasterCard D9) or a second 94 in the data.
		public TagOccurrence? ContactlessAflOccurrence
		{
			get
			{
				var clTag = Scheme?.Tags.Values.FirstOrDefault(e => e.Kind == TagKind.Afl && e.Tag != "94");
				if (clTag != null) { var o = Occurrences(clTag.Tag).FirstOrDefault(); if (o != null) return o; }
				return Occurrences("94").Skip(1).FirstOrDefault();
			}
		}
		public string? ContactlessAfl => ContactlessAflOccurrence?.Value;

		// Contactless AIP: the 82 that sits in the same DGI as the contactless
		// AFL (e.g. Maal's BF2E template), else a second 82, else the contact AIP.
		public string? ContactlessAip
		{
			get
			{
				var afl = ContactlessAflOccurrence;
				if (afl == null) return null;
				return Tags.FirstOrDefault(t => t.Tag == "82" && t.Dgi == afl.Dgi)?.Value
					?? Occurrences("82").Skip(1).FirstOrDefault()?.Value ?? Aip;
			}
		}

		// Which interface a tag occurrence belongs to, judged by whether its DGI
		// is a record the interface's AFL reads. Null when neither AFL reads it.
		public string? InterfaceOf(TagOccurrence occ)
		{
			if (AflReads(Afl, occ.Dgi)) return "contact";
			if (AflReads(ContactlessAfl, occ.Dgi)) return "contactless";
			return null;
		}

		private static bool AflReads(string? afl, string dgi)
		{
			if (afl == null || afl.Length % 8 != 0 || dgi.Length != 4 || !HexUtil.IsHex(dgi)) return false;
			int sfi = Convert.ToInt32(dgi.Substring(0, 2), 16), rec = Convert.ToInt32(dgi.Substring(2, 2), 16);
			for (int i = 0; i < afl.Length; i += 8)
			{
				int s = Convert.ToInt32(afl.Substring(i, 2), 16) >> 3;
				int first = Convert.ToInt32(afl.Substring(i + 2, 2), 16), last = Convert.ToInt32(afl.Substring(i + 4, 2), 16);
				if (s == sfi && rec >= first && rec <= last) return true;
			}
			return false;
		}

		// ── Build ────────────────────────────────────────────────────────
		public static CardImage Build(List<EmvTlvParser.TlvData> parsed, SchemeCatalog? scheme)
		{
			var img = new CardImage { Scheme = scheme };
			var byDgi = parsed.GroupBy(t => (t.Section ?? "", t.Dgi ?? ""));

			foreach (var group in byDgi)
			{
				string section = group.Key.Item1.ToUpperInvariant();
				string dgi = group.Key.Item2.ToUpperInvariant();
				img.Dgis.Add(dgi);
				foreach (var root in group) Collect(img, root, dgi, section);

				bool inPse = section == "XPSE", inPpse = section == "PPSE";
				if (inPse) img.HasPse = true;
				if (inPpse) img.HasPpse = true;
				if (inPse || inPpse) continue;

				// SFI records: DGI = SFI(1..30) || record number, in the EMV data
				if (dgi.Length == 4 && HexUtil.IsHex(dgi))
				{
					int sfi = Convert.ToInt32(dgi.Substring(0, 2), 16);
					int rec = Convert.ToInt32(dgi.Substring(2, 2), 16);
					if (sfi >= 1 && sfi <= 30 && rec >= 1)
					{
						img.Records[(sfi, rec)] = MakeRecord(sfi, rec, dgi, group.ToList());
						img.HasContact = true;
					}
				}
			}

			// M/Chip Advance personalises the GPO response as DGI A005 (contact)
			// and B005 (contactless): AIP (2 bytes) || AFL. With no 82 / 94 of
			// its own, the image takes the AIP and AFL from them so the static
			// data to be authenticated (and the ICC certificates) can be built.
			GpoDgi(img, "A005", contactless: false);
			GpoDgi(img, "B005", contactless: true);

			img.HasContactless = img.HasPpse || img.ContactlessAfl != null
				|| img.Dgis.Any(d => d.StartsWith("D01", StringComparison.OrdinalIgnoreCase))   // Maal / VIS contactless
				|| img.Tags.Any(t => t.Tag is "9F66" or "9F6C" or "9F6E");
			return img;
		}

		private static void GpoDgi(CardImage img, string dgi, bool contactless)
		{
			var occ = img.Tags.FirstOrDefault(t => t.Tag == dgi && t.Dgi == dgi);
			if (occ == null) return;
			string v = occ.Value.ToUpperInvariant();
			if (v.Length < 12 || (v.Length - 4) % 8 != 0 || !HexUtil.IsHex(v)) return;
			string afl = v.Substring(4);
			for (int i = 0; i < afl.Length; i += 8)
			{
				int sfi = Convert.ToInt32(afl.Substring(i, 2), 16), first = Convert.ToInt32(afl.Substring(i + 2, 2), 16),
					last = Convert.ToInt32(afl.Substring(i + 4, 2), 16), signed = Convert.ToInt32(afl.Substring(i + 6, 2), 16);
				if ((sfi & 7) != 0 || sfi >> 3 is < 1 or > 30 || first < 1 || last < first || signed > last - first + 1) return;
			}
			if (contactless ? img.ContactlessAfl != null : img.Afl != null) return;
			if (contactless && img.Afl == null) return;              // the contact AFL must come first
			img.Tags.Add(new TagOccurrence { Tag = "82", Value = v.Substring(0, 4), Dgi = dgi, Section = occ.Section });
			img.Tags.Add(new TagOccurrence { Tag = "94", Value = afl, Dgi = dgi, Section = occ.Section });
		}

		private static void Collect(CardImage img, EmvTlvParser.TlvData node, string dgi, string section)
		{
			if (node.Children.Count == 0)
				img.Tags.Add(new TagOccurrence { Tag = node.Tag.ToUpperInvariant(), Value = node.RawValue ?? "", Dgi = dgi, Section = section });
			else
				foreach (var c in node.Children) Collect(img, c, dgi, section);
		}

		private static CardRecord MakeRecord(int sfi, int rec, string dgi, List<EmvTlvParser.TlvData> roots)
		{
			var r = new CardRecord { Sfi = sfi, Number = rec, Dgi = dgi, Roots = roots };
			if (roots.Count == 1 && roots[0].Tag.Equals("70", StringComparison.OrdinalIgnoreCase))
			{
				r.Wrapped70 = true;
				r.ContentHex = roots[0].RawValue ?? "";
			}
			else
			{
				var sb = new StringBuilder();
				foreach (var n in roots) sb.Append(Tlv(n));
				r.ContentHex = sb.ToString();
			}
			r.FullHex = "70" + HexUtil.BerLength(r.ContentHex.Length / 2) + r.ContentHex;
			return r;
		}

		// Re-encodes a node as tag || BER length || value.
		public static string Tlv(EmvTlvParser.TlvData n)
		{
			string v = n.RawValue ?? "";
			return n.Tag.ToUpperInvariant() + HexUtil.BerLength(v.Length / 2) + v;
		}

		// ── Static data to be authenticated (EMV Book 3 §10.3) ───────────
		// Records the AFL marks as signed (SFI 1-10 without the 70 tag and
		// length, SFI 11-30 with them), followed by the tags listed in 9F4A
		// (which must be 82 only, giving the AIP).
		public string StaticDataToBeAuthenticated(string? afl, List<string> notes) =>
			StaticDataToBeAuthenticated(afl, Aip, notes);

		public string StaticDataToBeAuthenticated(string? afl, string? aip, List<string> notes)
		{
			var sb = new StringBuilder();
			if (string.IsNullOrEmpty(afl) || afl.Length % 8 != 0)
			{
				notes.Add("No usable AFL: static data is empty.");
				return "";
			}

			for (int i = 0; i < afl.Length; i += 8)
			{
				int sfi = Convert.ToInt32(afl.Substring(i, 2), 16) >> 3;
				int first = Convert.ToInt32(afl.Substring(i + 2, 2), 16);
				int oda = Convert.ToInt32(afl.Substring(i + 6, 2), 16);
				for (int n = first; n < first + oda; n++)
				{
					if (!Records.TryGetValue((sfi, n), out var rec))
					{
						notes.Add($"AFL marks SFI {sfi} record {n} as signed but the record is not in the data.");
						continue;
					}
					sb.Append(sfi <= 10 ? rec.ContentHex : rec.FullHex);
					notes.Add($"SFI {sfi} record {n} (DGI {rec.Dgi}): {(sfi <= 10 ? rec.ContentHex.Length : rec.FullHex.Length) / 2} bytes");
				}
			}

			string? tagList = First("9F4A");
			if (tagList != null)
			{
				if (tagList.Equals("82", StringComparison.OrdinalIgnoreCase))
				{
					sb.Append(aip ?? "");
					notes.Add($"9F4A = 82: AIP {aip} appended");
				}
				else notes.Add($"9F4A lists {tagList}; EMV allows only 82.");
			}
			return sb.ToString();
		}

		// ── Summary for the tab's card-image panel ───────────────────────
		public IEnumerable<(string Label, string Value)> Summary()
		{
			yield return ("Scheme", SchemeName);
			yield return ("AID", Aid ?? "—");
			yield return ("PAN", PanDigits is { Length: >= 10 } p ? $"{p[..6]} ···· {p[^4..]} · PSN {Psn ?? "—"}" : (PanDigits ?? "—"));
			yield return ("Expiry", Expiry is { Length: 4 } e ? $"{e[..2]}/{e[2..]}" + (Effective is { Length: 4 } f ? $" · effective {f[..2]}/{f[2..]}" : "") : "—");
			var bySfi = Records.Keys.GroupBy(k => k.Sfi).OrderBy(g => g.Key).Select(g => $"SFI {g.Key}: {g.Count()}");
			yield return ("Records", Records.Count == 0 ? "none" : string.Join(" · ", bySfi));
			yield return ("ODA", OdaMethod());
			yield return ("Interfaces", string.Join(" + ", new[] { HasContact ? "contact" : null, HasContactless ? "contactless" : null }.Where(s => s != null)) is { Length: > 0 } s2 ? s2 : "—");
			yield return ("DGIs", Dgis.Count.ToString());
		}

		public string OdaMethod()
		{
			string? aip = Aip;
			if (aip == null || aip.Length < 2) return "—";
			int b1 = Convert.ToInt32(aip.Substring(0, 2), 16);
			var m = new List<string>();
			if ((b1 & 0x40) != 0) m.Add("SDA");
			if ((b1 & 0x20) != 0) m.Add("DDA");
			if ((b1 & 0x01) != 0) m.Add("CDA");
			string ca = First("8F") is { } idx ? $" · CA index {idx}" : "";
			string ipk = First("90") is { } cert ? $" · IPK {cert.Length * 4}-bit" : "";
			return (m.Count == 0 ? "none" : string.Join("/", m)) + ca + ipk;
		}
	}
}
