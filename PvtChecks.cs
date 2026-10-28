using System.Text;
using System.Text.RegularExpressions;

namespace TLV_Parser
{
	public enum PvtStatus { Pass, Fail, Warn, NotApplicable }

	public sealed class PvtCheck
	{
		public string Id = "", Group = "", Description = "";
		public PvtStatus Status = PvtStatus.Pass;
		public readonly List<string> Lines = new();   // ✔ / ✘ / • lines, as a validation tool prints them
		// One line for the table: the first failure, else the first observation,
		// else the single finding, else how many points were verified.
		public string Summary
		{
			get
			{
				if (Status == PvtStatus.Fail) return Lines.FirstOrDefault(l => l.StartsWith("✘")) ?? Lines.LastOrDefault() ?? "";
				if (Status == PvtStatus.Warn) return Lines.FirstOrDefault(l => l.StartsWith("!")) ?? Lines.LastOrDefault() ?? "";
				if (Status == PvtStatus.NotApplicable) return Lines.FirstOrDefault(l => l.StartsWith("•")) ?? Lines.LastOrDefault() ?? "";
				var ticks = Lines.Where(l => l.StartsWith("✔")).ToList();
				return ticks.Count == 1 ? ticks[0] : ticks.Count > 1 ? $"✔ All {ticks.Count} points verified: {ticks[0].Substring(2).TrimEnd('.')}, …" : Lines.LastOrDefault() ?? "";
			}
		}
	}

