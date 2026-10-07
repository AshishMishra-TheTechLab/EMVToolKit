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
				new[] { "Parser", "Compare", "CA", "IPK", "Certification", "Data Validation", "Card Reader" },
				tabs.TabPages.Cast<TabPage>().Select(p => p.Text.Trim()).ToArray());

			Assert.IsType<CaCreatorForm>(tabs.TabPages[2].Controls[0]);
			Assert.IsType<IpkSigningForm>(tabs.TabPages[3].Controls[0]);
			Assert.IsType<CertificationForm>(tabs.TabPages[4].Controls[0]);
			Assert.IsType<CardReaderForm>(tabs.TabPages[6].Controls[0]);
		});
	}

	[Fact]
	public void Tools_menu_shortcuts_follow_the_tab_order()
	{
		OnSta(() =>
		{
			using var form = new Form1();
			var tools = form.MainMenuStrip!.Items.Cast<ToolStripMenuItem>().First(i => i.Text == "&Tools");
			var go = tools.DropDownItems.OfType<ToolStripMenuItem>()
				.Where(i => i.Text!.StartsWith("Go to"))
				.ToDictionary(i => i.Text!.Replace("&", ""), i => i.ShortcutKeys);

			Assert.Equal(Keys.Control | Keys.D3, go["Go to CA Tab"]);
			Assert.Equal(Keys.Control | Keys.D4, go["Go to IPK Tab"]);
			Assert.Equal(Keys.Control | Keys.D5, go["Go to Certification Tab"]);
			Assert.Equal(Keys.Control | Keys.D6, go["Go to Data Validation Tab"]);
			Assert.Equal(Keys.Control | Keys.D7, go["Go to Card Reader Tab"]);
		});
	}
}
