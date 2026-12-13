using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

public class MainWindowTabsTests
{
	[Fact]
	public void Application_chooser_reserves_full_button_height()
	{
		OnSta(() =>
		{
			using var form = new ApplicationSelectionForm(new[]
			{
				new CardApplication("A0000000031010", "Visa"),
				new CardApplication("A0000000041010", "Mastercard")
			});
			form.CreateControl();
			var buttons = All(form).OfType<Button>().ToList();
			Assert.All(buttons, b => Assert.True(b.Height >= Theme.H.Default));
			Assert.True(form.ClientSize.Height >= 420);
		});
	}
	private static void OnSta(Action body)
	{
		Exception? failure = null;
		var t = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	private static IEnumerable<Control> All(Control root)
	{
		foreach (Control c in root.Controls) { yield return c; foreach (var d in All(c)) yield return d; }
	}

	[Fact]
	public void Screens_are_grouped_in_the_rail_order()
	{
		OnSta(() =>
		{
			using var form = new Form1();
			var tabs = All(form).OfType<TabControl>().First();

			// Pages follow the rail: the Data group, then keys, card, settings, help.
			Assert.Equal(
				new[] { "Parser", "Compare", "Data Validation", "ALU Viewer", "Profile Compare", "CA", "IPK", "Certification", "Card Reader", "Transaction", "Schemes", "Issuer Keys", "Issuer Setup", "CA Keys", "Status Words", "Glossary" },
				tabs.TabPages.Cast<TabPage>().Select(p => p.Text.Trim()).ToArray());

			Assert.IsType<DataValidatorForm>(tabs.TabPages[2].Controls[0]);
			Assert.IsType<AluScreen>(tabs.TabPages[3].Controls[0]);
			Assert.IsType<ProfileCompareScreen>(tabs.TabPages[4].Controls[0]);
			Assert.IsType<CaCreatorForm>(tabs.TabPages[5].Controls[0]);
			Assert.IsType<IpkSigningForm>(tabs.TabPages[6].Controls[0]);
			Assert.IsType<CertificationForm>(tabs.TabPages[7].Controls[0]);
			Assert.IsType<CardReaderForm>(tabs.TabPages[8].Controls[0]);
		});
	}

	[Fact]
	public void Screens_are_chosen_from_the_nav_rail_with_no_tab_strip()
	{
		OnSta(() =>
		{
			using var form = new Form1();

			// The Screens menu is gone: the rail carries the navigation now.
			Assert.DoesNotContain(form.MainMenuStrip!.Items.Cast<ToolStripMenuItem>(), i => i.Text == "&Screens");
			Assert.Single(All(form).OfType<NavRail>());

			var host = All(form).OfType<ScreenHost>().Single();
			Assert.Equal(TabAppearance.FlatButtons, host.Appearance);   // the header row is suppressed

			var screens = form.Screens.ToDictionary(s => s.Title);
			Assert.Equal(Keys.Control | Keys.D3, screens["CA"].Shortcut);
			Assert.Equal(Keys.Control | Keys.D4, screens["IPK"].Shortcut);
			Assert.Equal(Keys.Control | Keys.D5, screens["Certification"].Shortcut);
			Assert.Equal(Keys.Control | Keys.D6, screens["Data Validation"].Shortcut);
			Assert.Equal(Keys.Control | Keys.D7, screens["Card Reader"].Shortcut);

			form.ShowScreen("Card Reader");
			Assert.Equal("Card Reader", form.CurrentScreenTitle);
		});
	}

	[Fact]
	public void Each_screen_has_a_rail_glyph_and_a_readable_shortcut()
	{
		OnSta(() =>
		{
			using var form = new Form1();
			Assert.All(form.Screens, s =>
			{
				Assert.NotEmpty(s.Glyph);
				Assert.NotEmpty(s.ShortcutText);
			});
			Assert.Equal("Ctrl+1", form.Screens.First(s => s.Title == "Parser").ShortcutText);
			Assert.Equal("F1", form.Screens.First(s => s.Title == "Glossary").ShortcutText);
		});
	}
}
