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
		public static void Reload() => _current = Load(DefaultDirectory);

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
			{
				string path = Path.Combine(directory, file);
				var tags = LoadTagFile(path, name, out string? err);
				schemes.Add(new SchemeCatalog
				{
					Name = name,
					Rid = rid,
					File = file,
					Tags = tags,
					LoadError = err
				});
			}

			return new TagCatalog(directory, common, schemes, commonErr);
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
			return Schemes
				.Where(s => s.Rid.Length > 0 && aid.StartsWith(s.Rid, StringComparison.OrdinalIgnoreCase))
				.OrderByDescending(s => s.Rid.Length)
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