	// The personalisation-validation checks a Fime EMV PVT "Generic Tests" run
	// makes, computed from what the reader captured: ATR, PSE / PPSE directory,
	// application FCI, GPO, records, GET DATA, certificates, DDA / CDA
	// signatures, CVM list, action codes, cross-checks between tags.
	// Ids follow the PVT report so the two can be read side by side.
	public static class PvtChecks
	{
		public static List<PvtCheck> Run(CardReadResult r, LiveTransactionResult? txn, TagCatalog catalog, LiveTransactionOptions? keys = null)
		{
			var list = new List<PvtCheck>();
			var img = r.Image;
			var scheme = catalog.FindByAid(r.Aid);
			PvtCheck C(string group, string id, string description)
			{
				var c = new PvtCheck { Group = group, Id = id, Description = description };
				list.Add(c);
				return c;
			}
			void Ok(PvtCheck c, string text) => c.Lines.Add("✔ " + text);
			void Bad(PvtCheck c, string text) { c.Lines.Add("✘ " + text); c.Status = PvtStatus.Fail; }
			void Warn(PvtCheck c, string text) { c.Lines.Add("! " + text); if (c.Status != PvtStatus.Fail) c.Status = PvtStatus.Warn; }
			void Note(PvtCheck c, string text) => c.Lines.Add("• " + text);
			void Na(PvtCheck c, string why) { c.Status = PvtStatus.NotApplicable; c.Lines.Add("• Not applicable: " + why); }
			void Expect(PvtCheck c, bool ok, string pass, string fail) { if (ok) Ok(c, pass); else Bad(c, fail); }

			// ── Generic card ─────────────────────────────────────────────
			{
				var c = C("Generic", "CompareChipEmb", "Compare account number, cardholder name and expiry date on chip and embossing");
				Na(c, "embossing is not read by this tool");
				MagstripeChecks(keys?.Magstripe, r.Image, C, Ok, Bad, Warn, Note, Na);
			}

			// ── ATR ──────────────────────────────────────────────────────
			{
				var c = C("ATR", "ATR 005", "Verify that the ICC returns data after cold reset");
				Expect(c, r.Atr.Length >= 4, "ATR data has been received from the ICC after cold reset.", "No ATR received.");
				c = C("ATR", "ATR 010", "Verify whether the ICC's cold ATR has a valid structure");
				var atrProblems = AtrStructure(r.Atr, out var firstProtocol, out bool basic);
				if (r.Atr.Length < 4) Bad(c, "No ATR.");
				else if (atrProblems.Count == 0) Ok(c, "Structure of cold ATR is according to EMV Book 1 §8.2.");
				else foreach (var p in atrProblems) Bad(c, p);
				c = C("ATR", "ATR 020", "Verify whether the first offered protocol in the cold ATR is T=0 or T=1");
				if (r.Atr.Length < 4) Bad(c, "No ATR.");
				else
				{
					Expect(c, firstProtocol is 0 or 1, $"First offered protocol is T={firstProtocol}.", $"First offered protocol is T={firstProtocol}, not T=0 or T=1.");
					if (!basic) Warn(c, "The contents of the ATR are not according to the Basic ATR of EMV Book 1 §8.2 (interface bytes beyond the basic set).");
				}
				Na(C("ATR", "ATR 030", "Verify that the ICC's warm ATR has a valid structure"), "warm reset is not performed by this tool");
				Na(C("ATR", "ATR 050", "Verify the first offered protocol in the warm ATR"), "warm reset is not performed by this tool");
			}

			// ── PSE / PPSE FCI ───────────────────────────────────────────
			string dirFci = r.PseFciRaw.Length > 0 ? r.PseFciRaw : r.PpseFciRaw;
			bool ppse = r.PseFciRaw.Length == 0 && r.PpseFciRaw.Length > 0;
			string dirName = ppse ? EmvCardReader.PpseName : EmvCardReader.PseName;
			{
				string g = ppse ? "PPSE FCI" : "PSE FCI";
				if (dirFci.Length == 0)
				{
					foreach (var id in new[] { "010", "015", "020", "025", "030", "040", "050", "060", "070", "080", "085", "090", "100", "110", "120", "130", "140", "150" })
						Na(C(g, $"PSE FCI {id}", "Directory FCI check"), "the card has no payment directory (PSE / PPSE)");
				}
				else
				{
					var c = C(g, "PSE FCI 010", "Directory FCI is a valid TLV structure and contains correct tags");
					Expect(c, TlvValid(dirFci), "FCI of the directory is formatted correctly.", "FCI of the directory is not well-formed TLV.");
					string inner = Ber.Inner6F(dirFci);
					c = C(g, "PSE FCI 015", "All data elements in the directory FCI are present once");
					var dup = Duplicates(dirFci);
					Expect(c, dup.Count == 0, "All the data elements are present once in the FCI.", "Repeated tags in the FCI: " + string.Join(", ", dup));
					c = C(g, "PSE FCI 020", "No other tags or padding in the root of the directory FCI besides tag 6F");
					var root = Ber.Walk(dirFci).Select(t => t.Tag).ToList();
					Expect(c, root.Count == 1 && root[0] == "6F" && !HasPadding(dirFci), "No other tags or padding occur in the root besides tag 6F.", "Root holds: " + string.Join(", ", root) + (HasPadding(dirFci) ? " and padding" : ""));
					c = C(g, "PSE FCI 025", "Length of the FCI template is valid");
					Expect(c, Ber.Find(dirFci, "6F") is { } v6f && v6f.Length / 2 <= 252, "FCI template tag 6F has a valid length.", "FCI template length is not valid.");
					c = C(g, "PSE FCI 030", "The value of tag 84 is correct");
					string df = Ascii(Ber.Find(inner, "84"));
					Expect(c, df == dirName, $"The value of tag 84 is correct (\"{df}\").", $"Tag 84 is \"{df}\", expected \"{dirName}\".");
					c = C(g, "PSE FCI 040", "No other tags or padding under tag 6F besides 84 and A5");
					var under = Ber.Walk(inner).Select(t => t.Tag).Where(t => t != "84" && t != "A5").ToList();
					Expect(c, under.Count == 0 && !HasPadding(inner), "No other tags or padding exist under tag 6F besides 84 and A5.", "Unexpected under 6F: " + string.Join(", ", under));
					string a5 = Ber.Find(inner, "A5") ?? "";
					if (!ppse)
					{
						c = C(g, "PSE FCI 050", "The value of tag 88 (SFI of the directory file) is correct");
						string? sfi = Ber.Find(a5, "88");
						Expect(c, sfi is { Length: 2 } && Convert.ToInt32(sfi, 16) is >= 1 and <= 10, $"The value of tag 88 is correct ({(sfi == null ? "?" : Convert.ToInt32(sfi, 16))}, 1..10).", $"Tag 88 is {sfi ?? "absent"}; expected 1..10.");
					}
					else Na(C(g, "PSE FCI 050", "Tag 88"), "a PPSE has no directory file");
					c = C(g, "PSE FCI 060", "The value of tag 5F2D (language preference) is correct");
					CheckLanguage(c, Ber.Find(a5, "5F2D"), Ok, Bad, Na);
					c = C(g, "PSE FCI 070", "The value of tag 9F11 (issuer code table index) is correct");
					CheckCodeTable(c, Ber.Find(a5, "9F11"), Ok, Bad, Na);
					string? bf0c = Ber.Find(a5, "BF0C");
					c = C(g, "PSE FCI 080", "At least one data element is present under tag BF0C");
					if (bf0c == null) Na(c, "tag BF0C absent"); else Expect(c, Ber.Walk(bf0c).Any(), "At least one data element is present under BF0C.", "BF0C is empty.");
					c = C(g, "PSE FCI 085", "The data under tag BF0C contains no padding");
					if (bf0c == null) Na(c, "tag BF0C absent"); else Expect(c, !HasPadding(bf0c), "No padding under BF0C.", "Padding bytes found under BF0C.");
					OptionalFciTags(g, "PSE FCI", a5, bf0c, C, Ok, Bad, Na);
				}
			}

			// ── PSE records ──────────────────────────────────────────────
			{
				string g = "PSE records";
				if (ppse || dirFci.Length == 0)
				{
					foreach (var id in new[] { "010", "015", "020", "025", "026", "030", "040", "050", "060", "070", "080", "090", "100", "110", "120", "130", "140", "150" })
						Na(C(g, $"PSE REC {id}", "PSE directory record check"), ppse ? "a PPSE lists its applications in the FCI, not in records" : "no PSE");
				}
				else
				{
					var c = C(g, "PSE REC 010", "At least one directory record is present in the PSE");
					Expect(c, r.PseRecordsRaw.Count > 0, "At least one directory record is present in the PSE.", "No directory record could be read.");
					c = C(g, "PSE REC 015", "Each directory record has a valid length");
					foreach (var (rec, i) in r.PseRecordsRaw.Select((x, i) => (x, i + 1))) Expect(c, rec.Length / 2 <= 254, $"Directory record {i} has valid length ({rec.Length / 2} bytes).", $"Directory record {i} is {rec.Length / 2} bytes, over 254.");
					c = C(g, "PSE REC 020", "Each directory record has a valid TLV structure (70 with 61 entries)");
					foreach (var (rec, i) in r.PseRecordsRaw.Select((x, i) => (x, i + 1)))
						Expect(c, TlvValid(rec) && Ber.Find(rec, "70") is { } b && Ber.All(b, "61").Any(), $"Directory record {i} has a valid TLV structure.", $"Directory record {i} is not a 70 template with 61 entries.");
					c = C(g, "PSE REC 025", "No extra tags or padding in the directory records");
					foreach (var (rec, i) in r.PseRecordsRaw.Select((x, i) => (x, i + 1)))
					{
						string body = Ber.Find(rec, "70") ?? "";
						var extra = Ber.Walk(body).Select(t => t.Tag).Where(t => t != "61").ToList();
						Expect(c, extra.Count == 0 && !HasPadding(body) && Ber.Walk(rec).Count() == 1, $"Record {i}: only 61 entries under 70, no padding.", $"Record {i}: unexpected {string.Join(", ", extra)}{(HasPadding(body) ? " / padding" : "")}.");
					}
					c = C(g, "PSE REC 026", "All data elements in each directory entry are present once");
					foreach (var (rec, i) in r.PseRecordsRaw.Select((x, i) => (x, i + 1)))
						foreach (var (entry, j) in Ber.All(Ber.Find(rec, "70") ?? "", "61").Select((x, j) => (x, j + 1)))
						{
							var d = Duplicates(entry);
							Expect(c, d.Count == 0, $"Record {i} entry {j}: all data elements present once.", $"Record {i} entry {j}: repeated {string.Join(", ", d)}.");
						}
					c = C(g, "PSE REC 030", "Tag 9D (DDF name) is not present in the PSE");
					Expect(c, !r.PseRecordsRaw.Any(rec => Ber.All(Ber.Find(rec, "70") ?? "", "61").Any(e => Ber.Find(e, "9D") != null)), "The PSE does not contain any 9D tags.", "A directory entry carries tag 9D.");
					c = C(g, "PSE REC 040", "At least one data element is present under tag 73");
					var with73 = r.PseRecordsRaw.SelectMany(rec => Ber.All(Ber.Find(rec, "70") ?? "", "61")).Select(e => Ber.Find(e, "73")).Where(x => x != null).ToList();
					if (with73.Count == 0) Na(c, "tag 73 absent"); else foreach (var t73 in with73) Expect(c, Ber.Walk(t73!).Any(), "Tag 73 holds at least one data element.", "Tag 73 is empty.");
					var entries = r.PseRecordsRaw.SelectMany(rec => Ber.All(Ber.Find(rec, "70") ?? "", "61")).ToList();
					c = C(g, "PSE REC 050", "Length of tag 4F is correct (5..16)");
					foreach (var e in entries) { string? aid = Ber.Find(e, "4F"); Expect(c, aid != null && aid.Length / 2 is >= 5 and <= 16, $"AID {aid} has a correct length.", $"AID {aid ?? "absent"} length is wrong."); }
					c = C(g, "PSE REC 060", "Tag 50 (application label) is ans, 1..16, special characters limited to space");
					foreach (var e in entries) CheckLabel(c, Ber.Find(e, "50"), "50", 1, 16, Ok, Bad, Na);
					c = C(g, "PSE REC 070", "Tag 9F12 (preferred name) is ans, 1..16");
					foreach (var e in entries) CheckLabel(c, Ber.Find(e, "9F12"), "9F12", 1, 16, Ok, Bad, Na);
					c = C(g, "PSE REC 080", "Tag 87 (priority indicator) has length 1 and RFU bits zero");
					foreach (var e in entries) CheckPriority(c, Ber.Find(e, "87"), Ok, Bad, Na);
					foreach (var (id, tag, what) in new[] { ("090", "5F54", "BIC"), ("100", "5F53", "IBAN"), ("110", "5F55", "country alpha-2"), ("120", "5F56", "country alpha-3"), ("130", "42", "IIN"), ("140", "9F4D", "log entry"), ("150", "5F50", "URL") })
					{
						c = C(g, "PSE REC " + id, $"Tag {tag} ({what}) is correct");
						var vals = entries.Select(e => Ber.Find(e, tag)).Where(v => v != null).ToList();
						if (vals.Count == 0) Na(c, $"tag {tag} absent"); else foreach (var v in vals) CheckOptionalTag(c, tag, v!, Ok, Bad);
					}
				}
			}

			// ── PSE integrity ────────────────────────────────────────────
			{
				var c = C("PSE integrity", "INT PSE 010", "All applications listed in the directory are present on the card");
				if (r.Aids.Count == 0) Na(c, "no directory entries");
				else
				{
					Ok(c, $"AID {r.Aid} selected successfully.");
					foreach (var a in r.Aids.Where(a => a != r.Aid)) Note(c, $"AID {a} listed; not selected in this run.");
				}
				c = C("PSE integrity", "INT PSE 020", "The AID in the directory entry equals tag 84 of the selected application's FCI");
				string? df84 = img?.First("84") ?? Ber.Find(Ber.Inner6F(r.AppFciRaw), "84");
				if (r.Aid.Length == 0) Na(c, "no application selected"); else Expect(c, df84 != null && df84.Equals(r.Aid, StringComparison.OrdinalIgnoreCase), "AID is equal to the DF name in the FCI.", $"Directory AID {r.Aid} but FCI tag 84 is {df84 ?? "absent"}.");
				c = C("PSE integrity", "INT PSE 030", "No duplicate AIDs, labels, preferred names or priority indicators among directory entries");
				if (r.Aids.Count < 2) Na(c, "fewer than two applications listed");
				else
				{
					var dupAid = r.Aids.GroupBy(a => a).Where(gp => gp.Count() > 1).Select(gp => gp.Key).ToList();
					var dupLabel = r.AidLabels.Values.GroupBy(l => l).Where(gp => gp.Count() > 1).Select(gp => gp.Key).ToList();
					Expect(c, dupAid.Count == 0, "No duplicate AIDs.", "Duplicate AIDs: " + string.Join(", ", dupAid));
					Expect(c, dupLabel.Count == 0, "No duplicate application labels.", "Duplicate labels: " + string.Join(", ", dupLabel));
				}
			}

			// ── Dynamic tests needing keys ───────────────────────────────
			{
				var c = C("Dynamic", "PIN", "Offline PIN verification");
				if (txn == null || keys == null || keys.OfflinePin.Length == 0) Na(c, "no offline PIN typed");
				else
				{
					var st = r.Stages.FirstOrDefault(s => s.Name == "Cardholder verification");
					if (st == null) Na(c, "cardholder verification did not run");
					else if (st.Status == PvtPass(st.Status)) Ok(c, st.Summary); else Bad(c, st.Summary);
				}
				c = C("Dynamic", "Check AC Key", "Validate the AC key by verifying a cryptogram with the issuer master key");
				if (txn == null || keys == null || txn.OdaOnly) Na(c, "no transaction with issuer keys");
				else Expect(c, txn.ArqcVerified, "The card's cryptogram verifies with the IMK-AC: the AC key is right.", "The cryptogram does not verify with the IMK-AC.");
				c = C("Dynamic", "Check MAC Key", "Validate the MAC (SMI) key by a scripted command");
				if (txn == null || !txn.ScriptSent) Na(c, "no issuer script sent"); else Expect(c, txn.ScriptAccepted, "The card accepted a script MAC under the IMK-SMI: the MAC key is right.", "The card rejected the script MAC.");
				Na(C("Dynamic", "Check ENC Key", "Validate the ENC (SMC) key"), "PIN CHANGE is not sent by this tool");
				Na(C("Generic", "TEMPLATE CHK", "Compare the card data with a personalisation template"), "no template configured");
			}

			if (img == null) { return list; }
			string aip = img.Aip ?? r.Aip;
			bool aipSda = Bit(aip, 0, 0x40), aipDda = Bit(aip, 0, 0x20), aipCda = Bit(aip, 0, 0x01), aipCvm = Bit(aip, 0, 0x10);

			// ── Cryptography ─────────────────────────────────────────────
			{
				string g = "Cryptography";
				var c = C(g, "SDA MandatoryDataElements 001", "Data elements mandatory for SDA are present");
				if (!aipSda) Na(c, "SDA is not supported by the AIP"); else foreach (var (t, n) in new[] { ("8F", "CA public key index"), ("90", "issuer public key certificate"), ("9F32", "issuer public key exponent"), ("93", "signed static application data") }) Expect(c, img.First(t) != null, $"Mandatory SDA data element {n} (tag {t}) found.", $"Mandatory SDA data element {n} (tag {t}) missing.");
				c = C(g, "SDA MandatoryDataElements 002", "Tag 93 is not present when SDA is not supported");
				if (aipSda) Na(c, "SDA is supported"); else { Note(c, "SDA is not supported in this application"); Expect(c, img.First("93") == null, "Signed Static Application Data tag 93 is not present.", "Tag 93 present although SDA is not supported."); }
				c = C(g, "SDA Decipher SignedStaticData 001", "Signed static application data deciphers correctly");
				if (img.First("93") == null) Na(c, "no tag 93"); else if (r.IssuerKey == null) Na(c, "issuer key not recovered"); else
				{
					var s = EmvCertificates.VerifySsad(r.IssuerKey, img.First("93")!, img.StaticDataToBeAuthenticated(r.Afl, aip, new List<string>()));
					Expect(c, s.Verified, "SSAD recovered: header 6A, format 03, hash and trailer correct.", string.Join(" ", s.Problems));
				}
				c = C(g, "DDA MandatoryDataElements 001", "Data elements mandatory for DDA are present");
				if (!aipDda) Na(c, "DDA is not supported by the AIP"); else foreach (var (t, n) in new[] { ("8F", "CA public key index"), ("90", "issuer public key certificate"), ("9F32", "issuer public key exponent"), ("9F46", "ICC public key certificate"), ("9F47", "ICC public key exponent") }) Expect(c, img.First(t) != null, $"Mandatory DDA data element {n} (tag {t}) found on the card.", $"Mandatory DDA data element {n} (tag {t}) missing.");
				c = C(g, "DDA Decipher SignedDynamicData 001", "The DDA signature deciphers and is correctly formed");
				if (!aipDda) Na(c, "DDA is not supported"); else if (r.InternalAuthRaw.Length == 0) Na(c, "INTERNAL AUTHENTICATE was not sent in this run (use Run ODA)"); else if (r.IccKey == null) Na(c, "ICC key not recovered");
				else DdaDetail(c, r, img, Ok, Bad, Note);
				c = C(g, "CDA MandatoryDataElements 001", "Data elements mandatory for CDA are present");
				if (!aipCda) Na(c, "CDA is not supported by the AIP"); else foreach (var (t, n) in new[] { ("8C", "CDOL1"), ("8F", "CA public key index"), ("90", "issuer public key certificate"), ("9F32", "issuer public key exponent"), ("9F46", "ICC public key certificate"), ("9F47", "ICC public key exponent") }) Expect(c, img.First(t) != null, $"Mandatory CDA data element {n} (tag {t}) found on the card.", $"Mandatory CDA data element {n} (tag {t}) missing.");
				if (aipCda) Expect(c, r.GenAcRaw.Length == 0 || Ber.Find(Ber.Find(r.GenAcRaw, "77") ?? "", "9F27") != null || r.GenAcRaw.StartsWith("80"), "Cryptogram Information Data (9F27) found in the GENERATE AC response.", "No CID in the GENERATE AC response.");
				c = C(g, "CDA Decipher SignedDynamicData 001", "The CDA signature deciphers, the CID matches and the transaction data hash is right");
				if (!aipCda) Na(c, "CDA is not supported"); else if (r.GenAcRaw.Length == 0) Na(c, "no GENERATE AC in this run (use Run ODA or Run Transaction)"); else if (r.IccKey == null) Na(c, "ICC key not recovered");
				else if (Ber.Find(Ber.Find(r.GenAcRaw, "77") ?? "", "9F4B") == null) Na(c, "the GENERATE AC was not requested with CDA");
				else CdaDetail(c, r, img, txn, Ok, Bad, Note);
				c = C(g, "Internal Authenticate Presence 001", "Only the signed dynamic application data is present in the INTERNAL AUTHENTICATE response");
				if (r.InternalAuthRaw.Length == 0) Na(c, "INTERNAL AUTHENTICATE not sent in this run");
				else if (r.InternalAuthRaw.StartsWith("80")) Expect(c, Ber.Walk(r.InternalAuthRaw).Count() == 1, "Format 1 response: only the signed data is present.", "Format 1 response holds more than one object.");
				else { var tags = Ber.Walk(Ber.Find(r.InternalAuthRaw, "77") ?? "").Select(t => t.Tag).ToList(); Expect(c, tags.Count == 1 && tags[0] == "9F4B", "Only Signed Application Data (9F4B) is present in the response.", "Response holds: " + string.Join(", ", tags)); }

				c = C(g, "IssuerPublicKeyCertificate 001", "The issuer public key certificate deciphers and every field is correct");
				if (img.First("90") == null) Na(c, "no issuer certificate"); else if (r.CaKeyUsed == null) Na(c, "CA key not in the dictionary"); else IssuerCertDetail(c, r, img, Ok, Bad);
				// The CA key's own expiry, when the CA dictionary knows it (Screens > CA Keys).
				c = C(g, "CA Key Expiry 001", "The CA public key has not expired");
				if (img.First("90") == null) Na(c, "no issuer certificate"); else if (r.CaKeyUsed == null) Na(c, "CA key not in the dictionary");
				else if (ExpiryDate(r.CaKeyUsed.Expiry) is not { } caExp) Na(c, "no expiry recorded for this CA key; add it under Screens > CA Keys");
				else Expect(c, caExp >= DateTime.Today, $"CA key expires {caExp:MM/yy} ({caExp:yyyy-MM-dd}): still valid.", $"CA key expired on {caExp:yyyy-MM-dd}: terminals no longer hold it, so offline data authentication fails.");
				c = C(g, "CA Key Expiry 002", "The issuer certificate expires no later than the CA public key");
				if (img.First("90") == null) Na(c, "no issuer certificate"); else if (r.CaKeyUsed == null) Na(c, "CA key not in the dictionary");
				else if (ExpiryDate(r.CaKeyUsed.Expiry) is not { } caExp2) Na(c, "no expiry recorded for this CA key; add it under Screens > CA Keys");
				else
				{
					var v = EmvCertificates.VerifyIssuerCert(r.CaKeyUsed, img.First("90")!, img.First("92") ?? "", img.First("9F32") ?? "03", img.PanDigits ?? "");
					string mmyy = v.RecoveredHex.Length >= 16 ? v.RecoveredHex.Substring(12, 4) : "";
					if (ExpiryDate(mmyy) is not { } ipkExp) Na(c, "the issuer certificate expiry could not be recovered");
					else Expect(c, ipkExp <= caExp2, $"Issuer certificate expires {ipkExp:MM/yy}, CA key {caExp2:MM/yy}: within the CA key's life.", $"Issuer certificate expires {ipkExp:MM/yy}, after the CA key ({caExp2:MM/yy}): the certificate outlives the key that signs it.");
				}
				c = C(g, "IssuerPublicKeyCertificate 002", "Issuer public key exponent and CA public key index are correct");
				if (img.First("90") == null) Na(c, "no issuer certificate"); else
				{
					Expect(c, img.First("8F") is { Length: 2 }, "CA public key index length is 1 byte.", $"CA public key index 8F is {img.First("8F") ?? "absent"}.");
					string exp = img.First("9F32") ?? "";
					Expect(c, exp.Length is 2 or 6, "Issuer public key exponent length is valid.", $"Issuer public key exponent length {exp.Length / 2} is not 1 or 3.");
					Expect(c, exp is "03" or "010001", "Issuer public key exponent has a valid value.", $"Issuer public key exponent {exp} is neither 3 nor 65537.");
				}
				c = C(g, "ICCPublicKeyCertificate 001", "The ICC public key certificate deciphers and every field is correct");
				if (img.First("9F46") == null) Na(c, "no ICC certificate"); else if (r.IssuerKey == null) Na(c, "issuer key not recovered"); else IccCertDetail(c, r, img, Ok, Bad);
				c = C(g, "ICCPINEncPublicKeyCertificate 001", "The ICC PIN encipherment public key certificate deciphers correctly");
				if (img.First("9F2D") == null) Na(c, "no PIN encipherment certificate (9F2D)"); else if (r.IssuerKey == null) Na(c, "issuer key not recovered"); else
				{
					var p = EmvCertificates.VerifyIccCert(r.IssuerKey, img.First("9F2D")!, img.First("9F2F") ?? "", img.First("9F2E") ?? "03", "", img.PanDigits ?? "");
					Expect(c, p.Verified, "ICC PIN encipherment certificate recovered and verified.", string.Join(" ", p.Problems));
				}
				c = C(g, "ICCPINEncPublicKeyCertificate 002", "A PIN encipherment or ICC certificate is present when offline enciphered PIN is supported");
				bool encPin = img.First("8E") is { } cvmList && CvmMethods(cvmList).Any(m => m is 0x04 or 0x05);
				if (!encPin) Na(c, "offline enciphered PIN is not in the CVM list"); else Expect(c, img.First("9F2D") != null || img.First("9F46") != null, "A certificate usable for PIN encipherment is present.", "Enciphered PIN listed but no 9F2D or 9F46 certificate.");
			}

			// ── Cardholder verification ──────────────────────────────────
			{
				string g = "CVM";
				string? cvm = img.First("8E");
				var c = C(g, "CVM 010", "Presence and format of the CVM list (8E)");
				if (cvm == null) { if (aipCvm) Bad(c, "CVM list is absent although the AIP says cardholder verification is supported."); else Na(c, "no CVM list and the AIP does not support cardholder verification"); }
				else { Ok(c, "CVM list is present."); Expect(c, cvm.Length >= 20 && (cvm.Length - 16) % 4 == 0, "CVM list is correctly formatted.", $"CVM list length {cvm.Length / 2} is not 8 + 2n."); }
				c = C(g, "CVM 020", "RFU items in the CVM list are unused");
				if (cvm == null || cvm.Length < 20) Na(c, "no CVM list"); else
				{
					bool rfu = false;
					for (int i = 16; i + 4 <= cvm.Length; i += 4)
					{
						int code = Convert.ToInt32(cvm.Substring(i, 2), 16), cond = Convert.ToInt32(cvm.Substring(i + 2, 2), 16);
						if ((code & 0x80) != 0) { Bad(c, $"Rule {cvm.Substring(i, 4)}: RFU bit 8 of the CVM code is set."); rfu = true; }
						int m = code & 0x3F;
						if (!(m is 0x00 or 0x01 or 0x02 or 0x03 or 0x04 or 0x05 or 0x1E or 0x1F or 0x3F || m is >= 0x20 and <= 0x3E)) { Bad(c, $"Rule {cvm.Substring(i, 4)}: CVM code {m:X2} is reserved."); rfu = true; }
						if (!(cond <= 0x09 || cond >= 0x80)) { Bad(c, $"Rule {cvm.Substring(i, 4)}: condition {cond:X2} is reserved."); rfu = true; }
					}
					if (!rfu) Ok(c, "All RFU bits in the CVM list are unused.");
				}
				c = C(g, "CVM 030", "The CVM list has no items that can never be used");
				if (cvm == null || cvm.Length < 20) Na(c, "no CVM list"); else
				{
					bool unreachable = false;
					for (int i = 16; i + 4 <= cvm.Length; i += 4)
					{
						int code = Convert.ToInt32(cvm.Substring(i, 2), 16), cond = Convert.ToInt32(cvm.Substring(i + 2, 2), 16);
						bool last = i + 4 >= cvm.Length;
						if (!last && cond == 0x00 && (code & 0x40) == 0 && (code & 0x3F) is 0x1F) { Bad(c, $"Rule {cvm.Substring(i, 4)} (no CVM, always, fail-stop) makes the rules after it unreachable."); unreachable = true; }
					}
					if (!unreachable) Ok(c, "There are no items in the CVM list that never will be used.");
				}
				c = C(g, "CVM 040", "Consistency of the AIP and the CVM list");
				Note(c, $"AIP byte 1 bit 5 is set to {(aipCvm ? 1 : 0)}.");
				if (aipCvm) Expect(c, cvm != null, "CVM list is present.", "AIP says cardholder verification is supported but there is no CVM list."); else Expect(c, cvm == null, "No CVM list, consistent with the AIP.", "CVM list present although the AIP says cardholder verification is not supported.");
			}

			// ── Completion (GENERATE AC) ─────────────────────────────────
			{
				string g = "Completion";
				var c = C(g, "GAC 010", "The GENERATE AC response has the correct format");
				if (r.GenAcRaw.Length == 0 && r.GpoAc == null) Na(c, "no GENERATE AC in this run"); else
				{
					string raw = r.GenAcRaw.Length > 0 ? r.GenAcRaw : r.GpoRaw;
					Expect(c, TlvValid(raw), "GENERATE AC response is correctly TLV formatted.", "GENERATE AC response is not well-formed TLV.");
					if (raw.StartsWith("77")) { Ok(c, "Response uses template 77."); Expect(c, Ber.Find(Ber.Find(raw, "77") ?? "", "9F27") != null, "Cryptogram Information Data found.", "No CID (9F27)."); Expect(c, Ber.Find(Ber.Find(raw, "77") ?? "", "9F36") != null, "Application Transaction Counter found.", "No ATC (9F36)."); }
					else if (raw.StartsWith("80")) Ok(c, "Response uses format 1 (80): CID, ATC, AC, IAD."); else Bad(c, "Response is neither 77 nor 80.");
				}
				c = C(g, "GAC 015", "All data elements in the GENERATE AC response are present once");
				if (r.GenAcRaw.Length == 0) Na(c, "no GENERATE AC in this run"); else { var d = Duplicates(r.GenAcRaw); Expect(c, d.Count == 0, "All the data elements are present once in the GENERATE AC response.", "Repeated: " + string.Join(", ", d)); }
				c = C(g, "GAC 020", "CDOL1 (8C) is present and correctly formatted");
				DolCheck(c, img.First("8C"), "CDOL1", aipCda || img.First("8C") != null, Ok, Bad, Na);
				c = C(g, "GAC 030", "No unknown tags in CDOL1");
				UnknownDolTags(c, img.First("8C"), "CDOL1", catalog, scheme, Ok, Bad, Na);
				c = C(g, "GAC 050", "CDOL2 (8D) is present and correctly formatted");
				DolCheck(c, img.First("8D"), "CDOL2", img.First("8D") != null, Ok, Bad, Na);
				c = C(g, "GAC 060", "No unknown tags in CDOL2");
				UnknownDolTags(c, img.First("8D"), "CDOL2", catalog, scheme, Ok, Bad, Na);
				c = C(g, "GAC 070", "TDOL (97) is correctly formatted");
				if (img.First("97") == null) Na(c, "tag 97 absent"); else DolCheck(c, img.First("97"), "TDOL", true, Ok, Bad, Na);
			}

			// ── Initiate application processing ──────────────────────────
			{
				string g = "GPO";
				var c = C(g, "GPO 001", "The GET PROCESSING OPTIONS response is correctly formatted");
				Expect(c, r.GpoRaw.Length > 0, "GET PROCESSING OPTIONS responds with status words 90 00.", "GPO failed.");
				if (r.GpoRaw.Length > 0)
				{
					Expect(c, TlvValid(r.GpoRaw), "GPO response is correctly TLV formatted.", "GPO response is not well-formed TLV.");
					Expect(c, r.Aip.Length == 4, "AIP is present.", "AIP missing.");
					Expect(c, r.Afl.Length > 0, "AFL is present.", "AFL missing.");
				}
				c = C(g, "GPO 010", "Format and origin of the AIP");
				Expect(c, r.Aip.Length == 4, $"AIP found and correct: {r.Aip}.", "AIP is not 2 bytes.");
				Expect(c, !r.Records.Any(rec => Ber.Find(Ber.Find(rec.Hex, "70") ?? "", "82") != null), "AIP tag was only found in the response to the GPO command.", "Tag 82 also appears in a record.");
				c = C(g, "GPO 011", "All RFU bits of the AIP are zero");
				if (r.Aip.Length == 4)
				{
					int b1 = Convert.ToInt32(r.Aip.Substring(0, 2), 16), b2 = Convert.ToInt32(r.Aip.Substring(2, 2), 16);
					int rfu1 = b1 & 0x80, rfu2 = b2 & 0x7E;   // byte 2 bit 8 = EMV mode (contactless), bit 1 = RRP
					if (rfu1 == 0 && rfu2 == 0) Ok(c, "All RFU bits in the AIP are set to zero.");
					else if (rfu1 == 0 && r.Interface == "contactless") Warn(c, $"AIP byte 2 bits {rfu2:X2} are set: reserved for the contactless kernels (scheme-defined flags such as the Visa / Amex byte 2 options), not RFU in EMV Book 3 terms. Observation only on the contactless interface.");
					else Bad(c, $"RFU bits set: byte 1 {rfu1:X2}, byte 2 {rfu2:X2}.");
				}
				else Na(c, "no AIP");
				c = C(g, "GPO 020", "Length and origin of the AFL");
				Expect(c, r.Afl.Length > 0 && r.Afl.Length % 8 == 0, $"AFL has a correct length: {r.Afl.Length / 2:X2}.", $"AFL length {r.Afl.Length / 2} is not a multiple of 4.");
				Expect(c, !r.Records.Any(rec => Ber.Find(Ber.Find(rec.Hex, "70") ?? "", "94") != null), "AFL tag was found only in the GPO (and GET DATA) responses.", "Tag 94 also appears in a record.");
				c = C(g, "GPO 021", "Format and syntax of the AFL");
				var aflProblems = AflSyntax(r.Afl);
				if (aflProblems.Count == 0) Ok(c, "Contents of the AFL are correct."); else foreach (var p in aflProblems) Bad(c, p);
				c = C(g, "GPO 030", "All data elements in the GPO response are present once");
				var dupGpo = Duplicates(r.GpoRaw);
				Expect(c, dupGpo.Count == 0, "All the data elements are present once in the GPO response.", "Repeated: " + string.Join(", ", dupGpo));
			}

			// ── Read application data ────────────────────────────────────
			{
				string g = "Read application data";
				var c = C(g, "RAD 010", "Format and status word of the READ RECORD responses (SFI 1..10)");
				foreach (var (sfi, rec, hex, sw) in r.RecordsRaw)
				{
					Expect(c, sw == "9000", $"SFI {sfi} record {rec}: READ RECORD responds with 90 00.", $"SFI {sfi} record {rec}: READ RECORD returned {sw}.");
					if (sw != "9000") continue;
					Expect(c, TlvValid(hex), $"SFI {sfi} record {rec}: response correctly TLV formatted.", $"SFI {sfi} record {rec}: response is not well-formed TLV.");
					if (sfi <= 10) Expect(c, hex.StartsWith("70"), $"SFI {sfi} record {rec}: response is in template 70.", $"SFI {sfi} record {rec}: response is not in template 70.");
					Expect(c, hex.Length / 2 <= 254, $"SFI {sfi} record {rec}: length ≤ 254.", $"SFI {sfi} record {rec}: {hex.Length / 2} bytes, over 254.");
				}
				if (r.RecordsRaw.Count == 0) Na(c, "no records read");
				c = C(g, "RAD 020", "Records do not contain tags retrieved with other commands");
				var otherCmdTags = new HashSet<string> { "82", "94", "9F27", "9F36", "9F26", "9F10", "9F4B", "9F13", "9F17", "9F4F", "84", "A5", "6F", "9F38", "BF0C", "9F11", "9F12", "50", "87", "5F2D" };
				var clashes = r.Records.SelectMany(rec => Ber.Walk(Ber.Find(rec.Hex, "70") ?? "").Select(t => t.Tag)).Where(otherCmdTags.Contains).Distinct().ToList();
				Expect(c, clashes.Count == 0, "No tag retrieved by READ RECORD is also retrieved by another command.", "Tags also returned by other commands: " + string.Join(", ", clashes));
				c = C(g, "RAD 030", "READ RECORD responses contain no unknown tags");
				bool anyUnknown = false;
				foreach (var rec in r.Records)
				{
					var unknown = Ber.Walk(Ber.Find(rec.Hex, "70") ?? "").Select(t => t.Tag).Where(t => !Known(catalog, scheme, t)).Distinct().ToList();
					if (unknown.Count == 0) Ok(c, $"No unknown tags in SFI {rec.Sfi} record {rec.Rec}."); else { Warn(c, $"SFI {rec.Sfi} record {rec.Rec}: tags not in the catalogue: {string.Join(", ", unknown)}."); anyUnknown = true; }
				}
				if (r.Records.Count == 0) Na(c, "no records"); else if (anyUnknown) Note(c, "Unknown means not listed in the tag catalogue; proprietary tags may be legitimate.");
				c = C(g, "RAD 040", "All data elements in the records are present once");
				var all = r.Records.SelectMany(rec => Ber.Walk(Ber.Find(rec.Hex, "70") ?? "").Select(t => t.Tag)).ToList();
				var dupRec = all.GroupBy(t => t).Where(gp => gp.Count() > 1).Select(gp => gp.Key).ToList();
				Expect(c, dupRec.Count == 0, "All the data elements are present once in the records.", "Repeated across records: " + string.Join(", ", dupRec));
				c = C(g, "RAD 050", "GET DATA responses are TLV formatted with a valid length");
				if (r.GetDataRaw.Count == 0) Na(c, "no GET DATA responses"); else foreach (var (tag, raw) in r.GetDataRaw) { Expect(c, TlvValid(raw), $"GET DATA {tag}: correctly TLV formatted.", $"GET DATA {tag}: not well-formed TLV."); Expect(c, raw.Length / 2 <= 255, $"GET DATA {tag}: length ≤ 255.", $"GET DATA {tag}: over 255 bytes."); }
				c = C(g, "RAD 060", "No retrieved data element has length 0");
				var zero = img.Tags.Where(t => t.Value.Length == 0).Select(t => t.Tag).Distinct().ToList();
				Expect(c, zero.Count == 0, "No data element has length 0.", "Zero-length elements: " + string.Join(", ", zero));
			}

			// ── Rules cross-checks ───────────────────────────────────────
			{
				string g = "Rules";
				string? pan = img.PanDigits, t2 = img.Track2?.ToUpperInvariant();
				bool clIface = r.Interface == "contactless";
				string? pan5A = img.First("5A")?.TrimEnd('F', 'f');
				var c = C(g, "R 57 001", "Track 2 equivalent data (57) agrees with 5A, 5F24 and 5F30 and is well formed");
				if (t2 == null) Na(c, "tag 57 absent"); else
				{
					int sep = t2.IndexOf('D');
					if (pan5A == null) Note(c, "No 5A on this interface: track 2 is the source of the PAN."); else Expect(c, sep > 0 && t2.Substring(0, sep) == pan5A, "Tag 57: PAN matches tag 5A.", "Tag 57: PAN differs from 5A.");
					Expect(c, sep > 0, "Tag 57: field separator is half byte D.", "Tag 57: no D separator.");
					if (sep > 0 && t2.Length >= sep + 8)
					{
						string yymm = t2.Substring(sep + 1, 4), sc = t2.Substring(sep + 5, 3);
						Expect(c, int.TryParse(yymm.Substring(2, 2), out int mm) && mm is >= 1 and <= 12, "Tag 57: expiration date is in format YYMM.", $"Tag 57: expiration {yymm} is not a valid YYMM.");
						if (img.First("5F24") is { Length: 6 } e24) Expect(c, e24.Substring(0, 4) == yymm, "Expiration date in tag 57 matches 5F24.", "Expiration date in tag 57 differs from 5F24."); else Note(c, "No 5F24 on this interface: track 2 is the source of the expiry date.");
						Expect(c, sc[0] is '2' or '6', $"Service code {sc} starts with 2 or 6 (chip card).", $"Service code {sc} does not start with 2 or 6.");
						if (img.First("5F30") is { } s30) Expect(c, s30.TrimStart('0').PadLeft(3, '0') == sc, "Service code in tag 57 matches 5F30.", "Service code in tag 57 differs from 5F30.");
						Expect(c, t2.Length % 2 == 0, "Tag 57: discretionary data padded with F to a whole byte.", "Tag 57: odd number of digits.");
					}
				}
				c = C(g, "R 5A 001", "The application PAN is present");
				if (pan5A != null) Ok(c, "Application PAN (5A) is present.");
				else if (pan != null && clIface) { Ok(c, "No 5A in the contactless records; the PAN is carried in track 2 equivalent data (57), which the contactless kernels allow."); }
				else if (pan != null) Warn(c, "No 5A in the records; the PAN is only in track 2 equivalent data (57). 5A is mandatory for a contact application.");
				else Bad(c, "Application PAN missing: neither 5A nor track 2 (57) carries it.");
				c = C(g, "R 5A 002", "The application PAN is correctly formatted");
				if (pan == null) Na(c, "no PAN"); else { Expect(c, pan.Length is >= 8 and <= 19, "Application PAN has a correct length.", $"PAN length {pan.Length} is outside 8..19."); Expect(c, pan.All(char.IsDigit) && CertificationEngine.Luhn(pan), "Application PAN has a correct format (digits, Luhn).", "PAN is not all digits or fails the Luhn check."); }
				c = C(g, "R 5F20 001", "Format and length of the cardholder name (5F20)");
				// Not mandatory over contactless: a wrong name there is an observation, not a failure.
				Action<PvtCheck, string> NameBad = r.Interface == "contactless" ? Warn : Bad;
				if (img.First("5F20") is not { } n20) Na(c, r.Interface == "contactless" ? "tag 5F20 absent (not mandatory on the contactless interface)" : "tag 5F20 absent");
				else
				{
					if (n20.Length / 2 is >= 2 and <= 26) Ok(c, $"Cardholder name has a correct length: {n20.Length / 2} bytes."); else NameBad(c, $"Cardholder name length {n20.Length / 2} is outside 2..26.");
					if (IsAns(n20)) Ok(c, "Cardholder name has a correct format (ans)."); else NameBad(c, "Cardholder name has characters outside ans.");
					if (r.Interface == "contactless" && c.Status == PvtStatus.Warn) Note(c, "5F20 is optional on the contactless interface; the contact interface carries the name the terminal prints.");
				}
				c = C(g, "R 5F24 001", "The application expiration date is present");
				if (img.First("5F24") != null) Ok(c, "Application expiration date 5F24 is present.");
				else if (img.Expiry != null && clIface) Ok(c, "No 5F24 in the contactless records; the expiry (YYMM) is carried in track 2 equivalent data (57), which the contactless kernels allow.");
				else if (img.Expiry != null) Warn(c, "No 5F24 in the records; the expiry is only in track 2 (57). 5F24 is mandatory for a contact application.");
				else Bad(c, "Application expiration date missing: neither 5F24 nor track 2 (57) carries it.");
				c = C(g, "R 5F24 002", "The application expiration date is a valid YYMMDD");
				if (img.Expiry == null) Na(c, "no 5F24"); else Expect(c, ValidYymmdd(img.Expiry), "Application expiration date correctly formatted.", $"5F24 {img.Expiry} is not a valid YYMMDD.");
				c = C(g, "R 5F25 001", "The application effective date is a valid YYMMDD");
				if (img.Effective == null) Na(c, "no 5F25"); else Expect(c, ValidYymmdd(img.Effective), "Application effective date correctly formatted.", $"5F25 {img.Effective} is not a valid YYMMDD.");
				c = C(g, "R 5F25 002", "The effective date lies before the expiration date");
				if (img.Effective == null || img.Expiry == null) Na(c, "5F25 or 5F24 absent"); else Expect(c, string.CompareOrdinal(img.Effective, img.Expiry) < 0, "Application effective date lies before the expiration date.", "Effective date is not before the expiration date.");
				c = C(g, "R 5F28 001", "The issuer country code is correctly formatted");
				NumericCode(c, img.First("5F28"), "Issuer country code", true, Ok, Bad, Na);
				c = C(g, "R 5F30 001", "Format and length of the service code (5F30)");
				if (img.First("5F30") is not { } s30v) Na(c, "tag 5F30 absent"); else { Expect(c, s30v.Length == 4, "Service code has a correct length: 2 bytes.", $"Service code length {s30v.Length / 2} is not 2."); Expect(c, s30v.All(char.IsDigit) && s30v[0] == '0', "Service code has a correct format (n 3).", "Service code is not n 3."); }
				c = C(g, "R 5F34 001", "The PAN sequence number is correctly formatted");
				if (img.Psn == null) Na(c, "tag 5F34 absent"); else Expect(c, img.Psn.Length == 2 && img.Psn.All(char.IsDigit), "PAN sequence number has a correct length and format.", $"5F34 {img.Psn} is not n 2.");
				LengthRule(c = C(g, "R 9F05 001", "Application discretionary data (9F05) length"), img.First("9F05"), 1, 32, Ok, Bad, Na);
				LengthRule(C(g, "R 9F07 001", "Application usage control (9F07) length"), img.First("9F07"), 2, 2, Ok, Bad, Na);
				LengthRule(C(g, "R 9F08 001", "Application version number (9F08) length"), img.First("9F08"), 2, 2, Ok, Bad, Na);
				c = C(g, "R 9F0B 001", "Cardholder name extended (9F0B) format and length");
				if (img.First("9F0B") is not { } n0b) Na(c, "tag 9F0B absent"); else { Expect(c, n0b.Length / 2 is >= 27 and <= 45, "Cardholder name extended has a correct length.", "9F0B length is outside 27..45."); Expect(c, IsAns(n0b), "Cardholder name extended is ans.", "9F0B has characters outside ans."); }
				LengthRule(C(g, "R 9F0D 001", "IAC-Default (9F0D) length"), img.First("9F0D"), 5, 5, Ok, Bad, Na);
				LengthRule(C(g, "R 9F0E 001", "IAC-Denial (9F0E) length"), img.First("9F0E"), 5, 5, Ok, Bad, Na);
				c = C(g, "R 9F0E 002", "The issuer action codes do not conflict (denial bits not also in online or default)");
				if (img.First("9F0E") is not { Length: 10 } den) Na(c, "no IAC-Denial"); else
				{
					var d = HexUtil.Bytes(den); var on = HexUtil.Bytes((img.First("9F0F") ?? "0000000000").PadRight(10, '0')); var df = HexUtil.Bytes((img.First("9F0D") ?? "0000000000").PadRight(10, '0'));
					bool conflict = false;
					for (int i = 0; i < 5; i++) if ((d[i] & (on[i] | df[i])) != 0) conflict = true;
					Expect(c, !conflict, "No conflicts between the issuer action codes found.", "IAC-Denial shares bits with IAC-Online or IAC-Default.");
				}
				LengthRule(C(g, "R 9F0F 001", "IAC-Online (9F0F) length"), img.First("9F0F"), 5, 5, Ok, Bad, Na);
				LengthRule(C(g, "R 9F14 001", "Lower consecutive offline limit (9F14) length"), img.First("9F14"), 1, 1, Ok, Bad, Na);
				c = C(g, "R 9F1F 001", "Track 1 discretionary data (9F1F) length and format");
				if (img.First("9F1F") is not { } t1d) Na(c, "tag 9F1F absent"); else Expect(c, IsAns(t1d), "Track 1 discretionary data is ans.", "9F1F has characters outside ans.");
				LengthRule(C(g, "R 9F23 001", "Upper consecutive offline limit (9F23) length"), img.First("9F23"), 1, 1, Ok, Bad, Na);
				c = C(g, "R 9F3B 001", "Application reference currency (9F3B) format and length");
				if (img.First("9F3B") is not { } refCur) Na(c, "tag 9F3B absent"); else { Expect(c, refCur.Length % 4 == 0 && refCur.Length / 2 is >= 2 and <= 8, "Application reference currency has a correct length.", "9F3B length is not 2..8 bytes in pairs."); for (int i = 0; i + 4 <= refCur.Length; i += 4) Expect(c, IsoCodesDictionary.FindByNumeric(refCur.Substring(i + 1, 3)) != null, $"Currency {refCur.Substring(i, 4)} is a valid ISO 4217 code.", $"Currency {refCur.Substring(i, 4)} is not a known ISO 4217 code."); }
				c = C(g, "R 9F42 001", "Application currency code (9F42) length and format");
				NumericCode(c, img.First("9F42"), "Application currency code", false, Ok, Bad, Na);
				LengthRule(C(g, "R 9F43 001", "Application reference currency exponent (9F43) length"), img.First("9F43"), 1, 1, Ok, Bad, Na);
				LengthRule(C(g, "R 9F44 001", "Application currency exponent (9F44) length"), img.First("9F44"), 1, 1, Ok, Bad, Na);
				c = C(g, "R 9F4D 9F4F", "Log entry (9F4D) and log format (9F4F) are both present or both absent");
				bool has4D = Ber.Find(Ber.Find(Ber.Find(Ber.Inner6F(r.AppFciRaw), "A5") ?? "", "BF0C") ?? "", "9F4D") != null, has4F = r.LogFormat.Length > 0 || r.Data.ContainsKey("9F4F");
				if (!has4D && !has4F) Ok(c, "Neither log entry nor log format is present.");
				else if (has4D && has4F) Ok(c, "Both log entry and log format are present.");
				else Warn(c, has4D ? "Observation: log entry present but no log format (9F4F)." : "Observation: log format present but no log entry (9F4D) in the FCI.");
				c = C(g, "R 9F4F 001", "The log format (9F4F) is a correctly formatted DOL");
				if (!has4F) Na(c, "no 9F4F"); else DolCheck(c, r.LogFormat.Length > 0 ? r.LogFormat : r.Data["9F4F"], "Log format", true, Ok, Warn, Na);
			}

			// ── Consistency ICC / magnetic stripe ─────────────────────────
			MagstripeVersusChip(keys?.Magstripe, img, C, Ok, Bad, Note, Na);

			// ── Explicit selection FCI ───────────────────────────────────
			{
				string g = "Application FCI";
				string fci = r.AppFciRaw;
				string inner = Ber.Inner6F(fci);
				string a5 = Ber.Find(inner, "A5") ?? "";
				var c = C(g, "EXP FCI 010", "The explicitly selected application's FCI is a valid TLV structure");
				Expect(c, fci.Length > 0 && TlvValid(fci) && fci.StartsWith("6F"), "FCI of the ADF is formatted correctly.", "FCI of the ADF is not a well-formed 6F template.");
				c = C(g, "EXP FCI 015", "All data elements in the application FCI are present once");
				var d = Duplicates(fci);
				Expect(c, d.Count == 0, "All the data elements are present once in the FCI of the ADF.", "Repeated: " + string.Join(", ", d));
				c = C(g, "EXP FCI 020", "Tag 84 matches the AID that was selected");
				string? df = Ber.Find(inner, "84");
				Expect(c, df != null && df.StartsWith(r.Aid, StringComparison.OrdinalIgnoreCase), "The value of tag 84 in the FCI of the application is correct.", $"Tag 84 {df ?? "absent"} does not start with the selected AID {r.Aid}.");
				c = C(g, "EXP FCI 030", "Tag 50 (application label) presence, format and length");
				CheckLabel(c, Ber.Find(a5, "50"), "50", 1, 16, Ok, Bad, Na);
				c = C(g, "EXP FCI 040", "Tag 87 format and length");
				CheckPriority(c, Ber.Find(a5, "87"), Ok, Bad, Na);
				c = C(g, "EXP FCI 050", "Tag 9F11 value and length");
				CheckCodeTable(c, Ber.Find(a5, "9F11"), Ok, Bad, Na);
				c = C(g, "EXP FCI 060", "Tag 9F38 (PDOL) is correctly formatted");
				if (Ber.Find(a5, "9F38") is not { } pdol) Na(c, "no PDOL"); else DolCheck(c, pdol, "PDOL", true, Ok, Bad, Na);
				c = C(g, "EXP FCI 070", "Tag 5F2D has a correct value");
				CheckLanguage(c, Ber.Find(a5, "5F2D"), Ok, Bad, Na);
				string? bf0c = Ber.Find(a5, "BF0C");
				c = C(g, "EXP FCI 090", "At least one data element under tag BF0C");
				if (bf0c == null) Na(c, "tag BF0C absent"); else { Expect(c, TlvValid(bf0c), "Tag BF0C correctly TLV formatted.", "BF0C is not well-formed TLV."); Expect(c, Ber.Walk(bf0c).Any(), "At least one data element is present in BF0C.", "BF0C is empty."); }
				c = C(g, "EXP FCI 095", "The data under BF0C contains no 00 or FF padding");
				if (bf0c == null) Na(c, "tag BF0C absent"); else Expect(c, !HasPadding(bf0c), "No padding occurs in the FCI of the ADF.", "Padding bytes under BF0C.");
				c = C(g, "EXP FCI 100", "Tag 9F12 format and length");
				CheckLabel(c, Ber.Find(a5, "9F12"), "9F12", 1, 16, Ok, Bad, Na);
				OptionalFciTags(g, "EXP FCI", a5, bf0c, C, Ok, Bad, Na, true);
				c = C(g, "EXP FCI 170", "Tag 9F4D (log entry) length");
				if (Ber.Find(bf0c ?? "", "9F4D") is not { } le) Na(c, "tag 9F4D absent"); else Expect(c, le.Length == 4, "The length of tag 9F4D is correct.", $"9F4D length {le.Length / 2} is not 2.");
				foreach (var (id, what) in new[] { ("010", "distinct application label"), ("020", "distinct application preferred names"), ("030", "distinct application priority indicators") })
					Na(C("Application FCI", "INT EXP " + id, $"Explicitly selected applications have {what}"), r.Aids.Count < 2 ? "only one application" : "only the chosen application was selected in this run");
			}

			// ── Consistency PSE / explicit selection ─────────────────────
			{
				string g = "PSE vs application";
				string a5 = Ber.Find(Ber.Inner6F(r.AppFciRaw), "A5") ?? "";
				string? entry = DirectoryEntry(r, dirFci);
				var c = C(g, "PSE EXP 010", "The explicitly selected application is present in the directory");
				if (dirFci.Length == 0) Na(c, "no directory"); else Expect(c, entry != null, "Application found in the directory.", "The selected AID is not in the directory.");
				c = C(g, "PSE EXP 020", "Label, priority indicator, preferred name and issuer discretionary data are identical in the directory and the FCI");
				if (entry == null) Na(c, "no directory entry"); else
				{
					Note(c, $"AID of the explicitly selected application: {r.Aid}");
					Same(c, "Application label", Ber.Find(entry, "50"), Ber.Find(a5, "50"), Ok, Bad, text: true);
					Same(c, "Application priority indicator", Ber.Find(entry, "87"), Ber.Find(a5, "87"), Ok, Bad);
					Same(c, "Application preferred name", Ber.Find(entry, "9F12"), Ber.Find(a5, "9F12"), Ok, Bad, text: true);
					Same(c, "Issuer discretionary data", Ber.Find(entry, "73"), Ber.Find(a5, "BF0C"), Ok, Bad, lenient: true);
				}
				c = C(g, "PSE EXP 030", "The issuer code table index is the same in the directory FCI and the application");
				if (dirFci.Length == 0) Na(c, "no directory"); else Same(c, "Issuer code table index", Ber.Find(Ber.Find(Ber.Inner6F(dirFci), "A5") ?? "", "9F11"), Ber.Find(a5, "9F11"), Ok, Bad, lenient: true);
				c = C(g, "PSE EXP 040", "The language preference is the same in the directory FCI and the application");
				if (dirFci.Length == 0) Na(c, "no directory"); else Same(c, "Language preference", Ber.Find(Ber.Find(Ber.Inner6F(dirFci), "A5") ?? "", "5F2D"), Ber.Find(a5, "5F2D"), Ok, Bad, text: true);
			}

			SchemeChecks(r, img, scheme, C, Ok, Bad, Warn, Note, Na);
			return Segregate(list, r, txn, keys);
		}

