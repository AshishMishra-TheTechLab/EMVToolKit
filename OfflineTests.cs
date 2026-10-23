using System.Text.RegularExpressions;

namespace TLV_Parser
{
	// One offline cryptography test and its verdict.
	public sealed class OfflineTestResult
	{
		public string Id = "", Name = "", Interface = "", Summary = "";
		public StageStatus Status;
		public string Label => $"{Name} ({Interface})";
	}

	// The offline cryptography tests, as the UL tool lists them: SDA, DDA, CDA,
	// CDA on the second GENERATE AC, and the ICC dynamic number. Each runs its
	// own transaction on the card and gets its own verdict.
	public static class OfflineTests
	{
		public static readonly IReadOnlyList<(string Id, string Name, string Description)> All = new[]
		{
			("SDA", "SDA", "Static data authentication: the signed static application data (93) recovers with the issuer key and its hash covers the records the AFL marks."),
			("DDA", "DDA", "Dynamic data authentication: INTERNAL AUTHENTICATE (or fDDA in the contactless GPO) signs the terminal's data with the ICC key."),
			("CDA", "CDA", "Combined DDA / AC: the first GENERATE AC is signed and the signature verifies with the ICC key."),
			("CDA2", "CDA on 2nd GEN AC", "The second GENERATE AC (after issuer authentication) is signed and the signature verifies. Needs the IMK-AC."),
			("IDN", "IDN", "ICC dynamic number: two signatures carry numbers of 2 to 8 bytes that differ from each other.")
		};

		public static string NameOf(string id) => All.Concat(CvvTests.All).FirstOrDefault(t => t.Id == id).Name ?? id;

		// Runs the selected tests in order on one card connection. Each test's
		// stages are named "<test> · <stage>" in one combined result.
		public static CardReadResult Run(ICardTransport card, ReadOptions opt, LiveTransactionOptions keys, TagCatalog catalog, IReadOnlyList<string> ids, Action<string>? onSection)
		{
			CardReadResult? combined = null;
			string iface = opt.Interface == ReadInterface.Contactless ? "contactless" : "contact";
			foreach (var id in All.Concat(CvvTests.All).Select(t => t.Id).Where(ids.Contains))
			{
				string name = NameOf(id);
				onSection?.Invoke($"PASS TEST {name} ({iface})");
				var (read, status, summary) = RunOne(id, card, opt, keys, catalog);
				iface = read.Interface.Length > 0 ? read.Interface : iface;
				var result = new OfflineTestResult { Id = id, Name = name, Interface = iface, Status = status, Summary = summary };
				onSection?.Invoke("PASS RESULT " + (status == StageStatus.Fail ? "FAIL" : status == StageStatus.Warn ? "WARN" : "PASS"));

				// A test the card does not support keeps only its verdict: the steps
				// of the attempt (an fDDA under "CDA", say) would only confuse.
				bool applicable = status != StageStatus.NotRun;
				if (combined == null)
				{
					combined = read;
					var own = combined.Stages.ToList();
					combined.Stages.Clear();
					if (applicable) foreach (var s in own) combined.Stages.Add(Prefixed(s, name));
					var trace = combined.Trace.ToList();
					combined.Trace.Clear();
					combined.Trace.Add($"════════ TEST {name.ToUpperInvariant()} ════════");
					foreach (var l in trace) combined.Trace.Add(l);
				}
				else
				{
					if (applicable) foreach (var s in read.Stages) combined.Stages.Add(Prefixed(s, name));
					combined.Trace.Add("");
					combined.Trace.Add($"════════ TEST {name.ToUpperInvariant()} ════════");
					foreach (var l in read.Trace) combined.Trace.Add(l);
					combined.Warnings.AddRange(read.Warnings.Select(w => $"{name}: {w}"));
				}
				combined.Stages.Add(new StageResult { Name = $"{name} · Test verdict", Status = status, Summary = summary });
				combined.OfflineTests.Add(result);
			}
			combined?.Checks.Clear();   // the tests carry their own verdicts; the validation checks belong to Read Card and transactions
			return combined ?? new CardReadResult();
		}

		// The tests run after a transaction on the same card: their stages, trace
		// and verdicts are added to the transaction's result, whose validation
		// checks stay (so the verdict matches Read Card).
		public static void AppendTo(CardReadResult target, CardReadResult tests)
		{
			target.Stages.AddRange(tests.Stages);
			target.OfflineTests.AddRange(tests.OfflineTests);
			target.Trace.Add("");
			target.Trace.AddRange(tests.Trace);
			target.Warnings.AddRange(tests.Warnings);
		}

