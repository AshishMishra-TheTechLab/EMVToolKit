using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The settings screens: schemes saved to the user's folder, issuer key
// profiles stored encrypted and picked by BIN, the CA and Glossary screens,
// all reachable from the Screens menu.
[Collection("SchemeFolder")]
public class SettingsScreensTests
{
	private static void OnSta(Action body)
	{
		Exception? failure = null;
		var t = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
		t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	private static string TempDir() { string d = Path.Combine(Path.GetTempPath(), "tlv_settings_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

	[Fact]
	public void A_scheme_saved_on_the_Schemes_screen_is_written_to_the_user_folder_and_used_at_once()
	{
		string old = TagCatalog.UserDirectory, dir = TempDir();
		try
		{
			OnSta(() =>
			{
				TagCatalog.UserDirectory = dir;
				TagCatalog.Reload();
				using var screen = new SchemesScreen();
				Assert.Contains("CPACE", screen.SchemeNames);
				screen.SetFields("City Pass", "", "F0000002020101", required: "57 9F10", tags: "DF70 = Trip counter\nDF71 = Zone list [binary]");
				Assert.True(screen.Save(), screen.StatusText);
				Assert.True(File.Exists(Path.Combine(dir, "city_pass.json")));
				var s = TagCatalog.Current.FindByAid("F0000002020101");
				Assert.NotNull(s);
				Assert.Equal("City Pass", s!.Name);
				Assert.Equal(new[] { "57", "9F10" }, s.RequiredContactless);
				Assert.Equal("Trip counter", TagCatalog.Current.ResolveName("DF70", s));
				Assert.Contains("City Pass", screen.SchemeNames);

				screen.SetFields("Broken", "A0000003", "");
				Assert.False(screen.Save());
				Assert.Contains("10 hex characters", screen.StatusText);
			});
		}
		finally { TagCatalog.UserDirectory = old; TagCatalog.Reload(); Directory.Delete(dir, true); }
	}

	[Fact]
	public void Key_profiles_are_stored_encrypted_and_picked_by_the_cards_BIN()
	{
		string dir = TempDir(), path = Path.Combine(dir, "keys.json");
		try
		{
			OnSta(() =>
			{
				var store = KeyProfileStore.Load(path);
				using var screen = new IssuerKeysScreen(store);
				screen.SetFields("Visa test", "476134", "0123456789ABCDEFFEDCBA9876543210", kmc: "404142434445464748494A4B4C4D4E4F");
				Assert.Contains("IMK-AC KCV 08D7B4", screen.KcvText);
				Assert.True(screen.Save(), screen.StatusText);
				string file = File.ReadAllText(path);
				Assert.DoesNotContain("0123456789ABCDEF", file);                   // DPAPI-protected on disk
				Assert.DoesNotContain("404142434445", file);
				Assert.Contains("dpapi:", file);

				var reloaded = KeyProfileStore.Load(path);
				var p = reloaded.ForPan("4761340000000019");
				Assert.NotNull(p);
				Assert.Equal("0123456789ABCDEFFEDCBA9876543210", p!.ImkAc);
				Assert.Equal("404142434445464748494A4B4C4D4E4F", p.Kmc);
				Assert.Null(reloaded.ForPan("5413330000000019"));

				screen.SetFields("Bad", "47", "0123");
				Assert.False(screen.Save());
			});
		}
		finally { Directory.Delete(dir, true); }
	}

	[Fact]
	public void The_card_reader_takes_the_issuer_keys_from_the_profile_matching_the_card()
	{
		string dir = TempDir(), path = Path.Combine(dir, "keys.json");
		try
		{
			OnSta(() =>
			{
				var store = KeyProfileStore.Load(path);
				store.Upsert(new KeyProfile { Name = "Visa test", Scheme = "Visa", Bins = new() { "476134" }, ImkAc = CdaAndLogTestsAccess.Imk });
				store.Save();
				var card = CardReaderTests.VisaContactless();
				using var form = new CardReaderForm { ListOverride = () => new[] { "Scripted reader" }, ConnectOverride = _ => card, KeyProfiles = store };
				form.FillKeyProfiles();
				form.SetIssuerKeys("", "", "");
				form.SelectKeyProfile("Auto: profile matching the card's BIN");
				form.RefreshReaders();
				form.ReadCard();
				Assert.Equal(CdaAndLogTestsAccess.Imk, form.TransactionOptions().ImkAc);   // filled from the profile
				form.SelectKeyProfile("Visa test");
				Assert.Equal("Visa test (Visa)", form.KeyProfileChoice);
			});
		}
		finally { Directory.Delete(dir, true); }
	}

	[Fact]
	public void The_settings_and_glossary_screens_are_on_the_Screens_menu()
	{
		OnSta(() =>
		{
			using var form = new Form1();
			var titles = form.Screens.Select(s => s.Title).ToList();
			foreach (var t in new[] { "Schemes", "Issuer Keys", "CA Keys", "Glossary" }) Assert.Contains(t, titles);
			form.ShowScreen("Issuer Keys");
			Assert.Equal("Issuer Keys", form.CurrentScreenTitle);
			var glossary = form.Screens.Single(s => s.Title == "Glossary").Page.Controls.OfType<GlossaryScreen>().Single();
			glossary.Search("tac");
			Assert.Equal(new[] { "TAC" }, glossary.Terms);                 // the term only, not words in the meanings
			glossary.Search("cryptogram");
			Assert.Equal(0, glossary.Count);
			glossary.Search("DA");
			Assert.Equal("DA", glossary.Terms.Count > 0 ? "DA" : "");
			Assert.All(glossary.Terms, t => Assert.Contains("DA", t, StringComparison.OrdinalIgnoreCase));
			Assert.Equal("DDA", glossary.Terms.First(t => t.Equals("DDA", StringComparison.OrdinalIgnoreCase)));
		});
	}
}