		// ── Scheme test cases ────────────────────────────────────────────
		// Driven by the scheme definition (TagCatalog\<scheme>.json, or the
		// user's own in Screens > Schemes): the AID belongs to the scheme, the
		// data elements the scheme requires on this interface are present, the
		// IAD has the scheme's layout, and the kernel's own rules hold.
		private static void SchemeChecks(CardReadResult r, CardImage img, SchemeCatalog? scheme, Func<string, string, string, PvtCheck> C,
			Action<PvtCheck, string> Ok, Action<PvtCheck, string> Bad, Action<PvtCheck, string> Warn, Action<PvtCheck, string> Note, Action<PvtCheck, string> Na)
		{
			string g = scheme != null ? $"Scheme ({scheme.Name})" : "Scheme";
			bool contactless = r.Interface == "contactless" || r.GpoAc != null;
			string iface = contactless ? "contactless" : "contact";
			bool Present(string tag) =>
				img.First(tag) != null || r.Data.ContainsKey(tag) || Ber.Find(r.GpoResponse, tag) != null ||
				Ber.Find(Ber.Find(r.GenAcRaw, "77") ?? "", tag) != null || Ber.Find(Ber.Find(r.Fci, "A5") ?? r.Fci, tag) != null ||
				(tag is "5A" or "5F24" && contactless && img.Track2 != null);   // contactless kernels may carry the PAN / expiry in track 2

			var c = C(g, "SCH 001", "The application belongs to a defined scheme");
			if (scheme == null) { Warn(c, $"AID {r.Aid} matches no scheme definition. Add the scheme and its AIDs in Screens > Schemes so its test cases run."); return; }
			bool listed = scheme.Aids.Any(a => r.Aid.StartsWith(a, StringComparison.OrdinalIgnoreCase));
			bool rid = scheme.Rid.Length > 0 && r.Aid.StartsWith(scheme.Rid, StringComparison.OrdinalIgnoreCase);
			Ok(c, listed ? $"AID {r.Aid} is a listed {scheme.Name} application." : $"AID {r.Aid} carries the {scheme.Name} RID {scheme.Rid}.");
			if (!listed && rid && scheme.Aids.Count > 0) Note(c, $"The AID is not one of the listed {scheme.Name} AIDs ({string.Join(", ", scheme.Aids)}); add it to the scheme if it is a valid product.");

			var required = contactless ? scheme.RequiredContactless : scheme.RequiredContact;
			c = C(g, "SCH 010", $"Data elements {scheme.Name} requires on the {iface} interface are present");
			if (required.Count == 0) Na(c, $"the {scheme.Name} definition lists no required data elements for {iface}");
			else foreach (var t in required) { if (Present(t)) Ok(c, $"{t} present."); else Bad(c, $"{t} missing: {scheme.Name} requires it on the {iface} interface."); }

			var recommended = contactless ? scheme.RecommendedContactless : scheme.RecommendedContact;
			c = C(g, "SCH 015", $"Data elements {scheme.Name} recommends on the {iface} interface are present");
			if (recommended.Count == 0) Na(c, $"the {scheme.Name} definition lists no recommended data elements for {iface}");
			else foreach (var t in recommended) { if (Present(t)) Ok(c, $"{t} present."); else Warn(c, $"{t} not found; {scheme.Name} recommends it on the {iface} interface."); }

			c = C(g, "SCH 020", $"The issuer application data (9F10) has the {scheme.Name} layout");
			string iad = r.GpoAc?.Iad ?? Ber.Find(Ber.Find(r.GenAcRaw, "77") ?? "", "9F10") ?? img.First("9F10") ?? "";
			if (r.GenAcRaw.StartsWith("80") && iad.Length == 0 && r.GenAcRaw.Length > 26) iad = Ber.Find(r.GenAcRaw, "80")?.Substring(22) ?? "";
			if (scheme.IadPrefixes.Count == 0 && scheme.IadLengths.Count == 0) Na(c, $"no IAD layout is defined for {scheme.Name}");
			else if (iad.Length == 0) Na(c, "no IAD in this run (the card returns it with GENERATE AC, or in the GPO on contactless)");
			else
			{
				if (scheme.IadPrefixes.Count > 0)
				{
					if (scheme.IadPrefixes.Any(p => iad.StartsWith(p, StringComparison.OrdinalIgnoreCase))) Ok(c, $"IAD starts with {iad.Substring(0, 2)}, a {scheme.Name} layout ({string.Join(" / ", scheme.IadPrefixes)}).");
					else Bad(c, $"IAD starts with {iad.Substring(0, 2)}; {scheme.Name} uses {string.Join(" / ", scheme.IadPrefixes)}.");
				}
				if (scheme.IadLengths.Count > 0)
				{
					if (scheme.IadLengths.Contains(iad.Length / 2)) Ok(c, $"IAD is {iad.Length / 2} bytes, a {scheme.Name} length ({string.Join(" / ", scheme.IadLengths)}).");
					else Bad(c, $"IAD is {iad.Length / 2} bytes; {scheme.Name} uses {string.Join(" / ", scheme.IadLengths)}.");
				}
				var d = IadDecoder.Decode(iad, scheme.Name);
				Note(c, $"Decoded as {d.Format}.");
			}

			string aip = img.Aip ?? r.Aip;
			bool mastercard = scheme.Name.Contains("master", StringComparison.OrdinalIgnoreCase), visa = scheme.Name.Equals("Visa", StringComparison.OrdinalIgnoreCase);
			c = C(g, "SCH 030", "Mastercard contactless: the AIP announces EMV mode (byte 2 bit 8)");
			if (!mastercard || !contactless) Na(c, mastercard ? "contact interface" : $"not a Mastercard application");
			else if (aip.Length != 4) Bad(c, "No AIP.");
			else if ((Convert.ToInt32(aip.Substring(2, 2), 16) & 0x80) != 0) Ok(c, $"AIP {aip}: EMV contactless (M/Chip) mode supported.");
			else Bad(c, $"AIP {aip}: byte 2 bit 8 is not set, so the reader would fall back to mag-stripe mode.");

			c = C(g, "SCH 040", "Visa contactless: the card completes in the GPO (qVSDC)");
			if (!visa || !contactless) Na(c, visa ? "contact interface" : "not a Visa application");
			else if (r.GpoAc != null) Ok(c, $"The GPO response carries the cryptogram (CID {r.GpoAc.Cid}): qVSDC.");
			else Warn(c, "The GPO response carries no cryptogram: the card does not run qVSDC on this interface.");

			c = C(g, "SCH 050", "The application carries a label (50) for the terminal to display");
			string? label = Ber.Find(Ber.Find(r.Fci, "A5") ?? r.Fci, "50") ?? img.First("50");
			if (label != null) Ok(c, $"Application label present (\"{System.Text.Encoding.ASCII.GetString(HexUtil.Bytes(label))}\")."); else Warn(c, "No application label (50) in the FCI.");

			// The contactless kernel the PPSE entry announces (EMV Book B §3.3.2: 9F2A
			// byte 1, b8-b7 = kernel type, b6-b1 = short kernel ID) must be the scheme's kernel.
			c = C(g, "SCH 060", $"The PPSE announces the {scheme.Name} contactless kernel (9F2A)");
			string bf0c = Ber.Find(Ber.Find(Ber.Inner6F(r.PpseFciRaw), "A5") ?? "", "BF0C") ?? "";
			// Only the selected application's own entry: on a multi-application card
			// another entry carries another application's kernel.
			var entry = Ber.All(bf0c, "61").FirstOrDefault(e => (Ber.Find(e, "4F") ?? "").Equals(r.Aid, StringComparison.OrdinalIgnoreCase));
			if (scheme.Kernel.Length == 0) Na(c, $"no fixed kernel is defined for {scheme.Name}");
			else if (r.PpseFciRaw.Length == 0) Na(c, "no PPSE on this interface");
			else if (entry == null) Na(c, $"the PPSE has no entry for the selected application {r.Aid}");
			else if (Ber.Find(entry, "9F2A") is not { Length: >= 2 } kid) Ok(c, $"No kernel identifier (9F2A) in the PPSE entry: the terminal picks kernel {scheme.Kernel} from the AID, which is allowed.");
			else
			{
				int b1 = Convert.ToInt32(kid.Substring(0, 2), 16);
				int type = b1 >> 6, shortId = b1 & 0x3F, want = Convert.ToInt32(scheme.Kernel, 16);
				if (type != 0)
					// A domestic kernel's short ID is assigned locally, so it cannot be compared with the international kernel IDs.
					Warn(c, $"Observation: kernel identifier {kid} names a domestic kernel (type {(type == 2 ? "10" : type == 3 ? "11" : "01")}, short ID {shortId}); {scheme.Name} cards normally announce international kernel {want}.");
				else if (shortId == want) Ok(c, $"Kernel identifier {kid}: kernel {shortId}, as {scheme.Name} requires.");
				else Bad(c, $"Kernel identifier {kid} names kernel {shortId}; {scheme.Name} cards use kernel {want}.");
			}
		}

