using System.Drawing;
using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Switching the palette is process-wide, so these run alone.
[CollectionDefinition("ThemeSwitch", DisableParallelization = true)]
public class ThemeSwitchCollection { }

[Collection("ThemeSwitch")]
public class ThemeSwitchTests
{
	private const string Xemv = "XEMV9102" + "0D" + "A50B500956495341204445424954";

	private static void OnSta(Action body)
	{
		Exception? failure = null;
		var t = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
		t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	private static IEnumerable<Control> All(Control root)
	{
		foreach (Control c in root.Controls) { yield return c; foreach (var d in All(c)) yield return d; }
	}

	// The distinct text colours in the box: one means the syntax colours were wiped.
	private static HashSet<int> Colours(RichTextBox box)
	{
		var seen = new HashSet<int>();
		for (int i = 0; i < box.TextLength; i += 3)
		{
			box.Select(i, 1);
			seen.Add(box.SelectionColor.ToArgb());
		}
		return seen;
	}

	[Fact]
	public void The_parsed_output_keeps_its_syntax_colours_through_dark_and_back_to_light()
	{
		OnSta(() =>
		{
			var before = Theme.Mode;
			try
			{
				Theme.Mode = ThemeMode.Light;
				using var form = new Form1();
				var input = (TextBox)typeof(Form1).GetField("txtInput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
				var output = (RichTextBox)typeof(Form1).GetField("txtOutput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
				input.Text = Xemv;
				typeof(Form1).GetMethod("BtnParse_Click", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(form, new object?[] { form, EventArgs.Empty });
				Assert.True(output.TextLength > 0, "the sample data parses");
				var light = Colours(output);
				Assert.True(light.Count > 2, "the parser colours its output");

				Theme.Mode = ThemeMode.Dark;
				var dark = Colours(output);
				Assert.True(dark.Count > 2, "dark mode keeps several syntax colours");
				Assert.DoesNotContain(Color.Black.ToArgb(), dark);
				Assert.NotEqual(light, dark);                                  // redrawn in the dark palette

				Theme.Mode = ThemeMode.Light;
				Assert.Equal(light, Colours(output));                         // back to exactly the light colours
			}
			finally { Theme.Mode = before; }
		});
	}
}
