using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TLV_Parser
{
	public sealed class CaKeyEntry
	{
		[JsonPropertyName("scheme")]   public string Scheme { get; set; } = "";
		[JsonPropertyName("rid")]      public string Rid { get; set; } = "";
		[JsonPropertyName("index")]    public string Index { get; set; } = "";
		[JsonPropertyName("bits")]     public int Bits { get; set; }
		[JsonPropertyName("exponent")] public string Exponent { get; set; } = "03";
		[JsonPropertyName("modulus")]  public string Modulus { get; set; } = "";
		[JsonPropertyName("sha1")]     public string Sha1 { get; set; } = "";
		[JsonPropertyName("type")]     public string Type { get; set; } = "test";   // test | public | user
		[JsonPropertyName("label")]    public string Label { get; set; } = "";
		[JsonPropertyName("added")]    public string Added { get; set; } = "";
		[JsonPropertyName("expiry")]   public string Expiry { get; set; } = "";   // MMYY, as the scheme publishes it; empty = not known

		// MM/YY for display, "—" when not known.
		[JsonIgnore] public string ExpiryText => Expiry.Length == 4 ? $"{Expiry.Substring(0, 2)}/{Expiry.Substring(2)}" : "—";

		[JsonIgnore] public bool IsUser => Type == "user";
		[JsonIgnore] public RsaPublicKey Key => new() { ModulusHex = Modulus, ExponentHex = Exponent, Expiry = Expiry };

		// MMYY from "MM/YY", "MMYY" or "MM/YYYY"; empty for empty; null when malformed.
		public static string? NormaliseExpiry(string? text)
		{
			string d = new string((text ?? "").Where(char.IsDigit).ToArray());
			if (d.Length == 0) return "";
			if (d.Length == 6) d = d.Substring(0, 2) + d.Substring(4, 2);
			return d.Length == 4 && int.Parse(d.Substring(0, 2)) is >= 1 and <= 12 ? d : null;
		}

		// The checksum the schemes print beside each key: SHA-1(RID || index || modulus || exponent).
		public string ComputeSha1() => HexUtil.Sha1(Rid + Index + Modulus + Exponent);

		public override string ToString() => $"{Scheme} · index {Index} · {Bits}-bit · {Type}";
	}

	// ── CA KEY DICTIONARY ────────────────────────────────────────────────
	// Two layers: the shipped ca-keys.json next to the exe (scheme test keys,
	// read-only) and the user's own additions in %LOCALAPPDATA%\TLV_Parser.
	// Lookup is by RID and CA index, which is exactly what the card carries
	// (RID from the AID, index in tag 8F). A user entry with the same RID and
	// index overrides a shipped one.
	public sealed class CaKeyStore
	{
		public static string ShippedPath => Path.Combine(AppContext.BaseDirectory, "ca-keys.json");
		public static string UserPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TLV_Parser", "ca-keys.json");

		private static CaKeyStore? _current;
		public static CaKeyStore Current => _current ??= Load(ShippedPath, UserPath);
		public static void Reload() => _current = null;

		private readonly List<CaKeyEntry> _shipped = new();
		private readonly List<CaKeyEntry> _user = new();
		private readonly string _userPath;
		public string? LoadError { get; private set; }

		private CaKeyStore(string userPath) { _userPath = userPath; }

		public static CaKeyStore Load(string shippedPath, string userPath)
		{
			var s = new CaKeyStore(userPath);
			try { s._shipped.AddRange(ReadFile(shippedPath)); }
			catch (Exception ex) { s.LoadError = $"Shipped CA key file could not be read: {ex.Message}"; }
			try { if (File.Exists(userPath)) s._user.AddRange(ReadFile(userPath).Select(e => { e.Type = "user"; return e; })); }
			catch (Exception ex) { s.LoadError = $"Your CA key file could not be read: {ex.Message}"; }
			return s;
		}

		private static IEnumerable<CaKeyEntry> ReadFile(string path)
		{
			if (!File.Exists(path)) return Enumerable.Empty<CaKeyEntry>();
			using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
			if (!doc.RootElement.TryGetProperty("keys", out var keys)) return Enumerable.Empty<CaKeyEntry>();
			var list = JsonSerializer.Deserialize<List<CaKeyEntry>>(keys.GetRawText()) ?? new();
			foreach (var e in list)
			{
				e.Rid = e.Rid.Trim().ToUpperInvariant();
				e.Index = e.Index.Trim().ToUpperInvariant();
				e.Modulus = e.Modulus.Trim().ToUpperInvariant();
				e.Exponent = (e.Exponent.Length == 0 ? "03" : e.Exponent).Trim().ToUpperInvariant();
				if (e.Bits == 0) e.Bits = e.Modulus.Length * 4;
				e.Expiry = CaKeyEntry.NormaliseExpiry(e.Expiry) ?? "";
			}
			return list.Where(e => e.Rid.Length == 10 && e.Index.Length == 2 && HexUtil.IsHex(e.Modulus));
		}

		// User entries first so they override shipped ones.
		public IReadOnlyList<CaKeyEntry> All => _user.Concat(_shipped.Where(s => !_user.Any(u => Same(u, s)))).ToList();
		public IReadOnlyList<CaKeyEntry> Shipped => _shipped;
		public IReadOnlyList<CaKeyEntry> User => _user;

		private static bool Same(CaKeyEntry a, CaKeyEntry b) =>
			a.Rid.Equals(b.Rid, StringComparison.OrdinalIgnoreCase) && a.Index.Equals(b.Index, StringComparison.OrdinalIgnoreCase);

		public CaKeyEntry? Find(string? rid, string? index)
		{
			if (string.IsNullOrEmpty(rid) || string.IsNullOrEmpty(index)) return null;
			string r = rid.Trim().ToUpperInvariant(), i = index.Trim().ToUpperInvariant();
			if (r.Length > 10) r = r.Substring(0, 10);   // an AID: keep the RID part
			return All.FirstOrDefault(e => e.Rid == r && e.Index == i);
		}

		public IEnumerable<CaKeyEntry> ForRid(string? rid) =>
			rid == null ? Enumerable.Empty<CaKeyEntry>() : All.Where(e => e.Rid == rid.Substring(0, Math.Min(10, rid.Length)).ToUpperInvariant());

		// Adds (or replaces) a user key and writes the user file.
		public CaKeyEntry Add(string scheme, string rid, string index, string modulus, string exponent, string label, string expiry = "")
		{
			string exp = CaKeyEntry.NormaliseExpiry(expiry) ?? throw new ArgumentException("Expiry must be MM/YY (for example 12/30), or left empty.");
			var e = new CaKeyEntry
			{
				Scheme = scheme.Trim(),
				Rid = rid.Trim().ToUpperInvariant(),
				Index = index.Trim().ToUpperInvariant().PadLeft(2, '0'),
				Modulus = modulus.Trim().ToUpperInvariant(),
				Exponent = (exponent.Trim().Length == 0 ? "03" : exponent.Trim()).ToUpperInvariant(),
				Label = label.Trim(),
				Type = "user",
				Added = DateTime.Now.ToString("yyyy-MM-dd"),
				Expiry = exp
			};
			if (e.Rid.Length != 10 || !HexUtil.IsHex(e.Rid)) throw new ArgumentException("RID must be 10 hex characters.");
			if (e.Index.Length != 2 || !HexUtil.IsHex(e.Index)) throw new ArgumentException("CA index must be 2 hex characters.");
			if (!HexUtil.IsHex(e.Modulus) || e.Modulus.Length < 128) throw new ArgumentException("Modulus must be hex, at least 64 bytes.");
			if (!HexUtil.IsHex(e.Exponent)) throw new ArgumentException("Exponent must be hex (03 or 010001).");
			e.Bits = e.Modulus.Length * 4;
			e.Sha1 = e.ComputeSha1();
			_user.RemoveAll(u => Same(u, e));
			_user.Add(e);
			SaveUser();
			return e;
		}

		public bool Remove(string rid, string index)
		{
			int n = _user.RemoveAll(u => u.Rid.Equals(rid, StringComparison.OrdinalIgnoreCase) && u.Index.Equals(index, StringComparison.OrdinalIgnoreCase));
			if (n > 0) SaveUser();
			return n > 0;
		}

		private void SaveUser()
		{
			Directory.CreateDirectory(Path.GetDirectoryName(_userPath)!);
			var doc = new { _note = "CA public keys added through the EMV TLV Parser. Test keys only.", keys = _user };
			File.WriteAllText(_userPath, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
		}
	}
}
