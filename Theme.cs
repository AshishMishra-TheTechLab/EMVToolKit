using System;
using System.Drawing;
using System.IO;

namespace TLV_Parser
{
	public enum ThemeMode { System, Light, Dark }

	// ── DESIGN TOKENS ────────────────────────────────────────────────────
	// One palette for the whole app. Tokens are properties, not constants, so
	// a theme change repaints rather than requiring a restart: paint handlers
	// read them at paint time.
	public static class Theme
	{
		public sealed class Palette
		{
			public bool IsDark;

			// Neutrals
			public Color Canvas, Surface, SurfaceRaised, SurfaceSunken, Line, LineStrong;
			public Color Ink, InkMuted, InkFaint;

			// Accent
			public Color Accent, AccentHover, AccentPress, AccentSubtle, AccentRing;

			// Semantic: foreground / background / bar for each state
			public Color PassFg, PassBg, PassBar;
			public Color FailFg, FailBg, FailBar;
			public Color WarnFg, WarnBg, WarnBar;
			public Color InfoFg, InfoBg, InfoBar;
			public Color IdleFg, IdleBg, IdleBar;

			// Chrome
			public Color NavBg, NavLine, TitleBarBg, StatusBg;

			// Editor highlights
			public Color SearchHit, SearchActive;
		}

		private static readonly Palette Light = new()
		{
			IsDark        = false,
			Canvas        = Rgb(0xEE, 0xF1, 0xF6),
			Surface       = Color.White,
			SurfaceRaised = Rgb(0xF8, 0xFA, 0xFC),
			SurfaceSunken = Rgb(0xF1, 0xF4, 0xF9),
			Line          = Rgb(0xDF, 0xE4, 0xEC),
			LineStrong    = Rgb(0xC6, 0xCE, 0xDA),
			Ink           = Rgb(0x16, 0x1C, 0x2B),
			InkMuted      = Rgb(0x5C, 0x66, 0x78),
			InkFaint      = Rgb(0x8A, 0x94, 0xA6),

			Accent        = Rgb(0x1B, 0x3A, 0x6B),
			AccentHover   = Rgb(0x24, 0x49, 0x7F),
			AccentPress   = Rgb(0x13, 0x2C, 0x53),
			AccentSubtle  = Rgb(0xE7, 0xED, 0xF7),
			AccentRing    = Rgb(0x4A, 0x7B, 0xC8),

			PassFg = Rgb(0x0F, 0x5F, 0x34), PassBg = Rgb(0xDE, 0xF2, 0xE5), PassBar = Rgb(0x1E, 0x8E, 0x4F),
			FailFg = Rgb(0x8E, 0x1B, 0x1B), FailBg = Rgb(0xFB, 0xE0, 0xE0), FailBar = Rgb(0xC3, 0x3A, 0x3A),
			WarnFg = Rgb(0x7A, 0x4A, 0x00), WarnBg = Rgb(0xFD, 0xF0, 0xD2), WarnBar = Rgb(0xD9, 0x9A, 0x1C),
			InfoFg = Rgb(0x1B, 0x3A, 0x6B), InfoBg = Rgb(0xE7, 0xED, 0xF7), InfoBar = Rgb(0x3D, 0x6F, 0xB8),
			IdleFg = Rgb(0x5C, 0x66, 0x78), IdleBg = Rgb(0xEA, 0xED, 0xF3), IdleBar = Rgb(0x9A, 0xA4, 0xB4),

			NavBg         = Rgb(0xF7, 0xF9, 0xFC),
			NavLine       = Rgb(0xDF, 0xE4, 0xEC),
			TitleBarBg    = Color.White,
			StatusBg      = Color.White,

			SearchHit     = Rgb(0xFF, 0xDC, 0x50),
			SearchActive  = Rgb(0xFF, 0x8C, 0x00)
		};

		private static readonly Palette Dark = new()
		{
			IsDark        = true,
			Canvas        = Rgb(0x12, 0x16, 0x1F),
			Surface       = Rgb(0x1A, 0x1F, 0x2B),
			SurfaceRaised = Rgb(0x22, 0x28, 0x34),
			SurfaceSunken = Rgb(0x15, 0x1A, 0x24),
			Line          = Rgb(0x2E, 0x35, 0x42),
			LineStrong    = Rgb(0x3C, 0x45, 0x55),
			Ink           = Rgb(0xE6, 0xEA, 0xF2),
			InkMuted      = Rgb(0x9B, 0xA5, 0xB7),
			InkFaint      = Rgb(0x73, 0x7F, 0x93),

			Accent        = Rgb(0x5B, 0x8D, 0xD9),
			AccentHover   = Rgb(0x6E, 0x9C, 0xE2),
			AccentPress   = Rgb(0x47, 0x79, 0xC2),
			AccentSubtle  = Rgb(0x1E, 0x2A, 0x3E),
			AccentRing    = Rgb(0x7F, 0xA9, 0xE8),

			PassFg = Rgb(0x6F, 0xD6, 0x96), PassBg = Rgb(0x17, 0x30, 0x22), PassBar = Rgb(0x4F, 0xBF, 0x7D),
			FailFg = Rgb(0xF0, 0x92, 0x90), FailBg = Rgb(0x32, 0x1A, 0x1C), FailBar = Rgb(0xE8, 0x71, 0x6E),
			WarnFg = Rgb(0xEC, 0xC2, 0x6E), WarnBg = Rgb(0x2E, 0x25, 0x12), WarnBar = Rgb(0xE5, 0xB0, 0x52),
			InfoFg = Rgb(0x8D, 0xB7, 0xEE), InfoBg = Rgb(0x1A, 0x24, 0x36), InfoBar = Rgb(0x6F, 0xA3, 0xE8),
			IdleFg = Rgb(0x9B, 0xA5, 0xB7), IdleBg = Rgb(0x23, 0x29, 0x35), IdleBar = Rgb(0x6A, 0x74, 0x86),

			NavBg         = Rgb(0x15, 0x1A, 0x24),
			NavLine       = Rgb(0x2E, 0x35, 0x42),
			TitleBarBg    = Rgb(0x1A, 0x1F, 0x2B),
			StatusBg      = Rgb(0x1A, 0x1F, 0x2B),

			SearchHit     = Rgb(0x8A, 0x72, 0x1E),
			SearchActive  = Rgb(0xC2, 0x6A, 0x10)
		};

