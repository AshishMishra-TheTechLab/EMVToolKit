using System.Drawing;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Theme.P is process-wide, so these read the palettes directly rather than
// switching the active one, which would race with the WinForms tests.
public class ThemeTests
{
	[Fact]
	public void Light_and_dark_resolve_to_different_palettes()
	{
		var light = Theme.PaletteFor(ThemeMode.Light);
		var dark = Theme.PaletteFor(ThemeMode.Dark);
		Assert.False(light.IsDark);
		Assert.True(dark.IsDark);
		Assert.NotEqual(light.Canvas, dark.Canvas);
		Assert.NotEqual(light.Ink, dark.Ink);
		Assert.NotEqual(light.Accent, dark.Accent);
	}

	[Fact]
	public void System_mode_resolves_to_one_of_the_two_palettes()
	{
		var system = Theme.PaletteFor(ThemeMode.System);
		Assert.True(system.IsDark
			? system.Canvas == Theme.PaletteFor(ThemeMode.Dark).Canvas
			: system.Canvas == Theme.PaletteFor(ThemeMode.Light).Canvas);
	}

	[Theory]
	[InlineData(ThemeMode.Light)]
	[InlineData(ThemeMode.Dark)]
	public void Every_semantic_state_has_a_distinct_foreground_and_background(ThemeMode mode)
	{
		var p = Theme.PaletteFor(mode);
		foreach (var s in Enum.GetValues<Theme.Status>())
		{
			Assert.NotEqual(Theme.Fg(s, p), Theme.Bg(s, p));
			Assert.NotEqual(Theme.Bar(s, p), Theme.Bg(s, p));
		}
	}

	[Theory]
	[InlineData(ThemeMode.Light)]
	[InlineData(ThemeMode.Dark)]
	public void Body_text_stays_readable_against_the_surface(ThemeMode mode)
	{
		// WCAG AA for body text is 4.5:1; the tool is read for long stretches.
		var p = Theme.PaletteFor(mode);
		Assert.True(Contrast(p.Ink, p.Surface) >= 4.5,
			$"Ink on Surface is {Contrast(p.Ink, p.Surface):F2}:1");
		Assert.True(Contrast(p.Ink, p.SurfaceSunken) >= 4.5,
			$"Ink on SurfaceSunken is {Contrast(p.Ink, p.SurfaceSunken):F2}:1");
		Assert.True(Contrast(p.InkMuted, p.Surface) >= 3.0,
			$"InkMuted on Surface is {Contrast(p.InkMuted, p.Surface):F2}:1");
	}

	[Theory]
	[InlineData(ThemeMode.Light)]
	[InlineData(ThemeMode.Dark)]
	public void Status_text_stays_readable_on_its_own_wash(ThemeMode mode)
	{
		var p = Theme.PaletteFor(mode);
		foreach (var s in Enum.GetValues<Theme.Status>())
			Assert.True(Contrast(Theme.Fg(s, p), Theme.Bg(s, p)) >= 4.5,
				$"{s} is {Contrast(Theme.Fg(s, p), Theme.Bg(s, p)):F2}:1");
	}

	[Theory]
	[InlineData(ThemeMode.Light)]
	[InlineData(ThemeMode.Dark)]
	public void Error_text_stays_readable_on_all_editor_surfaces(ThemeMode mode)
	{
		var p = Theme.PaletteFor(mode);
		foreach (var surface in new[] { p.Canvas, p.Surface, p.SurfaceRaised, p.SurfaceSunken })
			Assert.True(Contrast(p.FailFg, surface) >= 4.5,
				$"FailFg on {surface} is {Contrast(p.FailFg, surface):F2}:1");
	}

	[Theory]
	[InlineData(ThemeMode.Light)]
	[InlineData(ThemeMode.Dark)]
	public void Accent_carries_white_or_canvas_button_text(ThemeMode mode)
	{
		var p = Theme.PaletteFor(mode);
		var onAccent = p.IsDark ? p.Canvas : System.Drawing.Color.White;
		Assert.True(Contrast(onAccent, p.Accent) >= 4.5,
			$"Button text on Accent is {Contrast(onAccent, p.Accent):F2}:1");
	}

	[Fact]
	public void Mix_interpolates_and_clamps()
	{
		Assert.Equal(Color.Black.ToArgb(), Theme.Mix(Color.Black, Color.White, 0).ToArgb());
		Assert.Equal(Color.White.ToArgb(), Theme.Mix(Color.Black, Color.White, 1).ToArgb());
		Assert.Equal(Color.White.ToArgb(), Theme.Mix(Color.Black, Color.White, 5).ToArgb());
		var mid = Theme.Mix(Color.Black, Color.White, 0.5);
		Assert.InRange(mid.R, 126, 129);
	}

	// WCAG 2.1 relative luminance contrast ratio.
	private static double Contrast(Color a, Color b)
	{
		double la = Luminance(a), lb = Luminance(b);
		return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
	}

	private static double Luminance(Color c)
	{
		static double Channel(int v)
		{
			double s = v / 255.0;
			return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
		}
		return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
	}
}