		// Groups named by where the case belongs (Contact · …, Contactless · …,
		// Magstripe · …), and the cases the operator did not plan left out:
		// no stripe data → no stripe cases, no PIN → no PIN case, no script →
		// no MAC-key case, no transaction → no AC-key case, no ODA → no
		// DDA / CDA decipher cases. Cases this tool can never perform are left out too.
		private static List<PvtCheck> Segregate(List<PvtCheck> list, CardReadResult r, LiveTransactionResult? txn, LiveTransactionOptions? keys)
		{
			bool transaction = txn != null && !txn.OdaOnly;
			bool oda = txn != null && (txn.OdaOnly || keys == null || keys.Oda != OdaChoice.None);
			bool stripe = keys?.Magstripe is { } m && (m.Track1.Length > 0 || m.Track2.Length > 0);
			bool pin = transaction && keys != null && keys.OfflinePin.Length > 0;
			bool script = transaction && keys != null && keys.Script != ScriptChoice.None;
			var never = new HashSet<string> { "CompareChipEmb", "TEMPLATE CHK", "Check ENC Key" };
			list.RemoveAll(c => never.Contains(c.Id));
			list.RemoveAll(c => c.Group is "MagStripe" or "ICC vs magstripe" && !stripe);
			list.RemoveAll(c => c.Id == "PIN" && !pin);
			list.RemoveAll(c => c.Id == "Check MAC Key" && !script);
			list.RemoveAll(c => c.Id == "Check AC Key" && !transaction);
			list.RemoveAll(c => (c.Id.StartsWith("DDA Decipher") || c.Id.StartsWith("CDA Decipher") || c.Id.StartsWith("Internal Authenticate")) && !oda);
			string iface = r.Interface == "contactless" ? "Contactless" : r.Interface == "contact" ? "Contact" : "Card";
			foreach (var c in list)
				c.Group = c.Group switch { "MagStripe" => "Magstripe · tracks", "ICC vs magstripe" => "Magstripe · against chip", _ => $"{iface} · {c.Group}" };
			return list;
		}

