using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TLV_Parser
{
	// One set of issuer keys: the IMKs a card's keys derive from, the card
	// manufacturer's KMC, the CVK and the CVC offset, tied to a scheme and to
	// the BINs it applies to so the Card Reader can pick it by the card's PAN.
	// Test keys only: never production key material.
	public sealed class KeyProfile
	{
		[JsonPropertyName("name")] public string Name { get; set; } = "";
		[JsonPropertyName("scheme")] public string Scheme { get; set; } = "";
		[JsonPropertyName("bins")] public List<string> Bins { get; set; } = new();
		[JsonPropertyName("imkAc")] public string ImkAc { get; set; } = "";
		[JsonPropertyName("imkSmi")] public string ImkSmi { get; set; } = "";
		[JsonPropertyName("imkSmc")] public string ImkSmc { get; set; } = "";
		[JsonPropertyName("kmc")] public string Kmc { get; set; } = "";
		[JsonPropertyName("cvk")] public string Cvk { get; set; } = "";
		[JsonPropertyName("cvcOffset")] public int? CvcOffset { get; set; }
		[JsonPropertyName("pvk")] public string Pvk { get; set; } = "";
		[JsonPropertyName("notes")] public string Notes { get; set; } = "";

		public bool AppliesTo(string? pan) => pan != null && Bins.Any(b => b.Length > 0 && pan.StartsWith(b, StringComparison.Ordinal));
		public int MatchLength(string? pan) => pan == null ? 0 : Bins.Where(b => b.Length > 0 && pan.StartsWith(b, StringComparison.Ordinal)).Select(b => b.Length).DefaultIfEmpty(0).Max();
		public override string ToString() => Scheme.Length > 0 ? $"{Name} ({Scheme})" : Name;
	}

	// The user's key profiles, in %LOCALAPPDATA%\TLV_Parser\keys.json. Key
	// values are encrypted with Windows DPAPI for the current user, so the file
	// is useless on another account or machine.
	public sealed class KeyProfileStore
	{
		public static string DefaultPath { get; set; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TLV_Parser", "keys.json");
		private static KeyProfileStore? _current;
		public static KeyProfileStore Current => _current ??= Load(DefaultPath);
		public static void Reload() => _current = null;
		public static event Action? Changed;

		public string Path { get; }
		public List<KeyProfile> Profiles { get; } = new();
		private KeyProfileStore(string path) { Path = path; }

		public static KeyProfileStore Load(string path)
		{
			var store = new KeyProfileStore(path);
			try
			{
				if (!File.Exists(path)) return store;
				var stored = JsonSerializer.Deserialize<List<KeyProfile>>(File.ReadAllText(path)) ?? new();
				foreach (var p in stored)
				{
					p.ImkAc = Unprotect(p.ImkAc); p.ImkSmi = Unprotect(p.ImkSmi); p.ImkSmc = Unprotect(p.ImkSmc); p.Kmc = Unprotect(p.Kmc); p.Cvk = Unprotect(p.Cvk); p.Pvk = Unprotect(p.Pvk);
					store.Profiles.Add(p);
				}
			}
			catch { /* an unreadable file starts an empty store; it is not overwritten until the user saves */ }
			return store;
		}

		public void Save()
		{
			Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
			var copy = Profiles.Select(p => new KeyProfile
			{
				Name = p.Name, Scheme = p.Scheme, Bins = p.Bins.ToList(), CvcOffset = p.CvcOffset, Notes = p.Notes,
				ImkAc = Protect(p.ImkAc), ImkSmi = Protect(p.ImkSmi), ImkSmc = Protect(p.ImkSmc), Kmc = Protect(p.Kmc), Cvk = Protect(p.Cvk), Pvk = Protect(p.Pvk)
			}).ToList();
			File.WriteAllText(Path, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
			if (ReferenceEquals(this, _current)) Changed?.Invoke();
		}

		public void Upsert(KeyProfile p)
		{
			int at = Profiles.FindIndex(x => x.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
			if (at >= 0) Profiles[at] = p; else Profiles.Add(p);
		}

		public bool Remove(string name) => Profiles.RemoveAll(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) > 0;

		// The profile whose BIN list matches the PAN best (longest prefix).
		public KeyProfile? ForPan(string? pan) => Profiles.Where(p => p.AppliesTo(pan)).OrderByDescending(p => p.MatchLength(pan)).FirstOrDefault();

		// Checks a key field: empty, or 32 / 48 hex characters.
		public static string? KeyProblem(string name, string value)
		{
			if (value.Length == 0) return null;
			if (!HexUtil.IsHex(value) || value.Length is not (32 or 48)) return $"{name} must be 32 or 48 hex characters (a double- or triple-length DES key).";
			if (KeyFieldCheck.Problem(value) is { } weak) return $"{name}: {weak}.";
			return null;
		}

		public static string Kcv(string key) { try { return key.Length is 32 or 48 ? EmvCrypto.Kcv(key) : ""; } catch { return "weak key"; } }

		// ── DPAPI (CryptProtectData), current user ───────────────────────
		private const string Prefix = "dpapi:";
		internal static string Protect(string plain)
		{
			if (plain.Length == 0) return "";
			try { return Prefix + Convert.ToBase64String(Dpapi(Encoding.UTF8.GetBytes(plain), protect: true)); }
			catch { return plain; }
		}

		internal static string Unprotect(string stored)
		{
			if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
			try { return Encoding.UTF8.GetString(Dpapi(Convert.FromBase64String(stored.Substring(Prefix.Length)), protect: false)); }
			catch { return ""; }
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct DataBlob { public int Size; public IntPtr Data; }

		[DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
		private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
		[DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
		private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);
		[DllImport("kernel32.dll")]
		private static extern IntPtr LocalFree(IntPtr mem);

		private static byte[] Dpapi(byte[] data, bool protect)
		{
			var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
			try
			{
				var input = new DataBlob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
				bool ok = protect
					? CryptProtectData(ref input, "EMV TLV Parser key", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x1 /* UI forbidden */, out var output)
					: CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0x1, out output);
				if (!ok) throw new InvalidOperationException("DPAPI failed: " + Marshal.GetLastWin32Error());
				var result = new byte[output.Size];
				Marshal.Copy(output.Data, result, 0, output.Size);
				LocalFree(output.Data);
				return result;
			}
			finally { handle.Free(); }
		}
	}
}
