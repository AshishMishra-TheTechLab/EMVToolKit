using System.Reflection;
using System.Windows.Forms;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Changing the scheme on the IPK tab must empty every text box, so values
// typed for one scheme never carry over to another.
public class IpkSchemeChangeTests
{
	private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;

	private static T Get<T>(object form, string field) where T : class =>
		(T)form.GetType().GetField(field, F)!.GetValue(form)!;

	// WinForms controls must live on an STA thread.
	private static void OnSta(Action body)
	{
		Exception? failure = null;
		var t = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	private static void SelectScheme(ComboBox combo, string name) =>
		combo.SelectedIndex = combo.Items.IndexOf(name);

	[Fact]
	public void Create_mode_clears_every_text_box_when_the_scheme_changes()
	{
		OnSta(() =>
		{
			using var form = new IpkSigningForm();
			var scheme = Get<ComboBox>(form, "cboCreateScheme");

			SelectScheme(scheme, "Visa");
			Get<TextBox>(form, "txtBin").Text = "413200";
			Get<TextBox>(form, "txtCreateExpiry").Text = "1230";
			Get<TextBox>(form, "txtIpkLength").Text = "1408";
			Get<TextBox>(form, "txtCreateCaIndex").Text = "04";
			Get<TextBox>(form, "txtTracking").Text = "123456";
			Get<TextBox>(form, "txtServiceId").Text = "A0B0C0D0";
			Get<RichTextBox>(form, "txtOutput").Text = "previous result";

			SelectScheme(scheme, "MasterCard");

			foreach (var name in new[] { "txtBin", "txtCreateExpiry", "txtIpkLength",
										 "txtCreateCaIndex", "txtTracking", "txtServiceId" })
				Assert.True(Get<TextBox>(form, name).Text == "", $"{name} was not cleared");
			Assert.Equal("", Get<RichTextBox>(form, "txtOutput").Text);

			// RID is not left blank: it is re-applied from the new scheme.
			Assert.Equal("A000000004", Get<TextBox>(form, "txtCreateRid").Text);
		});
	}

	[Fact]
	public void Create_mode_reapplies_scheme_defaults_after_clearing()
	{
		OnSta(() =>
		{
			using var form = new IpkSigningForm();
			var scheme = Get<ComboBox>(form, "cboCreateScheme");

			SelectScheme(scheme, "MasterCard");
			Get<TextBox>(form, "txtBin").Text = "512970";

			SelectScheme(scheme, "Maal");

			Assert.Equal("", Get<TextBox>(form, "txtBin").Text);
			Assert.Equal("A000000941", Get<TextBox>(form, "txtCreateRid").Text);
			Assert.True(Get<TextBox>(form, "txtTracking").Enabled);
			Assert.Equal("", Get<TextBox>(form, "txtTracking").Text);
			// A customised Service ID is dropped and the default comes back.
			Assert.Equal("10100000", Get<TextBox>(form, "txtServiceId").Text);
		});
	}

	[Fact]
	public void Create_mode_drops_the_previous_request_so_Export_cannot_write_it()
	{
		OnSta(() =>
		{
			using var form = new IpkSigningForm();
			var scheme = Get<ComboBox>(form, "cboCreateScheme");
			SelectScheme(scheme, "Visa");

			var last = typeof(IpkSigningForm).GetField("_lastRequest", F)!;
			last.SetValue(form, new IpkRequestResult { Scheme = "Visa" });

			SelectScheme(scheme, "Jaywan");

			Assert.Null(last.GetValue(form));
		});
	}

	[Fact]
	public void Sign_mode_clears_every_text_box_when_the_scheme_changes()
	{
		OnSta(() =>
		{
			using var form = new IpkSigningForm();
			var scheme = Get<ComboBox>(form, "cboScheme");

			SelectScheme(scheme, "Visa");
			Get<TextBox>(form, "txtRequestPath").Text = @"C:\requests\sample.inp";
			Get<TextBox>(form, "txtCaKeyPath").Text = @"C:\keys\ca_keypair_04.txt";
			Get<TextBox>(form, "txtCaIndex").Text = "04";
			Get<RichTextBox>(form, "txtOutput").Text = "previous result";

			SelectScheme(scheme, "MasterCard");

			foreach (var name in new[] { "txtRequestPath", "txtCaKeyPath", "txtCaIndex" })
				Assert.True(Get<TextBox>(form, name).Text == "", $"{name} was not cleared");
			Assert.Equal("", Get<RichTextBox>(form, "txtOutput").Text);
		});
	}
}