		// ── Magnetic stripe ──────────────────────────────────────────────
		// The stripe is typed in (this tool has no stripe reader); the checks
		// are the ones a validation tool makes on the swiped tracks.
		public sealed class Tracks
		{
			public string Pan1 = "", Name = "", Exp1 = "", Sc1 = "", Dd1 = "", Pan2 = "", Exp2 = "", Sc2 = "", Dd2 = "";
			public bool Has1, Has2, Format1Ok, Format2Ok;
			public readonly List<string> Problems1 = new(), Problems2 = new();
			public string Raw1 = "", Raw2 = "";
		}

		public static Tracks ParseTracks(MagstripeInput m)
		{
			var t = new Tracks { Raw1 = (m.Track1 ?? "").Trim(), Raw2 = (m.Track2 ?? "").Trim() };
			// Typed with or without sentinels; anything after the end sentinel (LRC) is dropped.
			static string Payload(string raw, char start) { string s = raw.Trim(); if (s.StartsWith(start)) s = s.Substring(1); int q = s.IndexOf('?'); if (q >= 0) s = s.Substring(0, q); return s.Trim(); }
			if (t.Raw2.Length > 0)
			{
				t.Has2 = true;
				string s = Payload(t.Raw2, ';');
				if (t.Raw2.Length > 40) t.Problems2.Add($"Track 2 is {t.Raw2.Length} characters; ISO 7813 allows 37 plus sentinels and LRC.");
				int sep = s.IndexOfAny(new[] { '=', 'D', 'd' });
				if (sep < 0) { t.Problems2.Add("Track 2 has no field separator (=)."); }
				else
				{
					t.Pan2 = s.Substring(0, sep); string rest = s.Substring(sep + 1);
					if (t.Pan2.Length is < 8 or > 19 || !t.Pan2.All(char.IsDigit)) t.Problems2.Add($"Track 2 PAN \"{t.Pan2}\" is not 8..19 digits.");
					if (rest.Length < 7) t.Problems2.Add("Track 2 is too short for expiry date and service code.");
					else
					{
						t.Exp2 = rest.Substring(0, 4); t.Sc2 = rest.Substring(4, 3); t.Dd2 = rest.Substring(7);
						if (!(t.Exp2.All(char.IsDigit) && int.Parse(t.Exp2.Substring(2)) is >= 1 and <= 12)) t.Problems2.Add($"Track 2 expiry \"{t.Exp2}\" is not YYMM.");
						if (!t.Sc2.All(char.IsDigit)) t.Problems2.Add($"Track 2 service code \"{t.Sc2}\" is not 3 digits.");
						if (!t.Dd2.All(char.IsDigit)) t.Problems2.Add("Track 2 discretionary data is not numeric.");
					}
				}
				t.Format2Ok = t.Problems2.Count == 0;
			}
			if (t.Raw1.Length > 0)
			{
				t.Has1 = true;
				string s = Payload(t.Raw1, '%');
				if (t.Raw1.Length > 82) t.Problems1.Add($"Track 1 is {t.Raw1.Length} characters; ISO 7813 allows 79 plus sentinels and LRC.");
				if (s.Length == 0 || s[0] != 'B') t.Problems1.Add("Track 1 format code is not B.");
				var parts = (s.Length > 0 ? s.Substring(1) : "").Split('^');
				if (parts.Length < 3) t.Problems1.Add("Track 1 does not have the two ^ separators (PAN ^ name ^ rest).");
				else
				{
					t.Pan1 = parts[0]; t.Name = parts[1]; string rest = parts[2];
					if (t.Pan1.Length is < 8 or > 19 || !t.Pan1.All(char.IsDigit)) t.Problems1.Add($"Track 1 PAN \"{t.Pan1}\" is not 8..19 digits.");
					if (t.Name.Length is < 2 or > 26) t.Problems1.Add($"Track 1 name is {t.Name.Length} characters; 2..26 allowed.");
					if (rest.Length < 7) t.Problems1.Add("Track 1 is too short for expiry date and service code.");
					else
					{
						t.Exp1 = rest.Substring(0, 4); t.Sc1 = rest.Substring(4, 3); t.Dd1 = rest.Substring(7);
						if (!(t.Exp1.All(char.IsDigit) && int.Parse(t.Exp1.Substring(2)) is >= 1 and <= 12)) t.Problems1.Add($"Track 1 expiry \"{t.Exp1}\" is not YYMM.");
						if (!t.Sc1.All(char.IsDigit)) t.Problems1.Add($"Track 1 service code \"{t.Sc1}\" is not 3 digits.");
					}
				}
				t.Format1Ok = t.Problems1.Count == 0;
			}
			return t;
		}

		private static void MagstripeChecks(MagstripeInput? m, CardImage? img, Func<string, string, string, PvtCheck> C, Action<PvtCheck, string> Ok, Action<PvtCheck, string> Bad, Action<PvtCheck, string> Warn, Action<PvtCheck, string> Note, Action<PvtCheck, string> Na)
		{
			const string g = "MagStripe";
			if (m == null || (m.Track1.Length == 0 && m.Track2.Length == 0))
			{
				foreach (var id in new[] { "010", "020", "030", "035", "040", "045", "050", "110", "120", "140", "145", "150", "155", "200", "310" })
					Na(C(g, "MagStripe " + id, "Magnetic stripe track checks"), "no stripe data entered (Run Transaction → magnetic stripe test cases); the chip's track 2 equivalent data is checked under R 57 001");
				return;
			}
			var t = ParseTracks(m);
			void Expect(PvtCheck c, bool ok, string pass, string fail) { if (ok) Ok(c, pass); else Bad(c, fail); }
			var c = C(g, "MagStripe 010", "Track 2 is present and formatted as ISO 7813: PAN, = separator, YYMM, service code, discretionary data");
			if (!t.Has2) Bad(c, "Track 2 was not entered."); else if (t.Format2Ok) Ok(c, $"Track 2 well formed: PAN {Mask(t.Pan2)}, expiry {t.Exp2}, service code {t.Sc2}, {t.Dd2.Length} digits of discretionary data."); else foreach (var p in t.Problems2) Bad(c, p);
			c = C(g, "MagStripe 020", "Track 1 is present and formatted as ISO 7813: format code B, PAN ^ name ^ YYMM, service code, discretionary data");
			if (!t.Has1) Na(c, "track 1 not entered"); else if (t.Format1Ok) Ok(c, $"Track 1 well formed: PAN {Mask(t.Pan1)}, name \"{t.Name}\", expiry {t.Exp1}, service code {t.Sc1}."); else foreach (var p in t.Problems1) Bad(c, p);
			c = C(g, "MagStripe 030", "The PAN is the same on track 1 and track 2");
			if (!t.Has1 || !t.Has2) Na(c, "both tracks are needed"); else Expect(c, t.Pan1 == t.Pan2, "PAN is identical on both tracks.", $"PAN differs: track 1 {Mask(t.Pan1)}, track 2 {Mask(t.Pan2)}.");
			c = C(g, "MagStripe 035", "The expiry date is the same on track 1 and track 2");
			if (!t.Has1 || !t.Has2) Na(c, "both tracks are needed"); else Expect(c, t.Exp1 == t.Exp2, "Expiry date is identical on both tracks.", $"Expiry differs: track 1 {t.Exp1}, track 2 {t.Exp2}.");
			c = C(g, "MagStripe 040", "The service code is the same on track 1 and track 2");
			if (!t.Has1 || !t.Has2) Na(c, "both tracks are needed"); else Expect(c, t.Sc1 == t.Sc2, "Service code is identical on both tracks.", $"Service code differs: track 1 {t.Sc1}, track 2 {t.Sc2}.");
			string sc = t.Sc2.Length == 3 ? t.Sc2 : t.Sc1;
			c = C(g, "MagStripe 045", "The service code says a chip is present (first digit 2 or 6)");
			if (sc.Length != 3) Na(c, "no service code"); else Expect(c, sc[0] is '2' or '6', $"Service code {sc}: first digit {sc[0]} marks an IC card (use the chip where possible).", $"Service code {sc}: first digit {sc[0]} does not announce a chip; a chip card must use 2 or 6.");
			string pan = t.Pan2.Length > 0 ? t.Pan2 : t.Pan1;
			c = C(g, "MagStripe 050", "The PAN on the stripe passes the Luhn check");
			if (pan.Length == 0) Na(c, "no PAN"); else Expect(c, pan.All(char.IsDigit) && CertificationEngine.Luhn(pan), $"PAN {Mask(pan)} passes the Luhn check.", $"PAN {Mask(pan)} fails the Luhn check.");
			c = C(g, "MagStripe 110", "The cardholder name on track 1 is SURNAME/FIRST NAME in the allowed character set");
			if (!t.Has1 || t.Name.Length == 0) Na(c, "no name on track 1"); else
			{
				Expect(c, t.Name.Contains('/'), $"Name \"{t.Name}\" has the surname / first-name separator.", $"Name \"{t.Name}\" has no / separator between surname and first name.");
				Expect(c, t.Name.All(ch => ch is >= ' ' and <= '_' && ch != '^'), "Name uses only the track 1 character set (space to _).", "Name has characters outside the track 1 set (upper case, digits, space, / . - , ').");
			}
			c = C(g, "MagStripe 120", "The expiry date on the stripe is not in the past");
			string exp = t.Exp2.Length == 4 ? t.Exp2 : t.Exp1;
			if (exp.Length != 4 || !exp.All(char.IsDigit)) Na(c, "no expiry date"); else
			{
				var last = new DateTime(2000 + int.Parse(exp.Substring(0, 2)), Math.Clamp(int.Parse(exp.Substring(2, 2)), 1, 12), 1).AddMonths(1).AddDays(-1);
				Expect(c, last >= DateTime.Today, $"Stripe expires {last:yyyy-MM-dd}.", $"Stripe expired on {last:yyyy-MM-dd}.");
			}
			c = C(g, "MagStripe 140", "Track 2 discretionary data is numeric and fits the track");
			if (!t.Has2 || !t.Format2Ok) Na(c, "track 2 not usable"); else Expect(c, t.Dd2.All(char.IsDigit) && t.Pan2.Length + 1 + 4 + 3 + t.Dd2.Length <= 37, $"Discretionary data {t.Dd2.Length} digits; track 2 payload {t.Pan2.Length + 8 + t.Dd2.Length} of 37 characters.", "Discretionary data is not numeric or the track exceeds 37 characters.");
			c = C(g, "MagStripe 145", "Track 1 discretionary data fits the track");
			if (!t.Has1 || !t.Format1Ok) Na(c, "track 1 not usable"); else Expect(c, 1 + t.Pan1.Length + 1 + t.Name.Length + 1 + 7 + t.Dd1.Length <= 79, $"Track 1 payload {1 + t.Pan1.Length + 2 + t.Name.Length + 7 + t.Dd1.Length} of 79 characters.", "Track 1 exceeds 79 characters.");
			c = C(g, "MagStripe 150", "The CVV field at the given offset of track 2 is 3 digits");
			if (!t.Has2 || !t.Format2Ok) Na(c, "track 2 not usable"); else if (m.Track2Offset is not { } off) Na(c, "no track 2 CVV offset given"); else Expect(c, off >= 0 && off + 3 <= t.Dd2.Length && t.Dd2.Substring(off, 3).All(char.IsDigit), $"CVV field at track 2 offset {off}: {(off >= 0 && off < t.Dd2.Length ? t.Dd2.Substring(off, Math.Min(3, t.Dd2.Length - off)) : "")}.", $"Offset {off} is outside the {t.Dd2.Length}-digit discretionary data of track 2.");
			c = C(g, "MagStripe 155", "The CVV field at the given offset of track 1 is 3 digits and equals the CVV on track 2");
			if (!t.Has1 || !t.Format1Ok) Na(c, "track 1 not usable"); else if (m.Track1Offset is not { } off1) Na(c, "no track 1 CVV offset given");
			else if (off1 < 0 || off1 + 3 > t.Dd1.Length) Bad(c, $"Offset {off1} is outside the {t.Dd1.Length}-character discretionary data of track 1.");
			else
			{
				string cvv1 = t.Dd1.Substring(off1, 3);
				Expect(c, cvv1.All(char.IsDigit), $"CVV field at track 1 offset {off1}: {cvv1}.", $"CVV field at track 1 offset {off1} ({cvv1}) is not 3 digits.");
				if (m.Track2Offset is { } off2 && t.Has2 && off2 >= 0 && off2 + 3 <= t.Dd2.Length) Expect(c, cvv1 == t.Dd2.Substring(off2, 3), "Track 1 and track 2 carry the same CVV.", $"Track 1 CVV {cvv1} differs from track 2 CVV {t.Dd2.Substring(off2, 3)}.");
			}
			c = C(g, "MagStripe 200", "Track framing: the payload is read whether or not the sentinels (% ; ?) and LRC were typed");
			if (!t.Has2) Na(c, "no track 2"); else
			{
				Ok(c, t.Raw2.StartsWith(';') || t.Raw2.Contains('?') ? "Track 2 typed with its sentinels; payload taken between them." : "Track 2 typed as payload only (no sentinels); accepted.");
				if (t.Has1) Ok(c, t.Raw1.StartsWith('%') || t.Raw1.Contains('?') ? "Track 1 typed with its sentinels; payload taken between them." : "Track 1 typed as payload only (no sentinels); accepted.");
			}
			c = C(g, "MagStripe 310", "Each service code digit is a value ISO 7813 defines");
			if (sc.Length != 3) Na(c, "no service code"); else
			{
				Expect(c, "125679".Contains(sc[0]), $"Digit 1 = {sc[0]}: {ServiceCode1(sc[0])}.", $"Digit 1 = {sc[0]} is not defined (1, 2, 5, 6, 7, 9).");
				Expect(c, "024".Contains(sc[1]), $"Digit 2 = {sc[1]}: {ServiceCode2(sc[1])}.", $"Digit 2 = {sc[1]} is not defined (0, 2, 4).");
				Expect(c, "01234567".Contains(sc[2]), $"Digit 3 = {sc[2]}: {ServiceCode3(sc[2])}.", $"Digit 3 = {sc[2]} is not defined (0..7).");
			}
		}

