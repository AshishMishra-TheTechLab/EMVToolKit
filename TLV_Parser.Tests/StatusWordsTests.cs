using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The status-word table and the Status Words screen.
public class StatusWordsTests
{
	private static void OnSta(Action body)
	{
		Exception? failure = null;
		var t = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
		t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
		if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
	}

	[Fact]
	public void Exact_codes_patterns_and_unknown_codes_are_explained()
	{
		var w = StatusWords.Find("6988")!;
		Assert.Contains("wrong MAC", w.Meaning);
		Assert.Contains("IMK-SMI", w.Action);
		Assert.Equal(StatusWords.CheckError, w.Category);
		Assert.Equal("63CX", StatusWords.Find("63C2")!.Code);
		Assert.Equal("Verification failed; 2 tries remaining (counter).", StatusWords.Explain(StatusWords.Find("63C2")!, "63C2"));
		Assert.Equal("61XX", StatusWords.Find("6110")!.Code);
		Assert.Equal("6CXX", StatusWords.Find("6c1A")!.Code);
		Assert.Contains("SW2 is card-specific", StatusWords.Find("69F0")!.Meaning);   // not in the table: class of SW1
		Assert.Equal("Unknown", StatusWords.Find("1234")!.Category);
		Assert.Null(StatusWords.Find("69"));
		Assert.Equal(StatusWords.All.Count, StatusWords.All.Select(x => x.Code).Distinct().Count());   // no duplicate entries
		Assert.All(StatusWords.All, x => Assert.True(x.Meaning.Length > 0 && x.Action.Length > 0, x.Code));
	}

	[Fact]
	public void The_reader_trace_uses_the_same_table()
	{
		Assert.Equal("OK", EmvCardReader.SwText("9000"));
		Assert.Equal("incorrect secure messaging data objects (wrong MAC)", EmvCardReader.SwText("6988"));
		Assert.Equal("verification failed, 1 tries left", EmvCardReader.SwText("63C1"));
		Assert.Equal("file or application not found", EmvCardReader.SwText("6A82"));
	}

	[Fact]
	public void The_screen_shows_the_details_of_the_typed_status_word_and_filters_the_list()
	{
		OnSta(() =>
		{
			using var screen = new StatusWordsScreen();
			Assert.Equal(StatusWords.All.Count, screen.ListedCount);
			screen.Type("6988");
			Assert.Equal("Incorrect secure messaging data objects (wrong MAC).", screen.MeaningText);
			Assert.Contains("MAC in the command does not verify", screen.CauseText);
			Assert.Equal(1, screen.ListedCount);
			screen.Type("69");
			Assert.Contains("Keep typing", screen.MeaningText);
			Assert.True(screen.ListedCount > 5);
			screen.Type("63 C1");
			Assert.Equal("Verification failed; 1 tries remaining (counter).", screen.MeaningText);
		});
	}
}
