using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace TLV_Parser
{
	// One data element a card profile asks for.
	public sealed class ProfileEntry
	{
		public string Tag = "", Name = "", Category = "", Presence = "", Format = "";
		public string Expected = "";       // hex; empty when the spec leaves it to the issuer
		public string ExpectedText = "";   // as printed in the spec
		public string DgiHint = "";        // VPA "82 (9115)": the DGI the value belongs to
		public string ParentHint = "";     // VPA "DF21 in BF56": the template holding it
		public bool Mandatory => Presence.StartsWith("M", StringComparison.OrdinalIgnoreCase);
	}

	public sealed class CardProfile
	{
		public string Name = "", Number = "", BasedOn = "";
		public bool AddsApplication;
		public List<ProfileEntry> Entries = new();
		public override string ToString() => $"{Name}  ({Entries.Count} tags)";
	}

	// A card profile specification: a Visa VPA Technical Report (HTML) or a
	// scheme profile specification (PDF) with "Name Tag Length Format M/O/C
	// Recommended Values" tables, one or more profiles per document.
	public sealed class ProfileSpec
	{
		public string Title = "", Source = "";
		public List<CardProfile> Profiles = new();

		public static ProfileSpec Load(string path)
		{
			var spec = Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
				? ParsePdf(path)
				: ParseVpaHtml(File.ReadAllText(path));
			spec.Source = Path.GetFileName(path);
			if (spec.Title.Length == 0) spec.Title = Path.GetFileNameWithoutExtension(path);
			spec.Profiles.RemoveAll(p => p.Entries.Count == 0);
			if (spec.Profiles.Count == 0)
				throw new FormatException("No tag table was found. For a VPA, open its Technical Report (the Business Report lists features, not tags).");
			return spec;
		}

		private static bool IsHex(string s) => s.Length > 0 && s.Length % 2 == 0 && s.All(Uri.IsHexDigit);
		private static string Ascii(string s) => string.Concat(Encoding.ASCII.GetBytes(s).Select(b => b.ToString("X2")));

		// ── Visa VPA Technical Report ────────────────────────────────────
		// Data Element | Tag | Category | Length | Best Practice Warning | Value;
		// the value cell starts with the hex, then its bits and decoding.
		public static ProfileSpec ParseVpaHtml(string html)
		{
			const RegexOptions O = RegexOptions.Singleline | RegexOptions.IgnoreCase;
			static string Clean(string s) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]+>", " ")), @"\s+", " ").Trim();

			var spec = new ProfileSpec { Title = Clean(Regex.Match(html, @"<th[^>]*>\s*(Technical Report[^<]*)</th>", O).Groups[1].Value) };
			string id = Clean(Regex.Match(html, @"Profile Identifier\s*</td>\s*<td[^>]*>(.*?)</td>", O).Groups[1].Value);
			var profile = new CardProfile { Name = id.Length > 0 ? $"VPA {id}" : "VPA profile" };
			foreach (Match row in Regex.Matches(html, @"<tr[^>]*>(.*?)</tr>", O))
			{
				var cells = Regex.Matches(row.Groups[1].Value, @"<td[^>]*>(.*?)</td>", O).Select(m => m.Groups[1].Value).ToList();
				if (cells.Count != 6) continue;
				var tag = Regex.Match(Clean(cells[1]), @"^([0-9A-F]{2,6})(?:\s*\(([0-9A-F]{4})\))?(?:\s+in\s+([0-9A-F]{2,6}))?$", RegexOptions.IgnoreCase);
				if (!tag.Success) continue;
				string cell = cells[5];
				int br = cell.IndexOf("<br", StringComparison.OrdinalIgnoreCase);
				string printed = Clean(br >= 0 ? cell.Substring(0, br) : cell);
				string hex = printed.Replace(" ", "").ToUpperInvariant();
				profile.Entries.Add(new ProfileEntry
				{
					Tag = tag.Groups[1].Value.ToUpperInvariant(), DgiHint = tag.Groups[2].Value.ToUpperInvariant(), ParentHint = tag.Groups[3].Value.ToUpperInvariant(),
					Name = Clean(cells[0]), Category = Clean(cells[2]), Presence = "M",
					Expected = IsHex(hex) ? hex : "", ExpectedText = printed
				});
			}
			spec.Profiles.Add(profile);
			return spec;
		}

		// ── Profile specification PDF ────────────────────────────────────
		// Tables are read by word position: the header row gives the column
		// edges, a word in the Tag column starts a row, and the row runs until
		// the next one. Tables continue across pages under the last header.
		public static ProfileSpec ParsePdf(string path)
		{
			using var doc = PdfDocument.Open(path);
			var spec = new ProfileSpec { Title = doc.Information.Title ?? "" };
			CardProfile? profile = null;
			Columns? cols = null;
			bool inTable = false, wantComments = false;
			ProfileEntry? entry = null;
			var value = new List<string>();

			void Finish()
			{
				if (entry == null || profile == null) { entry = null; return; }
				string printed = string.Join(" ", value).Trim();
				string hex = printed.Replace(" ", "").ToUpperInvariant();
				var quoted = Regex.Matches(printed, @"[‘'’]([0-9A-Fa-f ]+)(?:[’'‘]|$)").Select(m => m.Groups[1].Value.Replace(" ", "").ToUpperInvariant()).ToList();
				entry.Presence = entry.Presence.Replace('\u0421', 'C');
				if (IsHex(hex)) entry.Expected = hex;
				else if (quoted.Count > 0 && quoted.All(IsHex)) entry.Expected = string.Concat(quoted);
				else if (entry.Format.StartsWith("a", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(printed, "^[A-Za-z0-9]+$") && !printed.Contains("Issuer", StringComparison.OrdinalIgnoreCase))
					entry.Expected = Ascii(printed);
				entry.ExpectedText = printed;
				entry.Name = entry.Name.Trim();
				profile.Entries.Add(entry);
				entry = null;
				value.Clear();
			}

			foreach (var page in doc.GetPages())
			{
				foreach (var line in Lines(page))
				{
					string text = string.Join(" ", line.Select(w => w.Text));
					var heading = Regex.Match(text, @"^\d+\s+Profile\s+(\d{2,3})\s*[:\-–]\s*(.+)$");
					if (heading.Success && !text.Contains(".....") && !Regex.IsMatch(text, @"\s\d+$"))
					{
						Finish();
						profile = new CardProfile { Name = $"Profile {heading.Groups[1].Value}: {heading.Groups[2].Value.Trim()}", Number = heading.Groups[1].Value };
						spec.Profiles.Add(profile);
						inTable = false;
						continue;
					}
					if (profile == null) continue;
					if (profile.BasedOn.Length == 0 && profile.Entries.Count == 0 && Regex.Match(text, @"(?:follow|as per)\s+Profile\s+(\d{2,3})", RegexOptions.IgnoreCase) is { Success: true } b)
					{
						profile.BasedOn = b.Groups[1].Value;
						profile.AddsApplication = text.Contains("as per", StringComparison.OrdinalIgnoreCase);
					}
					if (Columns.TryHeader(line, out var header))
					{
						Finish();
						cols = header; inTable = true; wantComments = header.Comments == double.MaxValue;
						continue;
					}
					if (wantComments)
					{
						wantComments = false;
						if (line.FirstOrDefault(w => w.Text == "Comments") is { } c) { cols!.Comments = c.X; continue; }
					}
					if (!inTable || cols == null) continue;
					if (line[0].X < cols.Name - 10 || Regex.IsMatch(text, @"^Table\s+\d+\s*:"))
					{
						Finish(); inTable = false;
						continue;
					}
					if (line.FirstOrDefault(w => Math.Abs(w.X - cols.Tag) <= 12 && Regex.IsMatch(w.Text, "^[0-9A-F]{2,4}$")) is { } tagWord)
					{
						Finish();
						entry = new ProfileEntry { Tag = tagWord.Text };
					}
					else if (line.Any(w => cols.ColumnOf(w.X) == 4 && Regex.IsMatch(w.Text, "^[MOC\u0421]$")))
					{
						Finish();   // a row with no tag ("-"): a key or an IAD part
						continue;
					}
					if (entry == null) continue;
					foreach (var w in line)
					{
						switch (cols.ColumnOf(w.X))
						{
							case 0: entry.Name += " " + w.Text; break;
							case 3: entry.Format += w.Text; break;
							case 4: entry.Presence += w.Text; break;
							case 5: value.Add(w.Text); break;
						}
					}
				}
			}
			Finish();

			// "Profile data will follow Profile 001 except for the following": the
			// base profile's rows, with the tags this profile lists replacing them.
			foreach (var p in spec.Profiles.Where(p => p.BasedOn.Length > 0))
			{
				var chain = new HashSet<string> { p.Number };
				var baseP = spec.Profiles.FirstOrDefault(x => x.Number == p.BasedOn);
				while (baseP != null && baseP.BasedOn.Length > 0 && chain.Add(baseP.Number) && baseP.Entries.Count == 0)
					baseP = spec.Profiles.FirstOrDefault(x => x.Number == baseP.BasedOn);
				if (baseP == null) continue;
				// A co-badge profile ("Jaywan application as per Profile 001") holds both
				// applications; a variant ("follow Profile 001 except") replaces rows.
				var own = new HashSet<string>(p.Entries.Select(e => e.Tag));
				p.Entries = baseP.Entries.Where(e => p.AddsApplication || !own.Contains(e.Tag)).Concat(p.Entries).ToList();
				p.Name += p.AddsApplication ? $" (with Profile {baseP.Number})" : $" (Profile {baseP.Number} with its changes)";
			}
			return spec;
		}

		private sealed record Word(string Text, double X);

		// Words grouped into lines (baselines within 3 pt), top to bottom,
		// without the running header and footer.
		private static IEnumerable<List<Word>> Lines(UglyToad.PdfPig.Content.Page page)
		{
			var words = page.GetWords()
				.Where(w => w.BoundingBox.Bottom < page.Height - 30 && w.BoundingBox.Bottom > 50)
				.OrderByDescending(w => w.BoundingBox.Bottom).ToList();
			var line = new List<(Word W, double Y)>();
			foreach (var w in words)
			{
				double y = w.BoundingBox.Bottom;
				if (line.Count > 0 && line[0].Y - y > 3)
				{
					yield return line.OrderBy(x => x.W.X).Select(x => x.W).ToList();
					line.Clear();
				}
				line.Add((new Word(w.Text, w.BoundingBox.Left), y));
			}
			if (line.Count > 0) yield return line.OrderBy(x => x.W.X).Select(x => x.W).ToList();
		}

		private sealed class Columns
		{
			public double Name, Tag, Length, Format, Presence, Value, Comments = double.MaxValue;

			public static bool TryHeader(List<Word> line, out Columns cols)
			{
				cols = new Columns();
				double? X(string t) => line.FirstOrDefault(w => w.Text == t)?.X;
				if (X("Name") is not { } n || X("Tag") is not { } t || X("Length") is not { } l || X("Format") is not { } f
					|| X("M/O/C") is not { } p || X("Recommended") is not { } v) return false;
				(cols.Name, cols.Tag, cols.Length, cols.Format, cols.Presence, cols.Value) = (n, t, l, f, p, v);
				if (X("Comments") is { } c) cols.Comments = c;
				return true;
			}

			// 0 name, 1 tag, 2 length, 3 format, 4 M/O/C, 5 value, 6 comments.
			public int ColumnOf(double x) =>
				x < Tag - 8 ? 0 : x < Length - 8 ? 1 : x < Format - 8 ? 2 : x < Presence - 8 ? 3 : x < Value - 8 ? 4 : x < Comments - 8 ? 5 : 6;
		}
	}
}
