using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Issuer script MAC input: EMV order (header || ATC || ARQC || data) by
// default; the tool's earlier order (ATC || ARQC || header || data) on request.
public class ScriptMacOrderTests
{
	[Fact]
	public void The_EMV_order_puts_the_command_header_first()
	{
		Assert.Equal("8424000008" + "0012" + "1122334455667788" + "AABB", EmvCrypto.ScriptMacInput("8424000008", "0012", "1122334455667788", "AABB", EmvCrypto.ScriptMacOrder.Emv));
		Assert.Equal("0012" + "1122334455667788" + "8424000008" + "AABB", EmvCrypto.ScriptMacInput("8424000008", "0012", "1122334455667788", "AABB", EmvCrypto.ScriptMacOrder.Legacy));
		Assert.Equal(EmvCrypto.ScriptMacOrder.Emv, new LiveTransactionOptions().ScriptMacOrder);
	}

	[Fact]
	public void The_simulator_passes_when_host_and_card_use_the_same_order()
	{
		var img = SimCard();
		var keys = new TestKeys { ImkAc = Imk, ImkSmi = Imk, ImkSmc = Imk, Method = EmvCrypto.AcMethod.EmvCsk };
		Assert.All(TransactionSimulator.Run(img, keys), r => Assert.True(r.Status == CheckStatus.Pass, $"{r.Id}: {r.Summary}"));
		var legacy = new TestKeys { ImkAc = Imk, ImkSmi = Imk, ImkSmc = Imk, Method = EmvCrypto.AcMethod.EmvCsk, ScriptMacOrder = EmvCrypto.ScriptMacOrder.Legacy };
		Assert.All(TransactionSimulator.Run(img, legacy), r => Assert.True(r.Status == CheckStatus.Pass, $"{r.Id}: {r.Summary}"));
	}

	[Fact]
	public void A_card_expecting_the_EMV_order_rejects_a_script_MACed_in_the_legacy_order()
	{
		var emv = LiveTransactionTestsAccess.RunScript(EmvCrypto.ScriptMacOrder.Emv);
		Assert.True(emv.ScriptSent && emv.ScriptAccepted, string.Join("\n", emv.Summary));

		var legacy = LiveTransactionTestsAccess.RunScript(EmvCrypto.ScriptMacOrder.Legacy);
		Assert.True(legacy.ScriptSent);
		Assert.False(legacy.ScriptAccepted);                                     // 6982: security status not satisfied
		Assert.Contains(legacy.Summary, s => s.Contains("other order", StringComparison.OrdinalIgnoreCase) || s.Contains("legacy", StringComparison.OrdinalIgnoreCase));
	}

	[Fact]
	public void The_selection_box_offers_the_legacy_order_when_a_script_is_offered()
	{
		using var dlg = new TransactionPlanForm("Scripted", new LiveTransactionOptions { ImkAc = Imk, Script = ScriptChoice.PinUnblock }, "Auto", "PIN unblock", new PlanFacts());
		dlg.Set(new TransactionPlan { Script = true, LegacyScriptMac = true });
		Assert.True(dlg.Validate(), dlg.Problem);
		var keys = new LiveTransactionOptions();
		dlg.Plan.ApplyTo(keys);
		Assert.Equal(EmvCrypto.ScriptMacOrder.Legacy, keys.ScriptMacOrder);
	}

	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";
	private static CardImage SimCard()
	{
		string pan = "4761340000000019", psn = "01";
		string mk = EmvCrypto.DeriveMasterKey(pan, psn, Imk);
		static string T(string tag, string v) => Ber.Make(tag, v);
		string rec = T("5A", pan) + T("5F34", psn) + T("5F24", "301231") + T("8C", "9F02069F03069F1A0295055F2A029A039C019F3704") + T("8D", "8A029F02069F03069F1A0295055F2A029A039C019F3704");
		static string D(string dgi, string v) => dgi + (v.Length / 2).ToString("X2") + v;
		string perso = "XEMV" + D("9102", T("84", "A0000000031010")) + "~" + D("9104", T("82", "1800") + T("94", "08010100")) + "~" + D("0101", T("70", rec)) + "~" + D("8000", mk + mk + mk);
		var p = new EmvTlvParser();
		return CardImage.Build(p.ParseEmvData(perso), p.Scheme);
	}
}
