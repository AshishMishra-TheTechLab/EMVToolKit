using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TLV_Parser
{
	// ── TAG GROUP CONFIGURATION ───────────────────────────────────────
	// Tag groups are loaded from EmvTagConfig.json next to the executable
	// so new tags/DGIs can be added without recompiling. The file is
	// created with the built-in defaults on first run; edit it to change
	// behavior, delete it to regenerate the defaults. A missing or empty
	// section falls back to the built-in default for that section only.
	public class EmvTagConfig
	{
		public string[] SpecialDGIs { get; set; }
		public string[] AsciiTags { get; set; }
		public string[] DateTags { get; set; }
		public string[] PanTags { get; set; }
		public string[] CountryTags { get; set; }
		public string[] CurrencyTags { get; set; }

		public static string ConfigPath =>
			Path.Combine(AppContext.BaseDirectory, "EmvTagConfig.json");

		private static EmvTagConfig _current;
		public static EmvTagConfig Current => _current ?? (_current = Load());

		// For a config change to take effect without restarting the app.
		public static void Reload() => _current = Load();

		private static EmvTagConfig Defaults() => new EmvTagConfig
		{
			SpecialDGIs = new[]
			{
				"8000","8001","8201","8202","8203","8204","8205",
				"A001","A002","A005","A006","A007","A008","A009",
				"A00A","A00B","A00E","A00F","A012","A013","A014",
				"A015","A016","A017","A022","A023","A024","A025",
				"A027","B002","B005","B011","B012","B013","B014",
				"B015","B016","B017","B018","B019","B01A","8010","9010"
			},
			AsciiTags = new[] { "5F20", "50", "5F2D", "9F12", "9F1F" },
			DateTags = new[] { "5F24", "5F25" },
			PanTags = new[] { "5A" },
			CountryTags = new[] { "5F28", "9F1A", "9F57", "C8" },
			CurrencyTags = new[] { "5F2A", "9F42", "9F51", "C9", "DF16", "DF24" }
		};

		private static EmvTagConfig Load()
		{
			var defaults = Defaults();
			try
			{
				if (File.Exists(ConfigPath))
				{
					var cfg = JsonSerializer.Deserialize<EmvTagConfig>(
						File.ReadAllText(ConfigPath),
						new JsonSerializerOptions
						{
							ReadCommentHandling = JsonCommentHandling.Skip,
							AllowTrailingCommas = true,
							PropertyNameCaseInsensitive = true
						});

					if (cfg != null)
					{
						cfg.SpecialDGIs = Normalize(cfg.SpecialDGIs, defaults.SpecialDGIs);
						cfg.AsciiTags = Normalize(cfg.AsciiTags, defaults.AsciiTags);
						cfg.DateTags = Normalize(cfg.DateTags, defaults.DateTags);
						cfg.PanTags = Normalize(cfg.PanTags, defaults.PanTags);
						cfg.CountryTags = Normalize(cfg.CountryTags, defaults.CountryTags);
						cfg.CurrencyTags = Normalize(cfg.CurrencyTags, defaults.CurrencyTags);
						return cfg;
					}
				}
				else
				{
					File.WriteAllText(ConfigPath, JsonSerializer.Serialize(
						defaults, new JsonSerializerOptions { WriteIndented = true }));
				}
			}
			catch
			{
				// Unreadable/corrupt config or read-only install dir —
				// run on the built-in defaults instead of crashing.
			}
			return defaults;
		}

		private static string[] Normalize(string[] values, string[] fallback)
		{
			if (values == null || values.Length == 0) return fallback;
			return values
				.Where(v => !string.IsNullOrWhiteSpace(v))
				.Select(v => v.Trim().ToUpper())
				.ToArray();
		}
	}
}
