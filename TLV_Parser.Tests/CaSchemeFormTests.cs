using System.Reflection;
using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Maal and Jaywan use the Visa CA generation logic, so on the real CA form the
// Service Identifier must be live for them and the full Generate path must run.
public class CaSchemeFormTests
{
	private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;

	private static T Get<T>(object form, string field) where T : class =>
		(T)form.GetType().GetField(field, F)!.GetValue(form)!;

	private static void OnSta(Action body)
	{
		Exception? failure = null;
		var t = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	[Theory]
	[InlineData("Visa",       true)]
	[InlineData("UnionPay",   true)]
	[InlineData("Maal",       true)]
	[InlineData("Jaywan",     true)]
	[InlineData("MasterCard", false)]
	[InlineData("Himyan",     false)]
	public void Service_identifier_is_enabled_only_for_Visa_format_schemes(string scheme, bool enabled)
	{
		OnSta(() =>
		{
			using var form = new CaCreatorForm();
			var combo = Get<ComboBox>(form, "cboScheme");
			combo.SelectedIndex = combo.Items.IndexOf(scheme);

			Assert.Equal(enabled, Get<TextBox>(form, "txtServiceId").Enabled);
		});
	}

	[Theory]
	[InlineData("Maal",   "A000000941")]
	[InlineData("Jaywan", "A000000912")]
	public void Generate_button_produces_a_verifiable_Visa_format_CA(string scheme, string rid)
	{
		OnSta(() =>
		{
			using var form = new CaCreatorForm();
			var combo = Get<ComboBox>(form, "cboScheme");
			combo.SelectedIndex = combo.Items.IndexOf(scheme);

			Assert.Equal(rid, Get<TextBox>(form, "txtRid").Text);   // RID follows the scheme
			Get<TextBox>(form, "txtLength").Text = "1024";
			Get<TextBox>(form, "txtCaIndex").Text = "04";
			Get<TextBox>(form, "txtExpiry").Text = "1230";
			Get<TextBox>(form, "txtServiceId").Text = "0101";

			typeof(CaCreatorForm).GetMethod("BtnGenerate_Click", F)!
				.Invoke(form, new object[] { form, EventArgs.Empty });

			string output = Get<RichTextBox>(form, "txtOutput").Text;
			Assert.DoesNotContain("not implemented", output, StringComparison.OrdinalIgnoreCase);

			// The generated record is what Save Record writes: parse it back and verify it.
			object lastCa = typeof(CaCreatorForm).GetField("_lastCa", F)!.GetValue(form)!;
			Assert.NotNull(lastCa);
			string finalHex = (string)lastCa.GetType().GetField("FinalHex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(lastCa)!;
			string fileName = (string)lastCa.GetType().GetField("FileName", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(lastCa)!;

			var parsed = CaRecordParser.Parse(Convert.FromHexString(finalHex));
			Assert.Equal("Visa", parsed.Format);
			Assert.Equal(rid, parsed.Rid);
			Assert.Equal("04", parsed.CaIndex);
			Assert.Equal("01010000", parsed.ServiceId);   // padded to 8, as for Visa
			Assert.Equal("1230", parsed.Expiry);
			Assert.True(parsed.Verified, string.Join(" | ", parsed.Problems));
			Assert.Equal("01010000.V04", fileName);
		});
	}
}
