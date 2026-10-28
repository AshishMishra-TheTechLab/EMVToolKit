using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TLV_Parser
{
	// ── TAG KIND ─────────────────────────────────────────────────────────
	// Drives value decoding. Lives on the catalogue entry so the same tag
	// can be a country code in one scheme and an opaque bitmap in another.
	public enum TagKind
	{
		Binary,
		Ascii,
		Date,
		Pan,
		Country,
		Currency,
		Dol,
		Afl,
		Template,
		Dgi
	}

	public sealed class TagEntry
	{
		public string Tag { get; init; } = "";
		public string Name { get; init; } = "";
		public TagKind Kind { get; init; } = TagKind.Binary;
		// "EMV" for common.json, otherwise the scheme name the entry came from.
		public string Source { get; init; } = "EMV";
	}

	// ── ONE SCHEME'S CATALOGUE ───────────────────────────────────────────
	public sealed class SchemeCatalog
	{
		public string Name { get; init; } = "";
		public string Rid { get; init; } = "";
		public string File { get; init; } = "";
		public IReadOnlyDictionary<string, TagEntry> Tags { get; init; }
			= new Dictionary<string, TagEntry>(StringComparer.OrdinalIgnoreCase);
		// Null when the file loaded cleanly; otherwise why it did not.
		public string? LoadError { get; init; }

		// The scheme definition used by the reader and the scheme test cases:
		// the AIDs to try when a card has no directory, the IAD layout the
		// scheme uses, the data elements required (a missing one fails) or
		// recommended (a missing one is an observation) on each interface,
		// and the proprietary objects to fetch with GET DATA.
		public IReadOnlyList<string> Aids { get; init; } = Array.Empty<string>();
		public IReadOnlyList<string> IadPrefixes { get; init; } = Array.Empty<string>();
		public IReadOnlyList<int> IadLengths { get; init; } = Array.Empty<int>();
		public IReadOnlyList<string> RequiredContact { get; init; } = Array.Empty<string>();
		public IReadOnlyList<string> RequiredContactless { get; init; } = Array.Empty<string>();
		public IReadOnlyList<string> RecommendedContact { get; init; } = Array.Empty<string>();
		public IReadOnlyList<string> RecommendedContactless { get; init; } = Array.Empty<string>();
		public IReadOnlyList<string> GetData { get; init; } = Array.Empty<string>();
		public string Note { get; init; } = "";
		public string Kernel { get; init; } = "";        // EMV Book B contactless kernel ID the scheme's cards announce in the PPSE (9F2A): 02 Mastercard, 03 Visa, 04 Amex, 06 Discover, 07 UnionPay; empty = not fixed
		public bool IsUser { get; init; }            // defined in the user's own scheme folder
		public string FilePath { get; init; } = "";

		public bool Matches(string aid) =>
			(Rid.Length > 0 && aid.StartsWith(Rid, StringComparison.OrdinalIgnoreCase)) ||
			Aids.Any(a => aid.StartsWith(a, StringComparison.OrdinalIgnoreCase));

		public override string ToString() => Name;
	}

	// ── LAYERED TAG CATALOGUE ────────────────────────────────────────────
	// Resolution order:  scheme file  ->  common.json  ->  raw tag.
	// Files live in <exe dir>\TagCatalog\ and are bound to schemes through
	// the "catalog" field in schemes.json. Nothing is hard-coded here so a
	// new scheme is a JSON file plus one line in schemes.json.
	public sealed class TagCatalog
	{
		public const string CommonFileName = "common.json";

		public string Directory { get; }
		public IReadOnlyDictionary<string, TagEntry> Common { get; }
		public IReadOnlyList<SchemeCatalog> Schemes { get; }
		public string? CommonLoadError { get; }

		private static TagCatalog? _current;
		public static TagCatalog Current => _current ??= Load(DefaultDirectory);
		public static string DefaultDirectory =>
			Path.Combine(AppContext.BaseDirectory, "TagCatalog");
		// Schemes the user adds or edits: one JSON file each, same format as the
		// shipped files plus "name" and "rid". A user file with the name of a
		// shipped scheme replaces it.
		public static string UserDirectory { get; set; } =
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TLV_Parser", "schemes");
		public static void Reload() { _current = Load(DefaultDirectory); Reloaded?.Invoke(); }
		public static event Action? Reloaded;   // the Schemes screen saved: screens refresh their scheme lists

		private TagCatalog(string directory,
						   IReadOnlyDictionary<string, TagEntry> common,
						   IReadOnlyList<SchemeCatalog> schemes,
						   string? commonLoadError)
		{
			Directory = directory;
			Common = common;
			Schemes = schemes;
			CommonLoadError = commonLoadError;
		}

		// ── LOAD ─────────────────────────────────────────────────────────
		// schemesJsonPath defaults to schemes.json next to the exe.
		public static TagCatalog Load(string directory, string? schemesJsonPath = null)
		{
			schemesJsonPath ??= Path.Combine(AppContext.BaseDirectory, "schemes.json");

			var common = LoadTagFile(Path.Combine(directory, CommonFileName), "EMV", out string? commonErr);

			var schemes = new List<SchemeCatalog>();
			foreach (var (name, rid, file) in ReadSchemeBindings(schemesJsonPath))
				schemes.Add(LoadScheme(Path.Combine(directory, file), name, rid, file, isUser: false));

			// The user's own schemes: added, or replacing a shipped one by name.
			try
			{
				if (System.IO.Directory.Exists(UserDirectory))
					foreach (var path in System.IO.Directory.GetFiles(UserDirectory, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
					{
						var (uname, urid) = ReadNameRid(path);
						if (uname.Length == 0) continue;
						var user = LoadScheme(path, uname, urid, Path.GetFileName(path), isUser: true);
						int at = schemes.FindIndex(s => s.Name.Equals(uname, StringComparison.OrdinalIgnoreCase));
						if (at >= 0) schemes[at] = user; else schemes.Add(user);
					}
			}
			catch { /* a broken user folder never stops the tool */ }

			return new TagCatalog(directory, common, schemes, commonErr);
		}

		private static SchemeCatalog LoadScheme(string path, string name, string rid, string file, bool isUser)
		{
			var tags = LoadTagFile(path, name, out string? err);
			var aids = new List<string>(); var pre = new List<string>(); var lens = new List<int>();
			var reqC = new List<string>(); var reqCl = new List<string>(); var recC = new List<string>(); var recCl = new List<string>(); var gd = new List<string>();
			string note = "", kernel = "";
			try
			{
				if (File.Exists(path))
				{
					using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
					var root = doc.RootElement;
					static void Strings(JsonElement el, string prop, List<string> into)
					{
						if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var a) && a.ValueKind == JsonValueKind.Array)
							foreach (var x in a.EnumerateArray()) if (x.GetString() is { Length: > 0 } v) into.Add(v.Trim().ToUpperInvariant());
					}
					Strings(root, "aids", aids);
					Strings(root, "getData", gd);
					if (root.TryGetProperty("iad", out var iad))
					{
						Strings(iad, "prefixes", pre);
						if (iad.TryGetProperty("lengths", out var l) && l.ValueKind == JsonValueKind.Array) foreach (var x in l.EnumerateArray()) if (x.TryGetInt32(out int n)) lens.Add(n);
					}
					if (root.TryGetProperty("required", out var req)) { Strings(req, "contact", reqC); Strings(req, "contactless", reqCl); }
					if (root.TryGetProperty("recommended", out var rec)) { Strings(rec, "contact", recC); Strings(rec, "contactless", recCl); }
					if (root.TryGetProperty("_note", out var n2)) note = n2.GetString() ?? "";
					if (root.TryGetProperty("kernel", out var k2) && k2.ValueKind == JsonValueKind.String) kernel = (k2.GetString() ?? "").Trim().ToUpperInvariant();
				}
			}
			catch (Exception ex) { err ??= $"Could not read the scheme definition in {path}: {ex.Message}"; }
			if (tags.Count == 0 && err != null && err.Contains("no \"tags\" array")) err = null;   // a definition with no proprietary tags is fine
			return new SchemeCatalog
			{
				Name = name, Rid = rid, File = file, Tags = tags, LoadError = err, FilePath = path, IsUser = isUser, Note = note,
				Aids = aids, IadPrefixes = pre, IadLengths = lens, RequiredContact = reqC, RequiredContactless = reqCl,
				RecommendedContact = recC, RecommendedContactless = recCl, GetData = gd, Kernel = kernel
			};
		}

		private static (string Name, string Rid) ReadNameRid(string path)
		{
			try
			{
				using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
				string n = doc.RootElement.TryGetProperty("name", out var a) ? a.GetString() ?? "" : "";
				string r = doc.RootElement.TryGetProperty("rid", out var b) ? (b.GetString() ?? "").Trim().ToUpperInvariant() : "";
				return (n.Trim(), r);
			}
			catch { return ("", ""); }
		}

		private static IEnumerable<(string Name, string Rid, string File)> ReadSchemeBindings(string schemesJsonPath)
		{
			var list = new List<(string, string, string)>();
			try
			{
				if (File.Exists(schemesJsonPath))
				{
					using var doc = JsonDocument.Parse(File.ReadAllText(schemesJsonPath),
						new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
					foreach (var el in doc.RootElement.GetProperty("schemes").EnumerateArray())
					{
						string name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
						string rid = el.TryGetProperty("rid", out var r) ? (r.GetString() ?? "").Trim().ToUpperInvariant() : "";
						string file = el.TryGetProperty("catalog", out var c) && !string.IsNullOrWhiteSpace(c.GetString())
							? c.GetString()!.Trim()
							: name.ToLowerInvariant() + ".json";
						if (name.Length > 0) list.Add((name, rid, file));
					}
				}
			}
			catch { list.Clear(); }

			if (list.Count > 0) return list;

			// Same defaults as CaCreatorForm / IpkSigningForm so the tool
			// still behaves when schemes.json is missing.
			return new List<(string, string, string)>
			{
				("Visa",       "A000000003", "visa.json"),
				("MasterCard", "A000000004", "mastercard.json"),
				("UnionPay",   "A000000333", "unionpay.json"),
				("Amex",       "A000000025", "amex.json"),
				("Discover",   "A000000152", "discover.json"),
				("Interac",    "A000000277", "interac.json"),
				("eftpos",     "A000000384", "eftpos.json"),
				("JCB",        "A000000065", "jcb.json"),
				("Maal",       "A000000941", "maal.json"),
				("Jaywan",     "A000000912", "jaywan.json"),
				("Himyan",     "A000000884", "himyan.json")
			};
		}

		private static IReadOnlyDictionary<string, TagEntry> LoadTagFile(string path, string source, out string? error)
		{
			var dict = new Dictionary<string, TagEntry>(StringComparer.OrdinalIgnoreCase);
			error = null;
			try
			{
				if (!File.Exists(path))
				{
					error = $"Catalogue file not found: {path}";
					return dict;
				}

				using var doc = JsonDocument.Parse(File.ReadAllText(path),
					new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

				if (!doc.RootElement.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Array)
				{
					error = $"Catalogue file has no \"tags\" array: {path}";
					return dict;
				}

				foreach (var el in tags.EnumerateArray())
				{
					string tag = el.TryGetProperty("tag", out var t) ? (t.GetString() ?? "").Trim().ToUpperInvariant() : "";
					if (tag.Length == 0) continue;
					string name = el.TryGetProperty("name", out var n) ? (n.GetString() ?? "").Trim() : "";
					TagKind kind = TagKind.Binary;
					if (el.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String)
						Enum.TryParse(k.GetString(), ignoreCase: true, out kind);

					dict[tag] = new TagEntry
					{
						Tag = tag,
						Name = name.Length > 0 ? name : tag,
						Kind = kind,
						Source = source
					};
				}
			}
			catch (Exception ex)
			{
				error = $"Could not read {path}: {ex.Message}";
				dict.Clear();
			}
			return dict;
		}

		// ── LOOKUPS ──────────────────────────────────────────────────────
		public SchemeCatalog? FindByName(string? name)
		{
			if (string.IsNullOrWhiteSpace(name)) return null;
			return Schemes.FirstOrDefault(s =>
				string.Equals(s.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
		}

		// Matches an AID / DF Name (hex) against scheme RIDs. Longest RID
		// prefix wins so a 7-byte RID beats a 5-byte one if both ever match.
		public SchemeCatalog? FindByAid(string? aidHex)
		{
			if (string.IsNullOrWhiteSpace(aidHex)) return null;
			string aid = aidHex.Trim().ToUpperInvariant();
			// A listed AID beats a RID prefix, and the longest match wins.
			return Schemes
				.Select(s => (s, len: Math.Max(s.Aids.Where(a => aid.StartsWith(a, StringComparison.OrdinalIgnoreCase)).Select(a => a.Length + 100).DefaultIfEmpty(0).Max(),
				                              s.Rid.Length > 0 && aid.StartsWith(s.Rid, StringComparison.OrdinalIgnoreCase) ? s.Rid.Length : 0)))
				.Where(x => x.len > 0)
				.OrderByDescending(x => x.len)
				.Select(x => x.s)
				.FirstOrDefault();
		}

		public TagEntry? Resolve(string? tag, SchemeCatalog? scheme)
		{
			if (string.IsNullOrWhiteSpace(tag)) return null;
			string t = tag.Trim().ToUpperInvariant();
			if (scheme != null && scheme.Tags.TryGetValue(t, out var e)) return e;
			return Common.TryGetValue(t, out var c) ? c : null;
		}

		// Name shown in the output. Proprietary tags (private class) with no
		// entry are labelled as scheme-specific rather than borrowing another
		// scheme's name, which is what caused the original mislabelling.
		public string ResolveName(string? tag, SchemeCatalog? scheme)
		{
			if (string.IsNullOrWhiteSpace(tag)) return "Invalid Tag";
			string t = tag.Trim().ToUpperInvariant();

			var entry = Resolve(t, scheme);
			if (entry != null) return entry.Name;

			if (IsPrivateClassTag(t))
				return scheme == null
					? "Scheme-specific (scheme not detected)"
					: $"Scheme-specific ({scheme.Name}, unnamed)";

			return t;
		}

		// BER-TLV class bits: 11xxxxxx = private class (C0–FF, DFxx, ...).
		// EMV Book 3 tags are context-specific (80–BF, 9Fxx) or application
		// class (4F, 50, 57, 5A, 5Fxx, 6x, 7x), so the private class is the
		// only range schemes define for themselves.
		public static bool IsPrivateClassTag(string tag)
		{
			if (string.IsNullOrEmpty(tag) || tag.Length < 2) return false;
			try { return (Convert.ToInt32(tag.Substring(0, 2), 16) & 0xC0) == 0xC0; }
			catch { return false; }
		}
	}
}