		private static void MagstripeVersusChip(MagstripeInput? m, CardImage img, Func<string, string, string, PvtCheck> C, Action<PvtCheck, string> Ok, Action<PvtCheck, string> Bad, Action<PvtCheck, string> Note, Action<PvtCheck, string> Na)
		{
			const string g = "ICC vs magstripe";
			if (m == null || (m.Track1.Length == 0 && m.Track2.Length == 0))
			{
				foreach (var id in new[] { "1", "2", "3", "4", "5", "6" }) Na(C(g, "R MagStripe " + id, "Magnetic stripe against chip data"), "no stripe data entered (Run Transaction → magnetic stripe test cases)");
				return;
			}
			var t = ParseTracks(m);
			void Expect(PvtCheck c, bool ok, string pass, string fail) { if (ok) Ok(c, pass); else Bad(c, fail); }
			string pan = t.Pan2.Length > 0 ? t.Pan2 : t.Pan1, exp = t.Exp2.Length == 4 ? t.Exp2 : t.Exp1, sc = t.Sc2.Length == 3 ? t.Sc2 : t.Sc1;
			string? chipPan = img.PanDigits, chipT2 = img.Track2?.ToUpperInvariant();
			string chipSc = "", chipDd = "", chipExp = img.Expiry is { Length: 6 } e5 ? e5.Substring(0, 4) : "";
			if (chipT2 != null && chipT2.IndexOf('D') is var sep && sep > 0 && chipT2.Length >= sep + 8) { chipSc = chipT2.Substring(sep + 5, 3); chipDd = chipT2.Substring(sep + 8).TrimEnd('F'); }
			var c = C(g, "R MagStripe 1", "The PAN on the stripe equals the application PAN (5A) on the chip");
			if (pan.Length == 0 || chipPan == null) Na(c, "PAN missing on the stripe or the chip"); else Expect(c, pan == chipPan, "Stripe PAN equals the chip PAN.", $"Stripe PAN {Mask(pan)} differs from chip PAN {Mask(chipPan)}.");
			c = C(g, "R MagStripe 2", "The expiry date on the stripe equals the application expiration date (5F24)");
			if (exp.Length != 4 || chipExp.Length != 4) Na(c, "expiry missing on the stripe or the chip"); else Expect(c, exp == chipExp, $"Stripe expiry {exp} equals the chip expiry (5F24 {img.Expiry}).", $"Stripe expiry {exp} differs from chip 5F24 {img.Expiry}.");
			c = C(g, "R MagStripe 3", "The service code on the stripe equals the chip's (track 2 equivalent data / 5F30)");
			string chipSc2 = chipSc.Length == 3 ? chipSc : img.First("5F30") is { } s30 ? s30.TrimStart('0').PadLeft(3, '0') : "";
			if (sc.Length != 3 || chipSc2.Length != 3) Na(c, "service code missing on the stripe or the chip"); else Expect(c, sc == chipSc2, $"Service code {sc} is the same on stripe and chip.", $"Stripe service code {sc} differs from chip {chipSc2}.");
			c = C(g, "R MagStripe 4", "The cardholder name on track 1 equals the chip's cardholder name (5F20)");
			string chipName = img.First("5F20") is { } n20 && HexUtil.IsHex(n20) ? System.Text.Encoding.ASCII.GetString(HexUtil.Bytes(n20)).Trim() : "";
			if (!t.Has1 || t.Name.Length == 0 || chipName.Length == 0) Na(c, "name missing on track 1 or the chip"); else Expect(c, t.Name.Trim().Equals(chipName, StringComparison.OrdinalIgnoreCase), $"Name \"{t.Name.Trim()}\" is the same on stripe and chip.", $"Stripe name \"{t.Name.Trim()}\" differs from chip 5F20 \"{chipName}\".");
			c = C(g, "R MagStripe 5", "The CVV on the stripe differs from the iCVV in the chip's track 2 equivalent data (same offset)");
			if (m.Track2Offset is not { } off) Na(c, "no track 2 CVV offset given"); else if (t.Dd2.Length == 0 || chipDd.Length == 0) Na(c, "discretionary data missing on the stripe or the chip");
			else if (off < 0 || off + 3 > t.Dd2.Length || off + 3 > chipDd.Length) Bad(c, $"Offset {off} is outside the discretionary data (stripe {t.Dd2.Length} digits, chip {chipDd.Length} digits).");
			else
			{
				string cvv = t.Dd2.Substring(off, 3), icvv = chipDd.Substring(off, 3);
				Note(c, $"Stripe CVV at offset {off}: {cvv}; chip field at offset {off}: {icvv}.");
				Expect(c, cvv != icvv, "The chip carries a different value (iCVV) from the stripe's CVV, as it must.", "The chip's track 2 carries the same CVV as the stripe: the iCVV is missing, so a chip read could clone the stripe.");
				Expect(c, cvv.All(char.IsDigit) && icvv.All(char.IsDigit), "Both fields are 3 digits.", "A CVV field is not numeric.");
			}
			c = C(g, "R MagStripe 6", "The CVV on track 1 differs from the chip's track 1 discretionary data (9F1F) at the same offset");
			string chipDd1 = img.First("9F1F") is { } t1d && HexUtil.IsHex(t1d) ? System.Text.Encoding.ASCII.GetString(HexUtil.Bytes(t1d)).Trim() : "";
			if (m.Track1Offset is not { } o1) Na(c, "no track 1 CVV offset given"); else if (!t.Has1 || t.Dd1.Length == 0) Na(c, "no track 1 entered"); else if (chipDd1.Length == 0) Na(c, "the chip carries no track 1 discretionary data (9F1F)");
			else if (o1 < 0 || o1 + 3 > t.Dd1.Length || o1 + 3 > chipDd1.Length) Bad(c, $"Offset {o1} is outside the discretionary data (stripe {t.Dd1.Length}, chip {chipDd1.Length} characters).");
			else
			{
				string cvv = t.Dd1.Substring(o1, 3), icvv = chipDd1.Substring(o1, 3);
				Note(c, $"Stripe track 1 CVV at offset {o1}: {cvv}; chip 9F1F field at offset {o1}: {icvv}.");
				Expect(c, cvv != icvv, "The chip's track 1 data carries a different value from the stripe's CVV, as it must.", "The chip's 9F1F carries the same CVV as the stripe track 1.");
			}
		}

		// MMYY → the last day of that month; null when absent or malformed.
		private static DateTime? ExpiryDate(string? mmyy) =>
			mmyy is { Length: 4 } && mmyy.All(char.IsDigit) && int.Parse(mmyy.Substring(0, 2)) is >= 1 and <= 12 and var mm
				? new DateTime(2000 + int.Parse(mmyy.Substring(2, 2)), mm, 1).AddMonths(1).AddDays(-1) : null;

		private static string Mask(string pan) => pan.Length > 12 ? pan.Substring(0, 6) + new string('X', pan.Length - 10) + pan.Substring(pan.Length - 4) : pan.Length > 4 ? new string('X', pan.Length - 4) + pan.Substring(pan.Length - 4) : pan;
		private static string ServiceCode1(char d) => d switch { '1' => "international, no chip", '2' => "international, chip preferred", '5' => "national, no chip", '6' => "national, chip preferred", '7' => "private, no interchange", '9' => "test", _ => "undefined" };
		private static string ServiceCode2(char d) => d switch { '0' => "normal authorisation", '2' => "online authorisation by issuer", '4' => "online by issuer except under bilateral agreement", _ => "undefined" };
		private static string ServiceCode3(char d) => d switch { '0' => "no restrictions, PIN required", '1' => "no restrictions", '2' => "goods and services only", '3' => "ATM only, PIN required", '4' => "cash only", '5' => "goods and services, PIN required", '6' => "no restrictions, PIN if PIN pad", '7' => "goods and services, PIN if PIN pad", _ => "undefined" };

		// ── Suggested action for a failed or observed check ──────────────
		public static string Suggestion(PvtCheck c)
		{
			string id = c.Id, first = c.Lines.FirstOrDefault(l => l.StartsWith("✘") || l.StartsWith("!")) ?? "";
			if (id.StartsWith("ATR")) return "Correct the ATR in the chip operating-system profile: TS 3B or 3F, T0 announcing the interface and historical bytes actually sent, TA1 11 or 13 for the basic ATR, TB1 absent or 00, TD1 offering T=0 or T=1 first. The ATR is set by the card manufacturer, so raise it with them if the personalisation cannot change it.";
			if (id.StartsWith("PSE FCI") || id.StartsWith("PPSE FCI")) return "Fix the directory FCI in the personalisation data (the PSE / PPSE DGI): 6F holding only 84 (the DDF name 1PAY.SYS.DDF01 or 2PAY.SYS.DDF01) and A5; A5 holding 88 (SFI 1..10), 5F2D (pairs of lowercase ISO 639 codes), 9F11 (01..10) and BF0C; no 00 / FF padding and no tag twice. Optional tags under BF0C must keep their standard format (BIC 8 or 11, IBAN 5..34, 5F55 two capitals, 5F56 a known alpha-3 code, 42 three bytes numeric, 9F4D two bytes).";
			if (id.StartsWith("PSE REC")) return "Correct the directory record (SFI from tag 88 of the PSE FCI): a 70 template of 61 entries, each with 4F (AID 5..16 bytes), 50 (label 1..16, alphanumerics and space), optional 87 (one byte, RFU bits 7..5 zero), 9F12 (1..16 ans) and 73; no 9D, no padding, no tag twice, record at most 254 bytes.";
			if (id.StartsWith("INT PSE") || id.StartsWith("PSE EXP") || id.StartsWith("INT EXP")) return "Make the directory entry and the application FCI agree: the AID in 4F must equal tag 84 of the selected application, and label (50), priority (87), preferred name (9F12), code table (9F11) and language (5F2D) must be the same wherever they appear. Give every listed application a distinct label, name and priority.";
			if (id.StartsWith("EXP FCI")) return "Fix the application FCI (SELECT response): 6F holding 84 equal to the AID and A5 holding 50 (1..16 alphanumerics), 87 (one byte), 9F11 (01..10), 9F12 (1..16 ans), 5F2D, 9F38 (a well-formed PDOL of tag-length pairs) and BF0C with at least one element and no padding; 9F4D two bytes.";
			if (id.StartsWith("IssuerPublicKeyCertificate")) return "Re-issue the issuer public key certificate (90) from the scheme CA named by 8F: format 02, issuer identifier equal to the leftmost 3..8 PAN digits padded with F, MMYY expiry after the application expiry, algorithm indicators 01, key length and exponent length right, 9F32 equal to 03 or 01 00 01, remainder in 92, hash over the whole key field. The certificate must be exactly the CA modulus length and signed by that CA key; check that the CA key loaded under CA keys is the one of this RID and index.";
			if (id.StartsWith("ICCPublicKeyCertificate") || id.StartsWith("ICCPINEnc")) return "Regenerate the ICC certificate (9F46 / 9F2D) with the issuer private key over exactly the static data the card presents: the records the AFL marks for authentication (SFI 1..10 without the 70 wrapper) followed by the AIP when 9F4A lists 82. Its PAN must equal 5A, expiry after the application expiry, key lengths and remainders (9F48 / 9F2F) consistent, exponent 9F47 / 9F2E equal to 03 or 01 00 01. Any change to a signed record after signing breaks the hash.";
			if (id.StartsWith("SDA Decipher")) return "The signed static application data (93) does not recover: it was signed over different data or with a different issuer key. Regenerate 93 with the issuer private key over the AFL-marked records (plus the AIP when 9F4A lists 82) exactly as personalised, or remove SDA from the AIP.";
			if (id.StartsWith("DDA Decipher") || id.StartsWith("CDA Decipher")) return "The dynamic signature does not recover with the ICC public key: the ICC private key on the card does not belong to the certified public key, or the signed data differs (DDOL for DDA; PDOL, CDOL and response data for CDA). Personalise the ICC key pair and its certificate together, and check the DDOL (9F49) and CDOL1 contain the unpredictable number.";
			if (id.Contains("MandatoryDataElements")) return "Add the missing data elements to the records: 8F (CA index), 90 (issuer certificate), 92, 9F32 for all methods; 93 for SDA; 9F46, 9F47, 9F48 (and 9F49) for DDA; 8C as well for CDA. If the card is not meant to support that method, clear the corresponding bit in the AIP instead, and drop 93 when SDA is not supported.";
			if (id.StartsWith("Internal Authenticate")) return "The INTERNAL AUTHENTICATE response must contain only the signed dynamic application data (format 1, or a 77 template with just 9F4B). Remove any other object from the response in the chip profile.";
			if (id.StartsWith("CVM")) return "Fix the CVM list (8E): two 4-byte amounts followed by 2-byte rules; CVM codes among 00..05, 1E, 1F, 3F (bit 7 = apply next on failure, bit 8 zero) and conditions 00..09 or 80..FF; no rule after a 'no CVM, always' fail-stop rule because it can never be used. AIP byte 1 bit 5 must be set when a CVM list is present and clear when it is not.";
			if (id.StartsWith("GAC")) return "Correct the data object lists: CDOL1 (8C) and CDOL2 (8D) and TDOL (97) are tag-length pairs only, every tag known to the scheme, lengths as EMV defines them (9F02 06, 9F03 06, 9F1A 02, 95 05, 5F2A 02, 9A 03, 9C 01, 9F37 04). The GENERATE AC response must be a 77 template with 9F27, 9F36, 9F26 or 9F4B, 9F10, or format 1 (80), with no object twice.";
			if (id.StartsWith("GPO")) return "Fix the GET PROCESSING OPTIONS response in the chip profile: AIP (82) two bytes with RFU bits zero, returned only by the GPO; AFL (94) in 4-byte entries with SFI 1..30 in the top 5 bits, first record 1 or more, last not before first, and the offline-authentication count within the range; no data element twice.";
			if (id.StartsWith("RAD")) return "Fix the records: each READ RECORD answer is a 70 template at most 254 bytes, correctly TLV formatted, with no data element repeated across records, no zero-length element, and none of the tags that belong to the FCI, the GPO or GET DATA (82, 94, 9F27, 9F36, 9F13, 9F17, 84, A5, 50, 87, 9F12...). Tags not in the catalogue should be added to the scheme catalogue if they are legitimate proprietary tags.";
			if (id.StartsWith("R 57")) return "Rebuild track 2 equivalent data (57) from the chip data: PAN exactly as 5A, separator D, expiry YYMM equal to 5F24, service code equal to 5F30 and starting with 2 or 6, discretionary data with the iCVV, and F padding to a whole byte.";
			if (id.StartsWith("R 5A")) return "Correct the application PAN (5A): 8..19 digits, compressed numeric with F padding, passing the Luhn check, identical in 5A, 57 and the ICC certificate.";
			if (id.StartsWith("R 5F20") || id.StartsWith("R 9F0B")) return "Correct the cardholder name: 5F20 is 2..26 characters (9F0B 27..45) from the ans set, SURNAME/FIRST NAME with the / separator, upper case, no control characters.";
			if (id.StartsWith("R 5F24") || id.StartsWith("R 5F25")) return "Correct the dates: 5F24 and 5F25 are YYMMDD numeric with a real month and day, the effective date before the expiry date, and the expiry not before the certificate expiry dates.";
			if (id.StartsWith("R 5F28") || id.StartsWith("R 9F42") || id.StartsWith("R 9F3B")) return "Use a valid ISO numeric code: 5F28 a 3-digit ISO 3166 country code and 9F42 / 9F3B 3-digit ISO 4217 currency codes, each in 2 bytes with a leading 0 nibble (e.g. 0784).";
			if (id.StartsWith("R 5F30")) return "Correct the service code (5F30): 2 bytes holding 3 digits (0 followed by the code), equal to the service code in track 2 (57).";
			if (id.StartsWith("R 5F34")) return "Correct the PAN sequence number (5F34): one byte, two decimal digits, the value used in the key derivation.";
			if (id.StartsWith("R 9F0E 002")) return "Resolve the action-code conflict: a bit set in IAC-Denial (9F0E) makes the card decline offline before IAC-Online (9F0F) or IAC-Default (9F0D) are consulted, so the same bit in those codes is pointless. Clear it from 9F0F / 9F0D or from 9F0E, as the issuer's risk policy intends.";
			if (id.StartsWith("R 9F0D") || id.StartsWith("R 9F0E") || id.StartsWith("R 9F0F")) return "Each issuer action code (9F0D, 9F0E, 9F0F) is exactly 5 bytes, aligned with the TVR bits.";
			if (id.StartsWith("R 9F4D") || id.StartsWith("R 9F4F")) return "Keep the transaction log consistent: when the FCI lists a log entry (9F4D, 2 bytes: SFI and number of records) the card must answer GET DATA 9F4F with a well-formed log format DOL, and vice versa. Remove 9F4D if the card keeps no log.";
			if (id.StartsWith("R ")) return "Correct this data element to the length and format EMV Book 3 Annex A defines for it: " + c.Description + ".";
			if (id.StartsWith("Check AC Key")) return "The cryptogram does not verify: the IMK-AC typed is not the key this card was personalised under, or the derivation differs (PAN / PSN, option A or B, CVN). Use the issuer's IMK-AC for this BIN; if it is right, the card's UDK-AC was derived wrongly at personalisation.";
			if (id.StartsWith("Check MAC Key")) return "The card rejected the script MAC: use the IMK-SMI of this BIN and the session key derivation the card expects (EMV CSK or M/Chip SKD), with the MAC length the card requires. If the key is right, the card's UDK-SMI was personalised from another key.";
			if (id.StartsWith("PIN")) return "The offline PIN was not accepted: check the PIN value, the PIN try counter (9F17), the PIN block format and, for enciphered PIN, the ICC PIN encipherment key and certificate (9F2D).";
			if (id.StartsWith("MagStripe")) return "Re-encode the magnetic stripe to ISO 7813: track 1 as %B PAN ^ SURNAME/FIRST ^ YYMM service-code discretionary ?, track 2 as ; PAN = YYMM service-code discretionary ?, PAN with a valid Luhn digit, service code starting with 2 or 6 for a chip card, the CVV1 at the agreed offset, and both tracks carrying the same PAN, expiry and service code.";
			if (id.StartsWith("R MagStripe")) return "Align the magnetic stripe with the chip: the same PAN as 5A, expiry as 5F24, service code as 57 / 5F30 and name as 5F20. The chip's track 2 equivalent data must carry the iCVV (computed with service code 999) where the stripe carries the CVV1, so the two values differ.";
			return "Correct the personalisation data for this check and read the card again. " + (first.Length > 2 ? first.Substring(2) : "");
		}

