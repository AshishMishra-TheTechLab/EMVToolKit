using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Phase 3: the simulated card built from prepared data, driven by a simulated
// terminal and issuer host holding the test IMKs. Synthetic card and keys.
public class TransactionSimulatorTests
{
	private const string Pan = "4761340000000019", Psn = "01";
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private const string OtherImk = "FEDCBA98765432100123456789ABCDEF";

	private static string T(string tag, string v) => tag + HexUtil.BerLength(v.Length / 2) + v;
	private static string D(string dgi, string v) => dgi + HexUtil.BerLength(v.Length / 2) + v;

	private static string Perso(string imk = Imk)
	{
		string rec1 = T("5A", Pan) + T("5F24", "301231") + T("5F34", Psn) + T("57", Pan + "D3012201" + "10000312" + "00000F") + T("5F30", "0201") +
			T("5F28", "0784") + T("9F42", "0784") +
			T("8C", "9F02069F03069F1A0295055F2A029A039C019F3704") + T("8D", "8A029F3704") +
			T("8E", "000000000000000041031F03") + T("9F0D", "0000000000") + T("9F0E", "0000000000") + T("9F0F", "0000000000");
		string fci = T("84", "A0000000031010") + T("A5", T("9F38", "9F66049F02069F37049F1A02"));
		string gpo = T("82", "1800") + T("94", "08010100");
		string keys = string.Concat(Enumerable.Repeat(EmvCrypto.DeriveMasterKey(Pan, Psn, imk), 3));
		return "XEMV" + D("9102", fci) + "~" + D("9104", gpo) + "~" + D("0101", T("70", rec1)) + "~" + "800030" + keys;
	}

	private static (CardImage img, List<CheckResult> results) Run(string perso, string hostImk = Imk, string cvn = "18")
	{
		var p = new EmvTlvParser
		{
			Catalog = TagCatalog.Load(Path.Combine(AppContext.BaseDirectory, "TagCatalog"), Path.Combine(AppContext.BaseDirectory, "schemes.json"))
		};
		var img = CardImage.Build(p.ParseEmvData(perso), p.Scheme);
		var keys = TestKeys.Parse($"IMK_AC = {hostImk}\nCVN = {cvn}\n");
		return (img, TransactionSimulator.Run(img, keys));
	}

	private static CheckResult Get(List<CheckResult> r, string id) => r.Single(x => x.Id == id);

	[Theory]
	[InlineData("10")]
	[InlineData("18")]
	[InlineData("CSK")]
	[InlineData("MCHIP")]
	public void Every_scenario_passes_on_a_correctly_keyed_card(string cvn)
	{
		var (_, r) = Run(Perso(), cvn: cvn);

		Assert.Equal(10, r.Count);
		foreach (var c in r)
			Assert.True(c.Status == CheckStatus.Pass, $"{c.Id} [{cvn}]: {c.Summary}\n{string.Join("\n", c.Evidence)}");
	}

	[Fact]
	public void Trace_shows_the_full_command_list_like_a_real_terminal()
	{
		var t01 = Get(Run(Perso()).results, "T-01");
		string all = string.Join("\n", t01.Evidence);

		Assert.Contains("> GPO", all);
		Assert.Contains("> READ RECORD 1/1", all);
		Assert.Contains("> GENERATE AC (ARQC)", all);
		Assert.Contains("> EXTERNAL AUTH (ARC 00)", all);
		Assert.Contains("> GENERATE AC 2 (TC)", all);
		Assert.Contains("card: CID 80", all);
		Assert.Contains("→ AC", all);
		Assert.Contains(" OK", all);
		Assert.Contains("ARPC OK", all);
	}

	[Fact]
	public void Card_keyed_under_a_different_IMK_is_rejected_by_the_host_on_the_first_cryptogram()
	{
		var (_, r) = Run(Perso(imk: OtherImk));

		var t01 = Get(r, "T-01");
		Assert.Equal(CheckStatus.Fail, t01.Status);
		Assert.Contains("does not derive from the IMK-AC", t01.Summary);
		Assert.Contains(t01.Evidence, e => e.Contains("MISMATCH"));
		// Everything that needs a verified ARQC fails the same way; nothing passes by accident.
		Assert.DoesNotContain(r, c => c.Status == CheckStatus.Pass);
	}

	[Fact]
	public void Decline_scenario_ends_in_an_AAC_and_wrong_ARPC_is_detected()
	{
		var (_, r) = Run(Perso());
		Assert.Contains(Get(r, "T-02").Evidence, e => e.Contains("GENERATE AC 2 (AAC)"));
		Assert.Contains(Get(r, "T-05").Evidence, e => e.Contains("ARPC WRONG"));
		Assert.Contains(Get(r, "T-05").Evidence, e => e.Contains("CID 00"));
	}

	[Fact]
	public void Scripts_use_session_keys_from_the_ARQC_and_a_bad_MAC_is_refused()
	{
		var (_, r) = Run(Perso());
		Assert.Contains(Get(r, "T-06").Evidence, e => e.Contains("PIN CHANGE → new PIN ****"));
		Assert.Contains(Get(r, "T-07").Evidence, e => e.Contains("PIN blocked after 3 wrong attempts"));
		Assert.Contains(Get(r, "T-08").Evidence, e => e.Contains("< 6985"));
		Assert.Contains(Get(r, "T-09").Evidence, e => e.Contains("PUT DATA 9F14 = 05"));
		Assert.Contains(Get(r, "T-10").Evidence, e => e.Contains("MAC WRONG"));
	}

	[Fact]
	public void Simulated_card_answers_like_a_card()
	{
		var (img, _) = Run(Perso());
		var card = new SimulatedCard(img, EmvCrypto.AcMethod.VisaCvn18, "12345678");

		string gpo = card.Gpo();
		Assert.StartsWith("80", gpo);
		Assert.EndsWith("9000", gpo);
		Assert.Contains("1800" + "08010100", gpo);
		Assert.Equal(1, card.Atc);

		Assert.EndsWith("9000", card.ReadRecord(1, 1));
		Assert.Equal("6A83", card.ReadRecord(1, 2));               // no such record
		Assert.Equal("6985", card.ExternalAuthenticate("00"));    // no ARQC yet
		Assert.Equal("63C2", card.Verify("240000FFFFFFFFFF"));    // wrong PIN, 2 tries left
	}

	[Fact]
	public void Without_key_data_the_simulation_is_not_run()
	{
		string noKeys = Perso().Substring(0, Perso().IndexOf("~800030"));
		var (_, r) = Run(noKeys);
		Assert.Single(r);
		Assert.Equal(CheckStatus.NotRun, r[0].Status);
	}
}