		private static Color Rgb(int r, int g, int b) => Color.FromArgb(r, g, b);

		// The two palettes, reachable without switching the active one.
		public static Palette PaletteFor(ThemeMode mode) => Resolve(mode) ? Dark : Light;

		// ── Current palette ──────────────────────────────────────────────
		private static ThemeMode _mode = ThemeMode.System;
		public static Palette P { get; private set; } = Light;

		public static ThemeMode Mode
		{
			get => _mode;
			set
			{
				if (_mode == value && _loaded) return;
				_mode = value;
				_loaded = true;
				P = Resolve(value) ? Dark : Light;
				Changed?.Invoke(null, EventArgs.Empty);
			}
		}

		private static bool _loaded;

		// Fired after the palette swaps. Listeners re-apply colours they cached
		// on properties (BackColor, ForeColor) — paint handlers need no help.
		public static event EventHandler? Changed;

		private static bool Resolve(ThemeMode m) => m switch
		{
			ThemeMode.Dark  => true,
			ThemeMode.Light => false,
			_               => SystemPrefersDark()
		};

		private static bool SystemPrefersDark()
		{
			try
			{
				using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
					@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
				return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
			}
			catch { return false; }
		}

		public static bool IsDark => P.IsDark;

		public static void Toggle() => Mode = IsDark ? ThemeMode.Light : ThemeMode.Dark;

		// ── Persistence ──────────────────────────────────────────────────
		private static string SettingsPath => Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
			"TLV_Parser", "theme.txt");

		public static void Load()
		{
			var mode = ThemeMode.System;
			try
			{
				if (File.Exists(SettingsPath) &&
					Enum.TryParse<ThemeMode>(File.ReadAllText(SettingsPath).Trim(), true, out var saved))
					mode = saved;
			}
			catch { /* fall back to System */ }
			Mode = mode;
		}

		public static void Save()
		{
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
				File.WriteAllText(SettingsPath, _mode.ToString());
			}
			catch { /* a theme preference is not worth failing over */ }
		}

		// ── Window chrome ────────────────────────────────────────────────
		// .NET 8 has no Application.SetColorMode, so the non-client area is set
		// per window: without this the title bar stays white behind a dark app.
		private const int DwmwaUseImmersiveDarkMode = 20;

		[System.Runtime.InteropServices.DllImport("dwmapi.dll")]
		private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

		public static void ApplyChrome(System.Windows.Forms.Form form)
		{
			void Apply()
			{
				if (!form.IsHandleCreated) return;
				int dark = IsDark ? 1 : 0;
				try { DwmSetWindowAttribute(form.Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)); }
				catch { /* older Windows builds simply keep the light title bar */ }
			}
			if (form.IsHandleCreated) Apply(); else form.HandleCreated += (s, e) => Apply();
			EventHandler h = (s, e) => Apply();
			Changed += h;
			form.Disposed += (s, e) => Changed -= h;
		}

		// ── Semantic lookup ──────────────────────────────────────────────
		public enum Status { Pass, Fail, Warn, Info, Idle }

		public static Color Fg(Status s) => Fg(s, P);
		public static Color Bg(Status s) => Bg(s, P);
		public static Color Bar(Status s) => Bar(s, P);

		public static Color Fg(Status s, Palette p) => s switch
		{
			Status.Pass => p.PassFg, Status.Fail => p.FailFg,
			Status.Warn => p.WarnFg, Status.Info => p.InfoFg, _ => p.IdleFg
		};

		public static Color Bg(Status s, Palette p) => s switch
		{
			Status.Pass => p.PassBg, Status.Fail => p.FailBg,
			Status.Warn => p.WarnBg, Status.Info => p.InfoBg, _ => p.IdleBg
		};

		public static Color Bar(Status s, Palette p) => s switch
		{
			Status.Pass => p.PassBar, Status.Fail => p.FailBar,
			Status.Warn => p.WarnBar, Status.Info => p.InfoBar, _ => p.IdleBar
		};

		// ── Geometry ─────────────────────────────────────────────────────
		public static class R   // corner radii
		{
			public const int Input = 6, Card = 6, Button = 6, Tile = 8, Pill = 9;
		}

		public static class H   // control heights
		{
			public const int Compact = 32, Default = 36, Large = 44;
		}

		public static class S   // 4pt spacing scale
		{
			public const int Xs = 4, Sm = 8, Md = 12, Lg = 16, Xl = 24, Xxl = 32;
		}

		// Blends a colour towards another by amount (0..1) — used for hover
		// tints that must work in both palettes.
		public static Color Mix(Color a, Color b, double t)
		{
			t = Math.Clamp(t, 0, 1);
			return Color.FromArgb(
				(int)(a.R + (b.R - a.R) * t),
				(int)(a.G + (b.G - a.G) * t),
				(int)(a.B + (b.B - a.B) * t));
		}
	}
}
