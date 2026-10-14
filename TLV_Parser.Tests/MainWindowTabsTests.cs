using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

public class MainWindowTabsTests
{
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
	public void Tabs_are_named_and_ordered_with_IPK_next_to_CA()
	{
		OnSta(() =>
		{
			using var form = new Form1();
			var tabs = All(form).OfType<TabControl>().First();

			Assert.Equal(
				new[] { "Parser", "Compare", "CA", "IPK", "Certification", "Data Validation", "Card Reader", "Schemes", "Issuer Keys", "CA Keys", "Status Words", "Glossary" },
				tabs.TabPages.Cast<TabPage>().Select(p => p.Text.Trim()).ToArray());

			Assert.IsType<CaCreatorForm>(tabs.TabPages[2].Controls[0]);
			Assert.IsType<IpkSigningForm>(tabs.TabPages[3].Controls[0]);
			Assert.IsType<CertificationForm>(tabs.TabPages[4].Controls[0]);
			Assert.IsType<CardReaderForm>(tabs.TabPages[6].Controls[0]);
		});
	}

	[Fact]
	public void Screens_are_chosen_from_the_Screens_menu_with_no_tab_strip()
	{
		OnSta(() =>
		{
			using var form = new Form1();
			var screens = form.MainMenuStrip!.Items.Cast<ToolStripMenuItem>().First(i => i.Text == "&Screens");
			var items = screens.DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Enabled).ToDictionary(i => i.Text!, i => i);
			Assert.Equal(Keys.Control | Keys.D3, items["CA"].ShortcutKeys);
			Assert.Equal(Keys.Control | Keys.D4, items["IPK"].ShortcutKeys);
			Assert.Equal(Keys.Control | Keys.D5, items["Certification"].ShortcutKeys);
			Assert.Equal(Keys.Control | Keys.D6, items["Data Validation"].ShortcutKeys);
			Assert.Equal(Keys.Control | Keys.D7, items["Card Reader"].ShortcutKeys);

			var host = All(form).OfType<ScreenHost>().Single();
			Assert.Equal(TabAppearance.FlatButtons, host.Appearance);   // the header row is suppressed
			items["Card Reader"].PerformClick();
			Assert.Equal("Card Reader", form.CurrentScreenTitle);
			Assert.True(items["Card Reader"].Checked);
			Assert.False(items["Parser"].Checked);
			Assert.DoesNotContain(form.MainMenuStrip.Items.Cast<ToolStripMenuItem>().First(i => i.Text == "&Tools").DropDownItems.OfType<ToolStripMenuItem>(), i => i.Text!.StartsWith("Go to"));
		});
	}
}