		// ── Helpers ──────────────────────────────────────────────────────
		private static HashSet<string>? _stdTags;
		private static bool Known(TagCatalog catalog, SchemeCatalog? scheme, string tag)
		{
			if (catalog.Resolve(tag, scheme) != null) return true;
			_stdTags ??= new HashSet<string>(new EMVTagsDictionary().tagsDictionary.Select(t => t.Tags.ToUpperInvariant()), StringComparer.OrdinalIgnoreCase);
			return _stdTags.Contains(tag);
		}

		private static StageStatus PvtPass(StageStatus s) => StageStatus.Pass;
		private static bool Bit(string aip, int byteIndex, int mask) => aip.Length == 4 && (Convert.ToInt32(aip.Substring(byteIndex * 2, 2), 16) & mask) != 0;

		private static string Ascii(string? hex)
		{
			if (hex == null || !HexUtil.IsHex(hex) || hex.Length % 2 != 0) return "";
			try { return Encoding.ASCII.GetString(HexUtil.Bytes(hex)); } catch { return ""; }
		}

		// A TLV string is valid when every tag/length pair fits and nothing is left over (padding excepted).
		public static bool TlvValid(string hex)
		{
			if (hex.Length == 0 || hex.Length % 2 != 0 || !HexUtil.IsHex(hex)) return false;
			int i = 0;
			while (i + 2 <= hex.Length)
			{
				if (hex.Substring(i, 2) is "00" or "FF") { i += 2; continue; }
				string tag = hex.Substring(i, 2); i += 2;
				if ((Convert.ToInt32(tag, 16) & 0x1F) == 0x1F) while (i + 2 <= hex.Length) { tag += hex.Substring(i, 2); i += 2; if ((Convert.ToInt32(tag.Substring(tag.Length - 2), 16) & 0x80) == 0) break; }
				if (i + 2 > hex.Length) return false;
				int len = Convert.ToInt32(hex.Substring(i, 2), 16); i += 2;
				if (len >= 0x80) { int n = len & 0x7F; if (n == 0 || n > 2 || i + n * 2 > hex.Length) return false; len = Convert.ToInt32(hex.Substring(i, n * 2), 16); i += n * 2; }
				if (i + len * 2 > hex.Length) return false;
				bool constructed = (Convert.ToInt32(tag.Substring(0, 2), 16) & 0x20) != 0;
				if (constructed && len > 0 && !TlvValid(hex.Substring(i, len * 2))) return false;
				i += len * 2;
			}
			return true;
		}

		private static bool HasPadding(string hex)
		{
			int i = 0;
			// Ber.Walk skips 00/FF bytes between objects; detect them directly.
			while (i + 2 <= hex.Length)
			{
				if (hex.Substring(i, 2) is "00" or "FF") return true;
				string tag = hex.Substring(i, 2); i += 2;
				if ((Convert.ToInt32(tag, 16) & 0x1F) == 0x1F) while (i + 2 <= hex.Length) { tag += hex.Substring(i, 2); i += 2; if ((Convert.ToInt32(tag.Substring(tag.Length - 2), 16) & 0x80) == 0) break; }
				if (i + 2 > hex.Length) return false;
				int len = Convert.ToInt32(hex.Substring(i, 2), 16); i += 2;
				if (len >= 0x80) { int n = len & 0x7F; if (i + n * 2 > hex.Length) return false; len = Convert.ToInt32(hex.Substring(i, n * 2), 16); i += n * 2; }
				i += len * 2;
			}
			return false;
		}

		// Tags that occur more than once within one template. Directory entries
		// (61) legitimately repeat, one per application; each is checked on its own.
		private static List<string> Duplicates(string hex)
		{
			var dup = new HashSet<string>();
			void Walk(string h)
			{
				var seen = new HashSet<string>();
				foreach (var (tag, value) in Ber.Walk(h))
				{
					if (tag != "61" && !seen.Add(tag)) dup.Add(tag);
					if ((Convert.ToInt32(tag.Substring(0, 2), 16) & 0x20) != 0) Walk(value);
				}
			}
			Walk(hex);
			return dup.ToList();
		}

		private static bool IsAns(string hex) => HexUtil.Bytes(hex).All(b => b >= 0x20 && b <= 0x7E);
		private static bool IsAlnumSpace(string hex) => HexUtil.Bytes(hex).All(b => b == 0x20 || (b >= '0' && b <= '9') || (b >= 'A' && b <= 'Z') || (b >= 'a' && b <= 'z'));
		private static bool ValidYymmdd(string s) => s.Length == 6 && s.All(char.IsDigit) && int.Parse(s.Substring(2, 2)) is >= 1 and <= 12 && int.Parse(s.Substring(4, 2)) is >= 1 and <= 31;

		private static IEnumerable<int> CvmMethods(string cvm)
		{
			for (int i = 16; i + 4 <= cvm.Length; i += 4) yield return Convert.ToInt32(cvm.Substring(i, 2), 16) & 0x3F;
		}

		private static List<string> AtrStructure(string atr, out int firstProtocol, out bool basic)
		{
			var problems = new List<string>(); firstProtocol = 0; basic = true;
			if (atr.Length < 4) return problems;
			var a = HexUtil.Bytes(atr);
			if (a[0] != 0x3B && a[0] != 0x3F) problems.Add($"TS {a[0]:X2} is not 3B or 3F.");
			int y = a[1] >> 4, i = 2, n = 1; bool firstFound = false;
			while (true)
			{
				if ((y & 1) != 0 && i < a.Length) { int ta = a[i++]; if (n == 1 && ta != 0x11 && ta != 0x13) { basic = false; } if (n == 2 && (ta & 0x10) != 0) problems.Add("TA2 bit 5 set: implicit mode not allowed."); }
				if ((y & 2) != 0 && i < a.Length) { int tb = a[i++]; if (n == 1 && tb != 0x00) problems.Add($"TB1 {tb:X2} is not 00 (VPP must not be used)."); if (n == 2) problems.Add("TB2 present: not allowed."); }
				if ((y & 4) != 0 && i < a.Length) { int tc = a[i++]; if (n == 1 && tc != 0x00 && tc != 0xFF) basic = false; }
				if ((y & 8) != 0 && i < a.Length)
				{
					int td = a[i++];
					if (!firstFound) { firstProtocol = td & 0x0F; firstFound = true; }
					if ((td & 0x0F) > 1) basic = false;
					y = td >> 4; n++; continue;
				}
				break;
			}
			int k = a[1] & 0x0F;
			if (i + k > a.Length) problems.Add($"T0 announces {k} historical bytes but only {Math.Max(0, a.Length - i)} follow.");
			return problems;
		}

		private static List<string> AflSyntax(string afl)
		{
			var p = new List<string>();
			if (afl.Length == 0 || afl.Length % 8 != 0) { p.Add("AFL is empty or not a multiple of 4 bytes."); return p; }
			for (int i = 0; i < afl.Length; i += 8)
			{
				int b1 = Convert.ToInt32(afl.Substring(i, 2), 16), sfi = b1 >> 3, first = Convert.ToInt32(afl.Substring(i + 2, 2), 16), last = Convert.ToInt32(afl.Substring(i + 4, 2), 16), oda = Convert.ToInt32(afl.Substring(i + 6, 2), 16);
				if ((b1 & 0x07) != 0) p.Add($"Entry {i / 8 + 1}: low 3 bits of the SFI byte are not zero.");
				if (sfi is < 1 or > 30) p.Add($"Entry {i / 8 + 1}: SFI {sfi} is outside 1..30.");
				if (first == 0) p.Add($"Entry {i / 8 + 1}: first record is 0.");
				if (last < first) p.Add($"Entry {i / 8 + 1}: last record {last} is before first {first}.");
				if (oda > last - first + 1) p.Add($"Entry {i / 8 + 1}: {oda} records signed but the entry only spans {last - first + 1}.");
			}
			return p;
		}

		private static void CheckLanguage(PvtCheck c, string? v, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na)
		{
			if (v == null) { na(c, "tag 5F2D absent"); return; }
			string s = Ascii(v);
			bool lenOk = v.Length / 2 is >= 2 and <= 8 && v.Length % 4 == 0;
			if (lenOk) ok(c, "The length of tag 5F2D is correct (2..8, even)."); else bad(c, $"Tag 5F2D length {v.Length / 2} is not 2..8 and even.");
			var codes = Enumerable.Range(0, s.Length / 2).Select(i => s.Substring(i * 2, 2)).ToList();
			if (codes.All(cd => Regex.IsMatch(cd, "^[a-z]{2}$"))) ok(c, "All listed language codes are valid (" + string.Join(", ", codes) + ")."); else bad(c, "A language code is not two lowercase letters: " + string.Join(", ", codes));
			if (codes.Distinct().Count() == codes.Count) ok(c, "No duplicate language preferences."); else bad(c, "Duplicate language codes in 5F2D.");
		}

		private static void CheckCodeTable(PvtCheck c, string? v, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na)
		{
			if (v == null) { na(c, "tag 9F11 absent"); return; }
			if (v.Length == 2 && (v is "10" || (v[0] == '0' && v[1] is >= '1' and <= '9'))) ok(c, $"The value of tag 9F11 is correct ({v}: ISO 8859 part {Convert.ToInt32(v)})."); else bad(c, $"Tag 9F11 {v} is not 01..09 or 10.");
		}

		private static void CheckLabel(PvtCheck c, string? v, string tag, int min, int max, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na)
		{
			if (v == null) { na(c, $"tag {tag} absent"); return; }
			if (v.Length / 2 >= min && v.Length / 2 <= max) ok(c, $"Length of tag {tag} is correct ({v.Length / 2}, {min}..{max})."); else bad(c, $"Tag {tag} length {v.Length / 2} is outside {min}..{max}.");
			if (tag == "50") { if (IsAlnumSpace(v)) ok(c, "Value of tag 50 only contains alphanumerical characters and space."); else bad(c, "Tag 50 has characters other than alphanumerics and space."); }
			else { if (IsAns(v)) ok(c, $"Tag {tag} is ans."); else bad(c, $"Tag {tag} has characters outside ans."); }
		}

		private static void CheckPriority(PvtCheck c, string? v, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na)
		{
			if (v == null) { na(c, "tag 87 absent"); return; }
			if (v.Length == 2) ok(c, "Tag 87 has correct length of 1 byte."); else { bad(c, $"Tag 87 length {v.Length / 2} is not 1."); return; }
			int b = Convert.ToInt32(v, 16);
			if ((b & 0x70) == 0) ok(c, "All RFU bits in tag 87 are zero."); else bad(c, "RFU bits 7..5 of tag 87 are set.");
		}

		private static void CheckOptionalTag(PvtCheck c, string tag, string v, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad)
		{
			switch (tag)
			{
				case "5F54": if (v.Length / 2 is 8 or 11 && IsAns(v)) ok(c, "BIC has a valid length (8 or 11) and format."); else bad(c, "BIC is not 8 or 11 ans characters."); break;
				case "5F53": if (v.Length / 2 is >= 5 and <= 34 && IsAns(v)) ok(c, "IBAN has a valid length and format."); else bad(c, "IBAN is not 5..34 ans characters."); break;
				case "5F55": if (v.Length == 4 && Ascii(v).All(ch => ch is >= 'A' and <= 'Z')) ok(c, "Country alpha-2 code is two capitals."); else bad(c, "5F55 is not a 2-letter country code."); break;
				case "5F56": if (v.Length == 6 && IsoCodesDictionary.FindByAlpha3(Ascii(v)) != null) ok(c, $"Country alpha-3 {Ascii(v)} is a valid ISO 3166 code."); else bad(c, $"5F56 {Ascii(v)} is not a known alpha-3 country code."); break;
				case "42": if (v.Length == 6 && v.All(char.IsDigit)) ok(c, "IIN is 3 bytes numeric."); else bad(c, "42 is not 3 bytes numeric."); break;
				case "9F4D": if (v.Length == 4) ok(c, "Log entry is 2 bytes."); else bad(c, "9F4D is not 2 bytes."); break;
				case "5F50": if (IsAns(v)) ok(c, "URL is ans."); else bad(c, "5F50 is not ans."); break;
			}
		}

		private static void OptionalFciTags(string group, string prefix, string a5, string? bf0c, Func<string, string, string, PvtCheck> C, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na, bool explicitIds = false)
		{
			var map = explicitIds
				? new[] { ("120", "5F54", "BIC"), ("130", "5F53", "IBAN"), ("140", "5F55", "country alpha-2"), ("150", "5F56", "country alpha-3"), ("160", "42", "IIN"), ("180", "5F50", "URL") }
				: new[] { ("090", "5F54", "BIC"), ("100", "5F53", "IBAN"), ("110", "5F55", "country alpha-2"), ("120", "5F56", "country alpha-3"), ("130", "42", "IIN"), ("140", "9F4D", "log entry"), ("150", "5F50", "URL") };
			foreach (var (id, tag, what) in map)
			{
				var c = C(group, $"{prefix} {id}", $"Tag {tag} ({what}) is correct");
				string? v = Ber.Find(bf0c ?? "", tag) ?? Ber.Find(a5, tag);
				if (v == null) na(c, $"tag {tag} absent"); else CheckOptionalTag(c, tag, v, ok, bad);
			}
		}

