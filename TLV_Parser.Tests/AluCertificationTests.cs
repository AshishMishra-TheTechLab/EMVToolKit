using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// Certification on an ALU: the ALU is rebuilt as prepared data (FCI, records,
// PSE, DGI 8000 from the keys the typed IMK derives) and the same checks run.
// Synthetic ALU from AluTests (test PAN, synthetic IMK).
public class AluCertificationTests
{
	private const string Imk = "0123456789ABCDEFFEDCBA9876543210";

	private static AluFile Alu()
	{
		Assert.True(AluFile.TryParse(AluTests.Build(), out var alu, out var error), error);
		return alu;
	}

	private static CardImage Image(string xemv)
	{
		var p = new EmvTlvParser();
		return CardImage.Build(p.ParseEmvData(xemv), p.Scheme);
	}

	[Fact]
	public void An_alu_becomes_prepared_data_with_records_fci_pse_and_keys()
	{
		var typed = new KeyProfile { ImkAc = Imk, ImkSmi = Imk, ImkSmc = Imk };
		var perso = AluPerso.ToXemv(Alu(), null, typed);
		var img = Image(perso.Xemv);

		Assert.True(perso.HasKeys);
		Assert.Equal("A0000000031010", img.Aid);
		Assert.Equal("4761340000000019", img.PanDigits);
		Assert.Equal(2, img.Records.Count);                 // SFI 1 records 1 and 2 (no AFL known)
		Assert.True(img.HasPse);
		Assert.Equal(96, img.First("8000")!.Length);
		Assert.Contains(perso.Notes, n => n.Contains("No AFL"));
	}

	[Fact]
	public void The_key_checks_pass_on_an_alu_with_the_right_imk_and_fail_with_another()
	{
		var good = CertificationEngine.RunAll(Image(AluPerso.ToXemv(Alu(), null, new KeyProfile { ImkAc = Imk, ImkSmi = Imk, ImkSmc = Imk }).Xemv),
			new CertificationOptions { Keys = new TestKeys { ImkAc = Imk, ImkSmi = Imk, ImkSmc = Imk, Method = EmvCrypto.AcMethod.VisaCvn18, Label = "t" } });
		Assert.Equal(CheckStatus.Pass, good.Single(r => r.Id == "K-01").Status);

		const string Other = "FEDCBA98765432100123456789ABCDEF";
		var perso = AluPerso.ToXemv(Alu(), null, new KeyProfile { ImkAc = Other, ImkSmi = Other, ImkSmc = Other });
		Assert.False(perso.HasKeys);
		Assert.Contains(perso.Notes, n => n.Contains("were not all found"));
	}

	[Fact]
	public void The_certification_screen_runs_on_a_loaded_alu_and_never_shows_its_keys()
	{
		Exception? failure = null;
		var t = new Thread(() =>
		{
			try
			{
				using var form = new CertificationForm();
				form.LoadAlu(Alu(), "4761340000000019.alu");
				var box = (TextBox)typeof(CertificationForm).GetField("txtData", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
				Assert.Contains("476134", box.Text);
				Assert.DoesNotContain("4761340000000019", box.Text);
				Assert.DoesNotContain(EmvCrypto.DeriveMasterKey("4761340000000019", "01", Imk), box.Text);
				Assert.True(form.Image == null);
			}
			catch (Exception ex) { failure = ex; }
		});
		t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}
}