		public static bool IsTestName(string name) => All.Concat(CvvTests.All).Any(t => t.Name == name);

		private static string Prefix(string lead, string summary) => summary.StartsWith(lead.Split(' ')[0] + " ", StringComparison.OrdinalIgnoreCase) ? summary : lead + summary;

		private static StageResult Prefixed(StageResult s, string name)
		{
			var p = new StageResult { Name = $"{name} · {s.Name}", Status = s.Status, Summary = s.Summary, Section = s.Section };
			p.Evidence.AddRange(s.Evidence);
			return p;
		}

		private static (CardReadResult Read, StageStatus Status, string Summary) RunOne(string id, ICardTransport card, ReadOptions opt, LiveTransactionOptions keys, TagCatalog catalog)
		{
			try
			{
				return id switch
				{
					"SDA" => Sda(card, opt, catalog),
					"DDA" => Dda(card, opt, catalog),
					"CDA" => Cda(card, opt, catalog),
					"CDA2" => CdaSecond(card, opt, keys, catalog),
					"IDN" => Idn(card, opt, catalog),
					"CVV-CHIP" or "CVV-MAG" or "CVV2" or "PVV-CHIP" or "PVV-MAG" => Cvv(id, card, opt, keys, catalog),
					_ => (new CardReadResult(), StageStatus.NotRun, "Unknown test")
				};
			}
			catch (CardReadException ex) { return (ex.Partial, StageStatus.Fail, "The card could not be read: " + ex.Message); }
		}

		// CVV / CVC / PVV: a plain read (no transaction), then the value recomputed with the CVK or PVK.
		private static (CardReadResult, StageStatus, string) Cvv(string id, ICardTransport card, ReadOptions opt, LiveTransactionOptions keys, TagCatalog catalog)
		{
			var r = EmvCardReader.Read(card, opt, catalog);
			var img = r.Image;
			var o = id switch
			{
				"CVV-CHIP" => CvvTests.Chip(img?.First("57"), img?.First("9F1F"), keys.Cvk, keys.ChipCvvOffset, r.Interface == "contactless"),
				"CVV-MAG" => CvvTests.Magstripe(keys.Magstripe, keys.Cvk, img?.PanDigits),
				"CVV2" => CvvTests.Cvv2(img?.PanDigits, img?.Expiry, keys.Cvv2, keys.Cvk),
				"PVV-CHIP" => CvvTests.PvvChip(img?.First("57"), keys.Pvk, keys.PvvPin),
				_ => CvvTests.PvvMagstripe(keys.Magstripe, keys.Pvk, keys.PvvPin)
			};
			string name = NameOf(id);
			string section = name.ToUpperInvariant() + " TEST";
			r.Section(section);
			r.Trace.AddRange(o.Lines.Select(l => "  " + l));
			r.Stage(name, o.Status, o.Summary, section);
			if (r.Stages.LastOrDefault() is { } st) st.Evidence.AddRange(o.Lines);
			return (r, o.Status, o.Summary);
		}

		private static bool AipBit(CardReadResult r, int mask)
		{
			string aip = r.Image?.Aip ?? r.Aip;
			return aip.Length == 4 && (Convert.ToInt32(aip.Substring(0, 2), 16) & mask) != 0;
		}

		private static string? NoKeyReason(CardReadResult r, bool icc)
		{
			var img = r.Image;
			if (img == null) return "the card data could not be read";
			if (img.First("8F") == null || img.First("90") == null) return "the card has no CA index (8F) or issuer certificate (90)";
			if (r.CaKeyUsed == null) return $"the CA key for RID {(r.Aid.Length >= 10 ? r.Aid.Substring(0, 10) : r.Aid)} index {img.First("8F")} is not in the CA dictionary (Screens > CA Keys)";
			if (r.IssuerKey == null) return "the issuer certificate did not verify";
			if (icc && r.IccKey == null) return img.First("9F46") == null ? "the card has no ICC certificate (9F46)" : "the ICC certificate did not verify";
			return null;
		}