		private static void NumericCode(PvtCheck c, string? v, string what, bool country, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na)
		{
			if (v == null) { na(c, $"{what} absent"); return; }
			if (v.Length == 4) ok(c, $"{what} has a correct length: 02."); else bad(c, $"{what} length {v.Length / 2} is not 2.");
			bool known = v.Length == 4 && v[0] == '0' && v.All(char.IsDigit) && IsoCodesDictionary.FindByNumeric(v.Substring(1)) != null;
			if (known) ok(c, $"{what} has a correct format ({v.Substring(1)}: {(country ? IsoCodesDictionary.FindByNumeric(v.Substring(1))!.Country : IsoCodesDictionary.FindByNumeric(v.Substring(1))!.Currency)})."); else bad(c, $"{what} {v} is not a known ISO numeric code.");
		}

		private static void LengthRule(PvtCheck c, string? v, int min, int max, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na)
		{
			if (v == null) { na(c, "tag absent"); return; }
			if (v.Length / 2 >= min && v.Length / 2 <= max) ok(c, $"Length {v.Length / 2} is correct ({(min == max ? min.ToString() : min + ".." + max)})."); else bad(c, $"Length {v.Length / 2} is outside {(min == max ? min.ToString() : min + ".." + max)}.");
		}

		private static void DolCheck(PvtCheck c, string? dol, string what, bool required, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na)
		{
			if (dol == null) { if (required) bad(c, $"{what} is absent."); else na(c, $"{what} absent"); return; }
			if (CertificationEngine.DolWellFormed(dol, out var why)) ok(c, $"{what} correctly DOL formatted."); else bad(c, $"{what} is not a well-formed DOL ({why}).");
		}

		private static void UnknownDolTags(PvtCheck c, string? dol, string what, TagCatalog catalog, SchemeCatalog? scheme, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> na)
		{
			if (dol == null) { na(c, $"{what} absent"); return; }
			if (!CertificationEngine.DolWellFormed(dol, out _, out var entries)) { bad(c, $"{what} is not well formed."); return; }
			var unknown = entries.Select(e => e.Tag).Where(t => !Known(catalog, scheme, t)).Distinct().ToList();
			var proprietary = unknown.Where(TagCatalog.IsPrivateClassTag).ToList();
			var foreign = unknown.Except(proprietary).ToList();
			if (unknown.Count == 0) ok(c, $"No unknown tags found in {what}.");
			if (proprietary.Count > 0) c.Lines.Add($"! Proprietary (private class) tags in {what} not in the catalogue: {string.Join(", ", proprietary)}.");
			if (proprietary.Count > 0 && c.Status == PvtStatus.Pass) c.Status = PvtStatus.Warn;
			if (foreign.Count > 0) bad(c, $"Tags in {what} not in the catalogue: {string.Join(", ", foreign)}.");
		}

		// Directory entry against the application FCI. Every element compared here
		// is optional in the directory (a PPSE entry often carries only the AID),
		// so a value present in one place only is not a difference; values present
		// in both must be equal. Text elements are shown as text with their hex.
		private static void Same(PvtCheck c, string what, string? a, string? b, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, bool lenient = true, bool text = false)
		{
			string Show(string v) => text && Ascii(v) is { Length: > 0 } t && t.All(ch => ch >= 0x20 && ch < 0x7F) ? $"\"{t}\" ({v})" : v;
			if (a == null && b == null) { ok(c, $"{what} is not present in either place."); return; }
			if (lenient && a == null) { ok(c, $"{what} is only in the application FCI ({Show(b!)}); the directory entry does not carry it, which is allowed."); return; }
			if (lenient && b == null) { ok(c, $"{what} is only in the directory entry ({Show(a!)}); the application FCI does not carry it, which is allowed."); return; }
			if (a != null && b != null && a.Equals(b, StringComparison.OrdinalIgnoreCase)) ok(c, $"{what} is the same in the directory and the application FCI ({Show(a)}).");
			else bad(c, $"{what} differs: directory {(a == null ? "absent" : Show(a))}, application FCI {(b == null ? "absent" : Show(b))}.");
		}

		private static string? DirectoryEntry(CardReadResult r, string dirFci)
		{
			if (dirFci.Length == 0) return null;
			IEnumerable<string> entries = r.PseRecordsRaw.Count > 0
				? r.PseRecordsRaw.SelectMany(rec => Ber.All(Ber.Find(rec, "70") ?? "", "61"))
				: Ber.All(Ber.Find(Ber.Find(Ber.Inner6F(dirFci), "A5") ?? "", "BF0C") ?? "", "61");
			return entries.FirstOrDefault(e => (Ber.Find(e, "4F") ?? "").Equals(r.Aid, StringComparison.OrdinalIgnoreCase));
		}

		// Detailed certificate / signature sub-checks, as the PVT prints them.
		private static void IssuerCertDetail(PvtCheck c, CardReadResult r, CardImage img, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad)
		{
			var ca = r.CaKeyUsed!;
			string cert = img.First("90")!;
			if (cert.Length / 2 == ca.Bytes) ok(c, $"The length of the issuer certificate ({cert.Length / 2} bytes) equals the CA public key modulus length."); else bad(c, $"Issuer certificate is {cert.Length / 2} bytes, CA modulus {ca.Bytes}.");
			var v = EmvCertificates.VerifyIssuerCert(ca, cert, img.First("92") ?? "", img.First("9F32") ?? "03", img.PanDigits ?? "");
			string rec = v.RecoveredHex;
			if (rec.Length < 60) { bad(c, "Certificate could not be recovered."); return; }
			Flag(c, rec.StartsWith("6A"), "Recovered data header is 6A.", "Recovered data header is not 6A.", ok, bad);
			Flag(c, rec.Substring(2, 2) == "02", "Certificate format is 02.", "Certificate format is not 02.", ok, bad);
			string iin = rec.Substring(4, 8).TrimEnd('F');
			Flag(c, img.PanDigits != null && img.PanDigits.StartsWith(iin) && iin.Length is >= 3 and <= 8, "Issuer identification number equals the leftmost 3..8 digits of the PAN.", $"Issuer identifier {iin} does not match the PAN.", ok, bad);
			string mmyy = rec.Substring(12, 4);
			bool dateOk = int.TryParse(mmyy.Substring(0, 2), out int mm) && mm is >= 1 and <= 12;
			Flag(c, dateOk, "Certificate expiration date is correctly formatted as MMYY.", "Certificate expiration date is not MMYY.", ok, bad);
			if (dateOk)
			{
				var exp = new DateTime(2000 + int.Parse(mmyy.Substring(2, 2)), mm, 1).AddMonths(1).AddDays(-1);
				Flag(c, exp >= DateTime.Today, $"Issuer certificate is still valid (expires {exp:yyyy-MM-dd}).", $"Issuer certificate expired on {exp:yyyy-MM-dd}.", ok, bad);
				if (img.Expiry is { Length: 6 } ae) Flag(c, string.CompareOrdinal(ae.Substring(0, 4), mmyy.Substring(2, 2) + mmyy.Substring(0, 2)) <= 0, "Application expires before the issuer certificate expires.", "Application expires after the issuer certificate.", ok, bad);
			}
			Flag(c, rec.Substring(22, 2) == "01", "Hash algorithm indicator is 01.", "Hash algorithm indicator is not 01.", ok, bad);
			Flag(c, rec.Substring(24, 2) == "01", "Issuer public key algorithm indicator is 01.", "Issuer public key algorithm indicator is not 01.", ok, bad);
			int ni = Convert.ToInt32(rec.Substring(26, 2), 16), expLen = Convert.ToInt32(rec.Substring(28, 2), 16);
			int left = Math.Min(ni, ca.Bytes - 36), remLen = (img.First("92") ?? "").Length / 2;
			Flag(c, ni == left + remLen, "Issuer public key length equals leftmost part plus remainder.", $"Issuer key length {ni} but leftmost {left} + remainder {remLen}.", ok, bad);
			Flag(c, ni <= ca.Bytes, "Issuer public key not longer than CA public key.", "Issuer public key longer than the CA key.", ok, bad);
			Flag(c, expLen is 1 or 3, "Issuer public key exponent length is 01 or 03.", $"Exponent length {expLen} is not 1 or 3.", ok, bad);
			Flag(c, v.Key != null && v.Key.ModulusHex.Length > 0 && (Convert.ToInt32(v.Key.ModulusHex.Substring(0, 2), 16) & 0x80) != 0, "Most significant bit of the issuer public key modulus is 1.", "Most significant bit of the issuer modulus is 0.", ok, bad);
			Flag(c, v.ExpectedHashHex.Equals(v.EmbeddedHashHex, StringComparison.OrdinalIgnoreCase), "Verification of hash result was successful.", "Hash result does not match.", ok, bad);
			Flag(c, rec.EndsWith("BC"), "Recovered data trailer is BC.", "Recovered data trailer is not BC.", ok, bad);
		}

		private static void IccCertDetail(PvtCheck c, CardReadResult r, CardImage img, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad)
		{
			var ipk = r.IssuerKey!;
			string cert = img.First("9F46")!;
			if (cert.Length / 2 == ipk.Bytes) ok(c, $"The length of the ICC certificate ({cert.Length / 2} bytes) equals the issuer public key modulus length."); else bad(c, $"ICC certificate is {cert.Length / 2} bytes, issuer modulus {ipk.Bytes}.");
			var v = EmvCertificates.VerifyIccCert(ipk, cert, img.First("9F48") ?? "", img.First("9F47") ?? "03", img.StaticDataToBeAuthenticated(r.Afl, img.Aip ?? r.Aip, new List<string>()), img.PanDigits ?? "");
			string rec = v.RecoveredHex;
			if (rec.Length < 84) { bad(c, "Certificate could not be recovered."); return; }
			Flag(c, rec.StartsWith("6A"), "Recovered data header is 6A.", "Recovered data header is not 6A.", ok, bad);
			Flag(c, rec.Substring(2, 2) == "04", "Certificate format is 04.", "Certificate format is not 04.", ok, bad);
			string panField = rec.Substring(4, 20).TrimEnd('F');
			Flag(c, panField == (img.PanDigits ?? ""), "Application PAN in the certificate equals tag 5A.", $"PAN in certificate {panField} differs from 5A.", ok, bad);
			string mmyy = rec.Substring(24, 4);
			bool dateOk = int.TryParse(mmyy.Substring(0, 2), out int mm) && mm is >= 1 and <= 12;
			Flag(c, dateOk, "Certificate expiration date is correctly formatted as MMYY.", "Certificate expiration date is not MMYY.", ok, bad);
			if (dateOk)
			{
				var exp = new DateTime(2000 + int.Parse(mmyy.Substring(2, 2)), mm, 1).AddMonths(1).AddDays(-1);
				Flag(c, exp >= DateTime.Today, $"ICC certificate is still valid (expires {exp:yyyy-MM-dd}).", $"ICC certificate expired on {exp:yyyy-MM-dd}.", ok, bad);
				if (img.Expiry is { Length: 6 } ae) Flag(c, string.CompareOrdinal(ae.Substring(0, 4), mmyy.Substring(2, 2) + mmyy.Substring(0, 2)) <= 0, "Application expires before the ICC certificate expires.", "Application expires after the ICC certificate.", ok, bad);
			}
			Flag(c, rec.Substring(34, 2) == "01", "Hash algorithm indicator is 01.", "Hash algorithm indicator is not 01.", ok, bad);
			Flag(c, rec.Substring(36, 2) == "01", "ICC public key algorithm indicator is 01.", "ICC public key algorithm indicator is not 01.", ok, bad);
			int nic = Convert.ToInt32(rec.Substring(38, 2), 16), expLen = Convert.ToInt32(rec.Substring(40, 2), 16);
			int left = Math.Min(nic, ipk.Bytes - 42), remLen = (img.First("9F48") ?? "").Length / 2;
			Flag(c, nic == left + remLen, "ICC public key length equals leftmost part plus remainder.", $"ICC key length {nic} but leftmost {left} + remainder {remLen}.", ok, bad);
			Flag(c, nic <= ipk.Bytes, "ICC public key not longer than issuer public key.", "ICC public key longer than the issuer key.", ok, bad);
			Flag(c, expLen is 1 or 3, "ICC public key exponent length is 01 or 03.", $"Exponent length {expLen} is not 1 or 3.", ok, bad);
			string e = img.First("9F47") ?? "";
			Flag(c, e is "03" or "010001", "ICC public key exponent is 03 or 01 00 01.", $"ICC public key exponent {e} is neither.", ok, bad);
			Flag(c, v.ExpectedHashHex.Equals(v.EmbeddedHashHex, StringComparison.OrdinalIgnoreCase), "Verification of hash result was successful.", "Hash result does not match.", ok, bad);
			Flag(c, rec.EndsWith("BC"), "Recovered data trailer is BC.", "Recovered data trailer is not BC.", ok, bad);
		}

		private static void DdaDetail(PvtCheck c, CardReadResult r, CardImage img, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> note)
		{
			string ddol = img.First("9F49") ?? "9F3704";
			Flag(c, ddol.Contains("9F3704"), "DDOL (9F49) contains the unpredictable number (9F37).", "DDOL does not request the unpredictable number.", ok, bad);
			string sdad = r.InternalAuthRaw.StartsWith("80") ? Ber.Find(r.InternalAuthRaw, "80") ?? "" : Ber.Find(Ber.Find(r.InternalAuthRaw, "77") ?? "", "9F4B") ?? "";
			Flag(c, sdad.Length / 2 == r.IccKey!.Bytes, $"The length of the signed dynamic application data ({sdad.Length / 2} bytes) equals the ICC public key modulus length.", $"Signature is {sdad.Length / 2} bytes, ICC modulus {r.IccKey.Bytes}.", ok, bad);
			var line = r.Trace.FirstOrDefault(l => l.Contains("[Signed dynamic application data]"));
			var st = r.Stages.FirstOrDefault(s => s.Name == "Dynamic data authentication");
			bool verified = st?.Status == StageStatus.Pass;
			Flag(c, verified, "Recovered data header 6A, format 05, hash algorithm 01, hash verified, trailer BC.", st?.Summary ?? "DDA signature did not verify.", ok, bad);
			if (st != null && st.Summary.Contains("ICC dynamic number"))
			{
				var m = Regex.Match(st.Summary, @"ICC dynamic number ([0-9A-F]+)");
				if (m.Success) Flag(c, m.Groups[1].Value.Length / 2 is >= 2 and <= 8, $"The ICC dynamic number has a length of 2..8 bytes ({m.Groups[1].Value.Length / 2}).", "ICC dynamic number length is outside 2..8.", ok, bad);
			}
		}

		private static void CdaDetail(PvtCheck c, CardReadResult r, CardImage img, LiveTransactionResult? txn, Action<PvtCheck, string> ok, Action<PvtCheck, string> bad, Action<PvtCheck, string> note)
		{
			string body = Ber.Find(r.GenAcRaw, "77") ?? "";
			string sdad = Ber.Find(body, "9F4B") ?? "";
			string cid = Ber.Find(body, "9F27") ?? "";
			Flag(c, sdad.Length / 2 == r.IccKey!.Bytes, $"The length of the signed dynamic application data ({sdad.Length / 2} bytes) equals the ICC public key modulus length.", $"Signature is {sdad.Length / 2} bytes, ICC modulus {r.IccKey.Bytes}.", ok, bad);
			bool verified = txn != null && txn.CdaVerified1;
			var st = r.Stages.FirstOrDefault(s => s.Name.Contains("CDA"));
			Flag(c, verified, "Recovered data header 6A, format 05, hash algorithm 01, pad pattern, hash and transaction data hash verified, trailer BC.", st?.Summary ?? "CDA signature did not verify.", ok, bad);
			var m = Regex.Match(string.Join("\n", r.Trace), @"ICC dynamic number ([0-9A-F]+), CID ([0-9A-F]{2})");
			if (m.Success)
			{
				Flag(c, m.Groups[1].Value.Length / 2 is >= 2 and <= 8, $"The ICC dynamic number has a length of 2..8 bytes ({m.Groups[1].Value.Length / 2}).", "ICC dynamic number length is outside 2..8.", ok, bad);
				Flag(c, m.Groups[2].Value == cid, "CID in the ICC dynamic data equals the CID in the GENERATE AC response.", $"CID in the signature {m.Groups[2].Value} differs from 9F27 {cid}.", ok, bad);
			}
		}

		private static void Flag(PvtCheck c, bool ok, string pass, string fail, Action<PvtCheck, string> okA, Action<PvtCheck, string> badA) { if (ok) okA(c, pass); else badA(c, fail); }
	}
}
