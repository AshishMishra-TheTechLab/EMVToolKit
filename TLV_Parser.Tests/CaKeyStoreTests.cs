using System.Reflection;
using TLV_Parser;
using Xunit;

namespace TLV_Parser.Tests;

// The shipped dictionary holds the schemes' published test CA keys; the user
// layer holds additions. Lookup is by RID + index, as the card carries them.
public class CaKeyStoreTests
{
	private static string Shipped => Path.Combine(AppContext.BaseDirectory, "ca-keys.json");
	private static string TempUser() => Path.Combine(Path.GetTempPath(), "tlv_tests_" + Guid.NewGuid().ToString("N"), "ca-keys.json");

	[Fact]
	public void Shipped_dictionary_loads_and_every_key_matches_its_printed_SHA1()
	{
		var store = CaKeyStore.Load(Shipped, TempUser());

		Assert.Null(store.LoadError);
		Assert.Equal(6, store.Shipped.Count);   // 1984-bit keys only
		Assert.All(store.Shipped, e => Assert.Equal(1984, e.Bits));
		foreach (var e in store.Shipped)
		{
			Assert.Equal(e.Modulus.Length * 4, e.Bits);
			Assert.Equal(e.Sha1, e.ComputeSha1());                 // SHA-1(RID || index || modulus || exp)
			Assert.True(HexUtil.IsHex(e.Modulus));
		}
	}

	[Theory]
	[InlineData("A000000003", "94", "Visa", 1984)]
	[InlineData("A000000004", "EF", "MasterCard", 1984)]
	[InlineData("A000000004", "F5", "MasterCard", 1984)]
	[InlineData("A000000333", "04", "UnionPay", 1984)]
	[InlineData("A000000333", "85", "UnionPay", 1984)]
	public void Well_known_test_keys_are_found_by_RID_and_index(string rid, string index, string scheme, int bits)
	{
		var e = CaKeyStore.Load(Shipped, TempUser()).Find(rid, index);
		Assert.NotNull(e);
		Assert.Equal(scheme, e!.Scheme);
		Assert.Equal(bits, e.Bits);
	}

	[Fact]
	public void Lookup_accepts_a_full_AID_and_is_case_insensitive()
	{
		var store = CaKeyStore.Load(Shipped, TempUser());
		Assert.NotNull(store.Find("a0000000031010", "94"));
		Assert.Null(store.Find("A000000003", "00"));
		Assert.Null(store.Find(null, "92"));
	}

	[Fact]
	public void Added_keys_persist_in_the_user_file_and_override_shipped_ones()
	{
		string user = TempUser();
		var store = CaKeyStore.Load(Shipped, user);
		string modulus = string.Concat(Enumerable.Repeat("B1", 128));   // 1024-bit, synthetic

		var added = store.Add("Maal", "A000000941", "04", modulus, "03", "unit test");
		Assert.True(File.Exists(user));
		Assert.Equal("user", added.Type);
		Assert.Equal(1024, added.Bits);

		// A fresh load sees it, and a user key with a shipped RID+index wins.
		var again = CaKeyStore.Load(Shipped, user);
		Assert.Equal(modulus, again.Find("A000000941", "04")!.Modulus);
		again.Add("Visa", "A000000003", "94", modulus, "03", "override");
		Assert.Equal("user", CaKeyStore.Load(Shipped, user).Find("A000000003", "94")!.Type);

		Assert.True(again.Remove("A000000941", "04"));
		Assert.Null(CaKeyStore.Load(Shipped, user).Find("A000000941", "04"));
		Assert.False(again.Remove("A000000004", "EF"));   // shipped keys cannot be removed
	}

	[Theory]
	[InlineData("A00000003", "92")]     // RID too short
	[InlineData("A000000003", "ZZ")]    // index not hex (a single digit like "9" is padded to "09")
	public void Invalid_entries_are_refused(string rid, string index)
	{
		var store = CaKeyStore.Load(Shipped, TempUser());
		Assert.Throws<ArgumentException>(() => store.Add("Visa", rid, index, string.Concat(Enumerable.Repeat("B1", 128)), "03", ""));
	}
}