		// SDA: the SSAD (93) recovers with the issuer key over the signed records.
		private static (CardReadResult, StageStatus, string) Sda(ICardTransport card, ReadOptions opt, TagCatalog catalog)
		{
			var r = EmvCardReader.Read(card, opt, catalog);
			var img = r.Image!;
			if (img.First("93") == null)
				return (r, StageStatus.NotRun, AipBit(r, 0x40) ? "The AIP offers SDA but the card has no signed static application data (93)." : "Not applicable: the card does not support SDA (no AIP bit, no tag 93).");
			if (NoKeyReason(r, icc: false) is { } why) return (r, StageStatus.Warn, "SDA not verified: " + why + ".");
			var notes = new List<string>();
			var check = EmvCertificates.VerifySsad(r.IssuerKey!, img.First("93")!, img.StaticDataToBeAuthenticated(r.Afl, img.Aip ?? r.Aip, notes));
			r.Section("SDA TEST");
			r.Trace.AddRange(check.Lines.Select(l => "  " + l));
			r.Trace.AddRange(check.Problems.Select(p => "  ! " + p));
			r.Stage("Signed static application data", check.Verified ? StageStatus.Pass : StageStatus.Fail,
				check.Verified ? "SSAD recovered with the issuer key; header 6A, format 03, hash over the signed records and trailer BC match." : "SSAD did not verify: " + string.Join(" ", check.Problems), "SDA TEST");
			if (!AipBit(r, 0x40)) return (r, StageStatus.Warn, "The SSAD verifies, but the AIP does not announce SDA.");
			return check.Verified ? (r, StageStatus.Pass, "SDA passed: the signed static data verifies with the issuer key.")
				: (r, StageStatus.Fail, "SDA failed: " + string.Join(" ", check.Problems));
		}

		// DDA: INTERNAL AUTHENTICATE over the DDOL, or fDDA in the contactless GPO.
		private static (CardReadResult, StageStatus, string) Dda(ICardTransport card, ReadOptions opt, TagCatalog catalog)
		{
			if (opt.Interface == ReadInterface.Contactless || EmvCardReader.ReaderHint(card.Name) == "contactless")
			{
				var t = LiveTransaction.RunOda(card, opt, catalog);
				var fdda = t.Read.Stages.FirstOrDefault(s => s.Name.StartsWith("Dynamic data authentication"));
				if (fdda == null || fdda.Status is StageStatus.NotRun or StageStatus.Info)
					return (t.Read, StageStatus.NotRun, fdda?.Summary is { Length: > 0 } s ? "Not applicable: " + s : "Not applicable: the card does not support DDA on this interface.");
				return (t.Read, fdda.Status, Prefix(fdda.Status == StageStatus.Pass ? "DDA passed: " : "DDA failed: ", fdda.Summary));
			}
			var r = EmvCardReader.Read(card, opt, catalog);
			if (!AipBit(r, 0x20)) return (r, StageStatus.NotRun, "Not applicable: the AIP does not offer DDA.");
			if (NoKeyReason(r, icc: true) is { } why) return (r, StageStatus.Warn, "DDA not verified: " + why + ".");
			bool ok = EmvCardReader.DynamicDataAuthentication(card, r, opt);
			var st = r.Stages.LastOrDefault(s => s.Name.StartsWith("Dynamic data authentication"));
			return (r, ok ? StageStatus.Pass : StageStatus.Fail, Prefix(ok ? "DDA passed: " : "DDA failed: ", st?.Summary ?? ""));
		}

		// CDA: one GENERATE AC with CDA, signature verified (the ODA-only run).
		private static (CardReadResult, StageStatus, string) Cda(ICardTransport card, ReadOptions opt, TagCatalog catalog)
		{
			var t = LiveTransaction.RunOda(card, opt, catalog);
			var r = t.Read;
			var st = r.Stages.FirstOrDefault(s => s.Name.StartsWith("Combined DDA/AC"));
			if (!AipBit(r, 0x01)) return (r, StageStatus.NotRun, "Not applicable: the AIP does not offer CDA.");
			if (st == null || st.Status == StageStatus.NotRun) return (r, StageStatus.NotRun, "Not applicable: " + (st?.Summary ?? "CDA not performed."));
			if (st.Status == StageStatus.Warn) return (r, StageStatus.Warn, "CDA not verified: " + st.Summary);
			return (r, st.Status, Prefix(st.Status == StageStatus.Pass ? "CDA passed: " : "CDA failed: ", st.Summary));
		}

		// CDA on the second GENERATE AC: a full transaction with issuer
		// authentication, the TC requested with CDA and its signature verified.
		private static (CardReadResult, StageStatus, string) CdaSecond(ICardTransport card, ReadOptions opt, LiveTransactionOptions keys, TagCatalog catalog)
		{
			if (keys.ImkAc.Length is not (32 or 48))
			{
				var r0 = EmvCardReader.Read(card, opt, catalog);
				return (r0, StageStatus.NotRun, "Not run: needs the IMK-AC. The card signs the second GENERATE AC only after issuer authentication, which needs the issuer key.");
			}
			var k = new LiveTransactionOptions
			{
				ImkAc = keys.ImkAc, ImkSmi = keys.ImkSmi, ImkSmc = keys.ImkSmc, Arpc = keys.Arpc, Arc = keys.Arc, Csu = keys.Csu, MChipResponseCode = keys.MChipResponseCode,
				Oda = OdaChoice.CdaOnly, Cda = true, FirstAc = FirstAcChoice.Arqc, IssuerAuthentication = true, SecondGenerateAc = true, Script = ScriptChoice.None, OfflinePin = keys.OfflinePin
			};
			var t = LiveTransaction.Run(card, opt, k, catalog);
			var r = t.Read;
			if (!AipBit(r, 0x01)) return (r, StageStatus.NotRun, "Not applicable: the AIP does not offer CDA.");
			if (r.GpoAc != null) return (r, StageStatus.NotRun, "Not applicable: the card completes in the GPO on this interface (no second GENERATE AC).");
			if (NoKeyReason(r, icc: true) is { } why) return (r, StageStatus.Warn, "CDA not verified: " + why + ".");
			var second = r.Stages.LastOrDefault(s => s.Name.StartsWith("Second GENERATE AC"));
			if (second == null || second.Status == StageStatus.NotRun) return (r, StageStatus.Fail, "No second GENERATE AC: " + (second?.Summary ?? "the transaction stopped before it."));
			if (!t.Cid2.StartsWith("4")) return (r, StageStatus.Fail, $"The card returned {LiveTransaction.CidName(t.Cid2)} on the second GENERATE AC, so it was not signed with CDA. Check the issuer authentication (ARPC).");
			if (!t.CdaVerified2)
			{
				string detail = t.Summary.LastOrDefault(s => s.StartsWith("CDA FAILED on the second GENERATE AC", StringComparison.OrdinalIgnoreCase))
					?? second.Summary;
				return (r, StageStatus.Fail, detail);
			}
			return (r, StageStatus.Pass, "CDA on the second GENERATE AC passed: the TC is signed and the signature verifies with the ICC key.");
		}

		// IDN: two signatures, each ICC dynamic number 2 to 8 bytes, and different.
		private static (CardReadResult, StageStatus, string) Idn(ICardTransport card, ReadOptions opt, TagCatalog catalog)
		{
			var numbers = new List<string>();
			CardReadResult? r = null;
			for (int i = 0; i < 2; i++)
			{
				var (read, status, _) = AipDdaOnContact(card, opt, catalog) ? Dda(card, opt, catalog) : Cda(card, opt, catalog);
				if (r == null) r = read;
				else { r.Trace.Add(""); r.Trace.Add("──── IDN: SECOND SIGNATURE ────"); r.Trace.AddRange(read.Trace); foreach (var s in read.Stages) r.Stages.Add(s); }
				if (status != StageStatus.Pass) return (r, status == StageStatus.Fail ? StageStatus.Fail : status, "IDN not checked: the signature needed for it " + (status == StageStatus.Fail ? "failed." : "was not available."));
				var m = Regex.Matches(string.Join("\n", read.Trace) + "\n" + string.Join("\n", read.Stages.Select(s => s.Summary)), @"ICC dynamic number ([0-9A-F]+)");
				if (m.Count == 0) return (r, StageStatus.Fail, "No ICC dynamic number found in the recovered signature.");
				numbers.Add(m[m.Count - 1].Groups[1].Value);
			}
			r!.Section("IDN TEST");
			r.Trace.Add($"ICC dynamic numbers: {numbers[0]} then {numbers[1]}");
			bool lengths = numbers.All(n => n.Length / 2 is >= 2 and <= 8);
			bool differ = numbers[0] != numbers[1];
			string text = $"ICC dynamic numbers {numbers[0]} ({numbers[0].Length / 2} bytes) and {numbers[1]} ({numbers[1].Length / 2} bytes)";
			if (!lengths) return (r, StageStatus.Fail, $"IDN failed: {text}; each must be 2 to 8 bytes.");
			if (!differ) return (r, StageStatus.Fail, $"IDN failed: {text}; the card repeated the same number, it must change with every signature.");
			return (r, StageStatus.Pass, $"IDN passed: {text}, both 2 to 8 bytes and different.");
		}

		private static bool AipDdaOnContact(ICardTransport card, ReadOptions opt, TagCatalog catalog)
		{
			if (opt.Interface == ReadInterface.Contactless || EmvCardReader.ReaderHint(card.Name) == "contactless") return true;   // fDDA path
			var r = EmvCardReader.Read(card, new ReadOptions { Interface = opt.Interface, Un = opt.Un, CaLookup = opt.CaLookup, GetData = false, ReadLog = false, Amount = opt.Amount, Country = opt.Country, Currency = opt.Currency }, catalog);
			return AipBit(r, 0x20);
		}
	}
}
