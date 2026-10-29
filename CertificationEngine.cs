using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TLV_Parser
{
	public enum CheckStatus { Pass, Fail, Warn, NotRun }

	public sealed class CheckResult
	{
		public string Id = "", Name = "", Group = "", Summary = "", Reference = "";
		public CheckStatus Status = CheckStatus.NotRun;
		public readonly List<string> Evidence = new();

		public CheckResult Set(CheckStatus s, string summary) { Status = s; Summary = summary; return this; }
	}

	public sealed class CertificationOptions
	{
		public RsaPublicKey? CaKey;
		public string CaKeyLabel = "";
		public TestKeys? Keys;          // IMKs, CVK and cryptogram method (phase 2)
	}

	// ── STATIC CHECKS ────────────────────────────────────────────────────
	// Phase 1 of the Certification tab: every check that can be made on the
	// prepared data alone (plus a CA public key for the certificate chain).
	// Ids S-01 … S-14 match the plan; scheme test packs map onto them later.
	public static class CertificationEngine
	{
		public const string StaticGroup = "Static checks";
		public const string CryptoGroup = "Cryptogram checks";

		// Everything implemented so far: static checks, cryptogram checks, then
		// the simulated transactions (which need the IMKs to play the host).
		public static List<CheckResult> RunAll(CardImage img, CertificationOptions opt)
		{
			var results = RunStatic(img, opt);
			results.AddRange(RunCryptogram(img, opt));
			if (opt.Keys is { HasImk: true } keys)
				results.AddRange(TransactionSimulator.Run(img, keys));
			else
				results.Add(new CheckResult { Id = "T-00", Name = "Simulated transactions", Group = TransactionSimulator.Group }
					.Set(CheckStatus.NotRun, "Type the IMK-AC to simulate transactions against the prepared data"));
			return results;
		}

		public static List<CheckResult> RunStatic(CardImage img, CertificationOptions opt)
		{
			// (S-01 "mandatory tags" was dropped from the results at the user's request;
			// the presence checks that matter are made inside the other checks.)
			var results = new List<CheckResult>
			{
				PseStructure(img),
				Fci(img),
				AipVersusData(img),
				AflRecords(img),
				Track2(img),
				Dates(img),
				Codes(img),
				CvmList(img),
				IacAndDols(img),
				CertificateChain(img, opt),
				KeyData(img),
				SchemeLimits(img),
				InterfaceConsistency(img)
			};
			return results;
		}

		private static CheckResult New(string id, string name, string reference) =>
			new() { Id = id, Name = name, Group = StaticGroup, Reference = reference };

		// S-02
		private static CheckResult PseStructure(CardImage img)
		{
			var r = New("S-02", "PSE / PPSE directory structure", "EMV Book 1 §12.2, Book B §3.3");
			if (!img.HasPse && !img.HasPpse) return r.Set(CheckStatus.NotRun, "No PSE or PPSE data in the input");

			var problems = new List<string>();
			foreach (var section in new[] { "XPSE", "PPSE" })
			{
				var entries = img.Tags.Where(t => t.Section == section).ToList();
				if (entries.Count == 0) continue;
				bool hasAid = entries.Any(t => t.Tag == "4F");
				bool hasPriority = entries.Any(t => t.Tag == "87");
				bool hasLabel = entries.Any(t => t.Tag == "50");
				r.Evidence.Add($"{section}: 4F {(hasAid ? "yes" : "NO")}, 50 {(hasLabel ? "yes" : "no")}, 87 {(hasPriority ? "yes" : "no")}");
				if (!hasAid) problems.Add($"{section} has no application identifier (4F)");
				if (section == "PPSE" && !entries.Any(t => t.Tag == "9F2A")) r.Evidence.Add("PPSE: no kernel identifier (9F2A); fine for a single-kernel card");
				foreach (var aid in entries.Where(t => t.Tag == "4F").Select(t => t.Value))
					if (img.Aid != null && !aid.StartsWith(img.Aid.Substring(0, Math.Min(10, img.Aid.Length)), StringComparison.OrdinalIgnoreCase))
						problems.Add($"{section} entry {aid} has a different RID from the application AID {img.Aid}");
			}
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Directory entries well formed");
		}

		// S-03
		private static CheckResult Fci(CardImage img)
		{
			var r = New("S-03", "FCI: DF name, PDOL, language and names", "EMV Book 1 §11.3.4");
			var problems = new List<string>();
			string? aid = img.First("4F"), df = img.First("84");
			if (aid != null && df != null)
			{
				r.Evidence.Add($"4F {aid} / 84 {df}");
				if (!aid.Equals(df, StringComparison.OrdinalIgnoreCase)) problems.Add("DF name (84) differs from the AID (4F)");
			}
			if (img.First("9F38") is { } pdol && !DolWellFormed(pdol, out string why)) problems.Add("PDOL (9F38) malformed: " + why);
			if (img.First("5F2D") is { } lang && (lang.Length % 4 != 0 || !IsPrintableAscii(lang))) problems.Add("Language preference (5F2D) is not 2-letter ASCII codes");
			if (img.First("9F11") is { } cti && (cti.Length != 2 || Convert.ToInt32(cti, 16) is < 1 or > 10)) problems.Add("Issuer code table index (9F11) outside 01-0A");
			if (img.First("9F12") is { } pref && !IsPrintableAscii(pref)) problems.Add("Application preferred name (9F12) is not printable");
			if (img.First("50") is { } label && !IsPrintableAscii(label)) problems.Add("Application label (50) is not printable");
			foreach (var t in new[] { "9F38", "5F2D", "9F11", "9F12", "50" }) r.Evidence.Add($"{t,-5} {img.First(t) ?? "absent"}");
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "FCI data consistent");
		}

		// S-04
		private static CheckResult AipVersusData(CardImage img)
		{
			var r = New("S-04", "AIP matches the authentication data present", "EMV Book 3 Annex C1");
			string? aip = img.Aip;
			if (aip == null || aip.Length != 4) return r.Set(CheckStatus.Fail, "AIP (82) missing or not 2 bytes");
			int b1 = Convert.ToInt32(aip.Substring(0, 2), 16);
			bool sda = (b1 & 0x40) != 0, dda = (b1 & 0x20) != 0, cda = (b1 & 0x01) != 0;
			r.Evidence.Add($"AIP {aip}: SDA {(sda ? "on" : "off")}, DDA {(dda ? "on" : "off")}, CDA {(cda ? "on" : "off")}");
			var problems = new List<string>();
			bool anyOda = sda || dda || cda;
			if (anyOda)
				foreach (var t in new[] { "8F", "90", "9F32" })
					if (!img.Has(t)) problems.Add($"offline data authentication is on but {t} is missing");
			if (sda && !img.Has("93")) problems.Add("SDA is on but signed static data (93) is missing");
			if ((dda || cda) && !img.Has("9F46")) problems.Add("DDA/CDA is on but the ICC certificate (9F46) is missing");
			if ((dda || cda) && !img.Has("9F47")) problems.Add("DDA/CDA is on but the ICC exponent (9F47) is missing");
			if (!anyOda && (img.Has("9F46") || img.Has("93"))) r.Evidence.Add("Certificates present but no ODA bit set in the AIP");
			if (!dda && !cda && img.Has("9F49")) r.Evidence.Add("DDOL present without DDA/CDA");
			foreach (var t in new[] { "8F", "90", "92", "9F32", "93", "9F46", "9F47", "9F48", "9F49", "9F4A" })
				r.Evidence.Add($"{t,-5} {(img.Has(t) ? "present" : "absent")}");
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Authentication data matches the AIP");
		}

		// S-05
		private static CheckResult AflRecords(CardImage img)
		{
			var r = New("S-05", "AFL entries point to existing records", "EMV Book 3 §10.2");
			var problems = new List<string>();
			void CheckAfl(string label, string? afl)
			{
				if (afl == null) return;
				if (afl.Length % 8 != 0) { problems.Add($"{label} is not a multiple of 4 bytes"); return; }
				for (int i = 0; i < afl.Length; i += 8)
				{
					int b1 = Convert.ToInt32(afl.Substring(i, 2), 16), first = Convert.ToInt32(afl.Substring(i + 2, 2), 16);
					int last = Convert.ToInt32(afl.Substring(i + 4, 2), 16), oda = Convert.ToInt32(afl.Substring(i + 6, 2), 16);
					int sfi = b1 >> 3;
					if ((b1 & 7) != 0 || sfi is < 1 or > 30 || first < 1 || last < first || oda > last - first + 1)
					{
						string why = (b1 & 7) != 0 ? "low 3 bits of byte 1 not zero" : sfi is < 1 or > 30 ? $"SFI {sfi} outside 1-30" : first < 1 ? "first record 0" : last < first ? "last record before the first" : "more signed records than records";
						problems.Add($"{label} entry {afl.Substring(i, 8)} malformed ({why})"); continue;
					}
					for (int n = first; n <= last; n++)
					{
						bool ok = img.Records.ContainsKey((sfi, n));
						r.Evidence.Add($"{label}: SFI {sfi} record {n} (DGI {sfi:X2}{n:X2}) {(ok ? "present" : "MISSING")}{(n < first + oda ? ", signed" : "")}");
						if (!ok) problems.Add($"{label} points to SFI {sfi} record {n} which is not in the data");
					}
				}
			}
			if (img.Afl == null) return r.Set(CheckStatus.Fail, "AFL (94) missing");
			CheckAfl("AFL", img.Afl);
			CheckAfl("Contactless AFL", img.ContactlessAfl);
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Every referenced record exists");
		}

		// S-06
		private static CheckResult Track2(CardImage img)
		{
			var r = New("S-06", "Track 2 matches PAN, expiry and service code", "EMV Book 3 §7.2, ISO 7813");
			string? pan = img.PanDigits, t2 = img.Track2;
			var problems = new List<string>();
			if (pan == null) return r.Set(CheckStatus.Fail, "PAN (5A) missing");
			if (!Luhn(pan)) problems.Add("PAN fails the Luhn check");
			r.Evidence.Add($"PAN {Mask(pan)} ({pan.Length} digits) Luhn {(Luhn(pan) ? "OK" : "FAIL")}");
			if (t2 != null)
			{
				string v = t2.ToUpperInvariant();
				int sep = v.IndexOf('D');
				if (sep < 0) problems.Add("Track 2 has no separator");
				else
				{
					string t2Pan = v.Substring(0, sep), rest = v.Substring(sep + 1);
					r.Evidence.Add($"Track 2 PAN {Mask(t2Pan)}, expiry {(rest.Length >= 4 ? rest.Substring(0, 4) : "?")}, service code {(rest.Length >= 7 ? rest.Substring(4, 3) : "?")}");
					if (t2Pan != pan) problems.Add("Track 2 PAN differs from 5A");
					if (rest.Length >= 4 && img.First("5F24") is { Length: >= 4 } exp)
					{
						bool same = rest.Substring(0, 4) == exp.Substring(0, 4);
						r.Evidence.Add($"Track 2 expiry {rest.Substring(0, 4)} vs 5F24 {exp} (YYMM {exp.Substring(0, 4)}): {(same ? "same" : "DIFFERENT")}");
						if (!same) problems.Add($"Track 2 expiry {rest.Substring(0, 4)} differs from 5F24 YYMM {exp.Substring(0, 4)}");
					}
					if (rest.Length >= 7 && img.First("5F30") is { } sc && rest.Substring(4, 3) != sc.TrimStart('0').PadLeft(3, '0')) problems.Add("Track 2 service code differs from 5F30");
				}
			}
			else r.Evidence.Add("Track 2 (57) absent");
			if (img.Psn is { } psn && (psn.Length != 2 || !psn.All(char.IsDigit))) problems.Add("PSN (5F34) is not 2 digits");
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Track 2, PAN and PSN consistent");
		}

		// S-07
		private static CheckResult Dates(CardImage img)
		{
			var r = New("S-07", "Expiry and effective dates", "EMV Book 3 §7.2");
			var problems = new List<string>();
			DateTime? exp = ParseYymmdd(img.Expiry), eff = ParseYymmdd(img.Effective);
			r.Evidence.Add($"5F24 {img.Expiry ?? "absent"} → {(exp?.ToString("yyyy-MM-dd") ?? "invalid")}");
			r.Evidence.Add($"5F25 {img.Effective ?? "absent"} → {(eff?.ToString("yyyy-MM-dd") ?? (img.Effective == null ? "—" : "invalid"))}");
			if (exp == null) problems.Add("Expiry (5F24) invalid");
			else if (exp < DateTime.Today) problems.Add("Card already expired");
			if (img.Effective != null && eff == null) problems.Add("Effective date (5F25) invalid");
			if (exp != null && eff != null && eff >= exp) problems.Add(eff == exp ? "Effective date is the same as the expiry" : "Effective date is after expiry");
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Dates valid");
		}

		// S-08
		private static CheckResult Codes(CardImage img)
		{
			var r = New("S-08", "Country and currency codes", "ISO 3166 / ISO 4217");
			var problems = new List<string>();
			foreach (var (tag, kind) in new[] { ("5F28", "country"), ("9F42", "currency"), ("9F51", "currency"), ("5F2A", "currency"), ("9F1A", "country") })
			{
				string? v = img.First(tag);
				if (v == null) continue;
				var iso = v.Length == 4 && v.All(char.IsDigit) ? IsoCodesDictionary.FindByNumeric(v.Substring(1)) : null;
				string name = kind == "country" ? iso?.Country : iso?.Currency;
				r.Evidence.Add($"{tag} {v} → {name ?? "UNKNOWN"}");
				if (name == null) problems.Add($"{tag} = {v} is not a known {kind} code");
			}
			if (img.First("9F44") is { } exp && exp != "02" && exp != "00" && exp != "03") r.Evidence.Add($"9F44 currency exponent {exp} (unusual)");
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Codes recognised");
		}

		// S-09
		private static CheckResult CvmList(CardImage img)
		{
			var r = New("S-09", "CVM list well formed", "EMV Book 3 §10.5");
			string? v = img.First("8E");
			if (v == null) return r.Set(CheckStatus.Fail, "CVM list (8E) missing");
			if (v.Length < 20 || (v.Length - 16) % 4 != 0) return r.Set(CheckStatus.Fail, $"CVM list length {v.Length / 2} bytes is not 8 + 2n");
			var problems = new List<string>();
			r.Evidence.Add($"Amount X {Convert.ToInt64(v.Substring(0, 8), 16)}, amount Y {Convert.ToInt64(v.Substring(8, 8), 16)}");
			for (int i = 16; i < v.Length; i += 4)
			{
				int code = Convert.ToInt32(v.Substring(i, 2), 16), cond = Convert.ToInt32(v.Substring(i + 2, 2), 16);
				int method = code & 0x3F;
				bool knownMethod = (code & 0x80) == 0 && (method is 0x00 or 0x01 or 0x02 or 0x03 or 0x04 or 0x05 or 0x1E or 0x1F or 0x3F || (method >= 0x20 && method <= 0x3E));
				bool knownCond = cond <= 0x09 || cond >= 0x80;
				r.Evidence.Add($"Rule {v.Substring(i, 4)}: method {method:X2}{(knownMethod ? "" : (code & 0x80) != 0 ? " (RFU bit 8 set)" : " (RFU)")}, condition {cond:X2}{(knownCond ? "" : " (RFU)")}");
				if (!knownMethod || !knownCond) problems.Add($"rule {v.Substring(i, 4)} uses a reserved value");
				if ((cond is 0x06 or 0x07 or 0x08 or 0x09) && Convert.ToInt64(v.Substring(0, 16), 16) == 0) r.Evidence.Add("Amount-based condition with X and Y both zero");
			}
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, $"{(v.Length - 16) / 4} rules, all well formed");
		}

		// S-10
		private static CheckResult IacAndDols(CardImage img)
		{
			var r = New("S-10", "Issuer action codes and DOLs", "EMV Book 3 §5.4, §10.7");
			var problems = new List<string>();
			foreach (var t in new[] { "9F0D", "9F0E", "9F0F" })
			{
				string? v = img.First(t);
				r.Evidence.Add($"{t} {v ?? "absent"}");
				if (v != null && v.Length != 10) problems.Add($"{t} is {v.Length / 2} bytes, expected 5");
			}
			foreach (var t in new[] { "8C", "8D", "9F38", "9F49", "9F4F", "DF1D" })
			{
				string? v = img.First(t);
				if (v == null) continue;
				bool ok = DolWellFormed(v, out string why, out var entries);
				r.Evidence.Add($"{t} {(ok ? string.Join(" ", entries.Select(e => $"{e.Tag}({e.Len})")) : "MALFORMED: " + why)}");
				if (!ok) problems.Add($"{t} malformed: {why}");
				else foreach (var e in entries)
					if (img.Scheme != null && TagCatalog.Current.Resolve(e.Tag, img.Scheme) == null && !TagCatalog.IsPrivateClassTag(e.Tag))
						r.Evidence.Add($"  {t}: tag {e.Tag} not in the catalogue");
			}
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "IACs 5 bytes, DOLs well formed");
		}

		// S-11
		private static CheckResult CertificateChain(CardImage img, CertificationOptions opt)
		{
			var r = New("S-11", "Certificate chain: CA → issuer (90) → ICC (9F46) → SSAD (93)", "EMV Book 2 §5, §6");
			string? cert90 = img.First("90");
			if (cert90 == null) return r.Set(img.OdaMethod() == "none" ? CheckStatus.NotRun : CheckStatus.Fail, "No issuer certificate (90) in the data");
			if (opt.CaKey == null)
			{
				r.Evidence.Add($"CA index 8F {img.First("8F") ?? "absent"}, issuer certificate {cert90.Length / 2} bytes");
				string rid = img.Aid is { Length: >= 10 } a ? a.Substring(0, 10) : "?";
				return r.Set(CheckStatus.NotRun, $"No CA key for RID {rid} index {img.First("8F") ?? "?"}: add it with CA keys… or type the modulus");
			}

			r.Evidence.Add($"CA key: {opt.CaKeyLabel} ({opt.CaKey.Bytes * 8}-bit, exponent {opt.CaKey.ExponentHex})");
			var issuer = EmvCertificates.VerifyIssuerCert(opt.CaKey, cert90, img.First("92") ?? "", img.First("9F32") ?? "03", img.PanDigits ?? "");
			r.Evidence.Add($"[Issuer certificate 90] {(issuer.Verified ? "VERIFIED" : "FAILED")}");
			r.Evidence.AddRange(issuer.Lines.Select(l => "  " + l));
			r.Evidence.AddRange(issuer.Problems.Select(p => "  ! " + p));
			if (!issuer.Verified || issuer.Key == null) return r.Set(CheckStatus.Fail, "Issuer certificate does not verify under this CA key");

			// Static data per interface. A card with contact and contactless data
			// carries one ICC certificate per interface, each signing its own AFL
			// records and AIP, so every 9F46 / 93 is verified against the
			// interface its record belongs to.
			var staticByInterface = new Dictionary<string, string>();
			foreach (var (name, afl, aip) in new[] { ("contact", img.Afl, img.Aip), ("contactless", img.ContactlessAfl, img.ContactlessAip) })
			{
				if (afl == null) continue;
				var notes = new List<string>();
				staticByInterface[name] = img.StaticDataToBeAuthenticated(afl, aip, notes);
				r.Evidence.Add($"[Static data to be authenticated — {name}]");
				r.Evidence.AddRange(notes.Select(n => "  " + n));
			}

			// Every AFL and AIP the data carries, so a certificate that signs a
			// different pairing than the interface guess (a third 94 for MSD, an
			// AIP in another DGI) is still found and the pairing reported.
			var aflTags = new List<string> { "94" };
			if (img.Scheme != null) aflTags.AddRange(img.Scheme.Tags.Values.Where(e => e.Kind == TagKind.Afl && e.Tag != "94").Select(e => e.Tag));
			var afls = aflTags.SelectMany(t => img.Occurrences(t)).ToList();
			var aips = img.Occurrences("82").ToList();
			r.Evidence.Add("[AFL / AIP in the data]");
			foreach (var a in afls) r.Evidence.Add($"  {a.Tag} = {a.Value} (DGI {a.Dgi})");
			foreach (var a in aips) r.Evidence.Add($"  82 = {a.Value} (DGI {a.Dgi})");

			IEnumerable<(string Label, string Data)> Candidates() => StaticDataCandidates(img);

			bool ok = true;
			int certs = 0;
			foreach (var occ in img.Occurrences("9F46"))
			{
				certs++;
				string rem = SameInterface(img, "9F48", occ) ?? img.First("9F48") ?? "";
				string exp = SameInterface(img, "9F47", occ) ?? img.First("9F47") ?? "03";

				// A record both AFLs read cannot tell us which interface the
				// certificate is for, so try the likely interface first and the
				// other one after it; report whichever static data it signs.
				string guess = img.InterfaceOf(occ) ?? "contact";
				var order = new[] { guess }.Concat(staticByInterface.Keys.Where(k => k != guess)).ToList();
				if (order.Count == 0) order.Add(guess);

				CertCheck? best = null; string used = guess; string? matched = null;
				foreach (var iface in order)
				{
					string staticData = staticByInterface.TryGetValue(iface, out var sd) ? sd : "";
					var icc = EmvCertificates.VerifyIccCert(issuer.Key, occ.Value, rem, exp, staticData, img.PanDigits ?? "");
					if (best == null || icc.Verified) { best = icc; used = iface; }
					if (icc.Verified) break;
				}

				// Not signed over either interface's static data as detected:
				// search every AFL/AIP pairing the data carries and report the
				// one the certificate actually signs, if any.
				var tried = new List<string>();
				if (!best!.Verified)
				{
					foreach (var (label, data) in Candidates())
					{
						var icc = EmvCertificates.VerifyIccCert(issuer.Key, occ.Value, rem, exp, data, img.PanDigits ?? "");
						if (icc.Verified) { best = icc; matched = label; break; }
						tried.Add(label);
					}
				}

				string title = matched != null ? $"signs {matched}" : used;
				r.Evidence.Add($"[ICC certificate 9F46 — {title}, DGI {occ.Dgi}] {(best.Verified ? "VERIFIED" : "FAILED")}");
				r.Evidence.AddRange(best.Lines.Select(l => "  " + l));
				r.Evidence.AddRange(best.Problems.Select(p => "  ! " + p));
				if (matched != null)
					r.Evidence.Add($"  Note: this is not the {used} static data the AFL detection expected; check which AFL/AIP the {used} interface really uses.");
				if (!best.Verified)
				{
					r.Evidence.Add("  None of the static data sets built from the data match. Tried:");
					r.Evidence.AddRange(tried.Select(t => "    - " + t));
					r.Evidence.Add("  So the certificate was signed over records or an AIP that differ from what is in this data, or with another ICC key / exponent.");
				}
				ok &= best.Verified;
			}
			foreach (var occ in img.Occurrences("93"))
			{
				string iface = img.InterfaceOf(occ) ?? "contact";
				string staticData = staticByInterface.TryGetValue(iface, out var sd) ? sd : staticByInterface.Values.FirstOrDefault() ?? "";
				var s = EmvCertificates.VerifySsad(issuer.Key, occ.Value, staticData);
				r.Evidence.Add($"[Signed static data 93 — {iface}, DGI {occ.Dgi}] {(s.Verified ? "VERIFIED" : "FAILED")}");
				r.Evidence.AddRange(s.Lines.Select(l => "  " + l));
				r.Evidence.AddRange(s.Problems.Select(p => "  ! " + p));
				ok &= s.Verified;
			}
			string what = certs > 1 ? $"Whole chain verifies ({certs} ICC certificates, one per interface)" : "Whole chain verifies";
			return ok ? r.Set(CheckStatus.Pass, what) : r.Set(CheckStatus.Fail, "A certificate below the issuer level does not verify; see evidence");
		}

		// Every static-data set the image could have been signed over: each AFL
		// paired with each AIP, plus AIP-only and records-only variants. Used by
		// S-11 and by the card reader when the straightforward check fails.
		public static IEnumerable<(string Label, string Data)> StaticDataCandidates(CardImage img)
		{
			var aflTags = new List<string> { "94" };
			if (img.Scheme != null) aflTags.AddRange(img.Scheme.Tags.Values.Where(e => e.Kind == TagKind.Afl && e.Tag != "94").Select(e => e.Tag));
			var afls = aflTags.SelectMany(t => img.Occurrences(t)).ToList();
			var aips = img.Occurrences("82").ToList();
			var seen = new HashSet<string>();
			var aipChoices = aips.Select(a => (Label: $"AIP {a.Value} (DGI {a.Dgi})", Value: (string?)a.Value)).Append(("no AIP", null)).ToList();
			foreach (var afl in afls)
				foreach (var aip in aipChoices)
				{
					string data = img.StaticDataToBeAuthenticated(afl.Value, aip.Value, new List<string>());
					if (seen.Add(data)) yield return ($"records of {afl.Tag} = {afl.Value} (DGI {afl.Dgi}) + {aip.Label}", data);
				}
			foreach (var aip in aipChoices.Where(a => a.Value != null))
				if (seen.Add(aip.Value!)) yield return ($"no records + {aip.Label}", aip.Value!);
			// Every record the card holds, in SFI/record order, with and without the AIP:
			// what a profile signs when it flags records rather than AFL entries.
			var all = new System.Text.StringBuilder();
			foreach (var rec in img.Records.Values) all.Append(rec.Sfi <= 10 ? rec.ContentHex : rec.FullHex);
			foreach (var aip in aipChoices)
			{
				string data = all + (aip.Value ?? "");
				if (seen.Add(data)) yield return ($"all {img.Records.Count} records + {aip.Label}", data);
			}
		}

		// The companion tag (9F47 / 9F48) that belongs to the same interface as a
		// certificate: the one in the same DGI, else in a DGI the same AFL reads.
		private static string? SameInterface(CardImage img, string tag, TagOccurrence cert)
		{
			var inDgi = img.Occurrences(tag).FirstOrDefault(t => t.Dgi == cert.Dgi);
			if (inDgi != null) return inDgi.Value;
			string? iface = img.InterfaceOf(cert);
			return img.Occurrences(tag).FirstOrDefault(t => img.InterfaceOf(t) == iface)?.Value;
		}

		// S-12  (structure only; the derivation itself is K-01)
		private static CheckResult KeyData(CardImage img)
		{
			var r = New("S-12", "Key data present and well formed", "Scheme key management spec");
			string? k8000 = img.First("8000"), k8001 = img.First("8001");
			r.Evidence.Add($"DGI 8000 {(k8000 == null ? "absent" : k8000.Length / 2 + " bytes")}, DGI 8001 {(k8001 == null ? "absent" : k8001.Length / 2 + " bytes")}");
			if (k8000 == null) return r.Set(CheckStatus.Fail, "DGI 8000 (contact keys) missing");
			var problems = new List<string>();
			if (k8000.Length != 96) problems.Add($"DGI 8000 is {k8000.Length / 2} bytes, expected 48 (AC, MAC and ENC UDK halves)");
			if (k8001 != null && k8001.Length != 96) problems.Add($"DGI 8001 is {k8001.Length / 2} bytes, expected 48");
			if (k8000 != null && k8000.Length == 96)
				r.Evidence.Add($"KCVs: AC {EmvCrypto.Kcv(k8000.Substring(0, 32))}, MAC {EmvCrypto.Kcv(k8000.Substring(32, 32))}, ENC {EmvCrypto.Kcv(k8000.Substring(64, 32))}");
			if (k8000 != null && k8000.Length == 96 && !k8000.Equals(HexUtil.Hex(EmvCrypto.OddParity(HexUtil.Bytes(k8000))), StringComparison.OrdinalIgnoreCase))
				r.Evidence.Add("Key bytes do not all have odd parity (fine if the scheme does not require it)");
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Key data present; see K-01 for the derivation");
		}

		// ── CRYPTOGRAM CHECKS (phase 2) ──────────────────────────────────
		public static List<CheckResult> RunCryptogram(CardImage img, CertificationOptions opt)
		{
			return new List<CheckResult>
			{
				MasterKeys(img, opt.Keys),
				ReferenceArqc(img, opt.Keys),
				ScriptKeys(img, opt.Keys),
				TrackCvv(img, opt.Keys)
			};
		}

		private static CheckResult NewK(string id, string name, string reference) =>
			new() { Id = id, Name = name, Group = CryptoGroup, Reference = reference };

		// DGI 8000 / 8001 layout used by this tool's data preparation:
		//   UDK-AC(16) || UDK-MAC(16) || UDK-ENC(16)   each with odd parity
		private static string ExpectedKeyDgi(CardImage img, TestKeys k) =>
			EmvCrypto.DeriveMasterKey(img.PanDigits ?? "", img.Psn ?? "00", k.ImkAc) +
			EmvCrypto.DeriveMasterKey(img.PanDigits ?? "", img.Psn ?? "00", k.ImkSmi) +
			EmvCrypto.DeriveMasterKey(img.PanDigits ?? "", img.Psn ?? "00", k.ImkSmc);

		// K-01
		private static CheckResult MasterKeys(CardImage img, TestKeys? k)
		{
			var r = NewK("K-01", "ICC master keys derived from the IMK match DGI 8000 / 8001", "EMV Book 2 A1.4");
			if (k == null || !k.HasImk) return r.Set(CheckStatus.NotRun, "Load a test key file with IMK_AC to run");
			if (img.PanDigits == null) return r.Set(CheckStatus.Fail, "No PAN (5A) to derive from");
			string? k8000 = img.First("8000");
			if (k8000 == null) return r.Set(CheckStatus.Fail, "DGI 8000 missing");

			string expected = ExpectedKeyDgi(img, k);
			r.Evidence.Add($"Derivation input Y = {EmvCrypto.DerivationInput(img.PanDigits, img.Psn ?? "00")} (PAN {(img.PanDigits.Length <= 16 ? "option A" : "option B")}, PSN {img.Psn ?? "00"})");
			r.Evidence.Add($"IMK-AC kcv {EmvCrypto.Kcv(k.ImkAc)}, IMK-SMI kcv {EmvCrypto.Kcv(k.ImkSmi)}, IMK-SMC kcv {EmvCrypto.Kcv(k.ImkSmc)}");
			var problems = new List<string>();
			CompareKeyDgi(r, "8000 (contact)", k8000, expected, problems);
			if (img.First("8001") is { } k8001) CompareKeyDgi(r, "8001 (contactless)", k8001, expected, problems);
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Every UDK half matches the IMK derivation");
		}

		private static void CompareKeyDgi(CheckResult r, string label, string actual, string expected, List<string> problems)
		{
			if (actual.Length != 96) { problems.Add($"DGI {label} is {actual.Length / 2} bytes, expected 48"); return; }
			string[] names = { "UDK-AC", "UDK-MAC", "UDK-ENC" };
			for (int i = 0; i < 3; i++)
			{
				string a = actual.Substring(i * 32, 32), e = expected.Substring(i * 32, 32);
				bool same = a.Equals(e, StringComparison.OrdinalIgnoreCase);
				r.Evidence.Add($"{label} {names[i]}: kcv {EmvCrypto.Kcv(a)} vs derived {EmvCrypto.Kcv(e)} {(same ? "OK" : "MISMATCH")}");
				if (!same) problems.Add($"{label} {names[i]} differs from the IMK derivation");
			}
		}

		// Reference transaction used for the cryptogram evidence. Fixed values so
		// two runs (or a run and a host trace) can be compared line by line.
		private static (string dataHex, List<string> lines) ReferenceAcInput(CardImage img, TestKeys k, EmvCrypto.AcMethod m)
		{
			string amount = "000000001000", other = "000000000000";
			string country = img.First("5F28") ?? "0784", currency = img.First("9F42") ?? country;
			string tvr = "0000000000", date = DateTime.Today.ToString("yyMMdd"), type = "00";
			string aip = img.Aip ?? "0000";
			string cvr = m switch
			{
				EmvCrypto.AcMethod.MChip => "A50000040000",   // 6-byte M/Chip CVR placeholder
				_ => "03800000"                               // 4-byte Visa CVR placeholder
			};
			string data = amount + other + country + tvr + currency + date + type + k.Un + aip + k.Atc + cvr;
			var lines = new List<string>
			{
				$"9F02 amount {amount}  9F03 other {other}  9F1A country {country}  95 TVR {tvr}",
				$"5F2A currency {currency}  9A date {date}  9C type {type}  9F37 UN {k.Un}",
				$"82 AIP {aip}  9F36 ATC {k.Atc}  CVR {cvr} (placeholder; the real CVR comes from the card's 9F10)",
				$"MAC input ({data.Length / 2} bytes): {data}"
			};
			return (data, lines);
		}

		// K-02
		private static CheckResult ReferenceArqc(CardImage img, TestKeys? k)
		{
			var r = NewK("K-02", "Reference ARQC from the card keys verifies with the issuer keys", "EMV Book 2 §8.1, A1.2, A1.3");
			if (k == null || !k.HasImk) return r.Set(CheckStatus.NotRun, "Load a test key file with IMK_AC to run");
			string? k8000 = img.First("8000");
			if (k8000 == null || k8000.Length != 96 || img.PanDigits == null) return r.Set(CheckStatus.Fail, "DGI 8000 or PAN missing");

			var m = k.Method;
			string cardMk = k8000.Substring(0, 32);                                             // what the card holds
			string issuerMk = EmvCrypto.DeriveMasterKey(img.PanDigits, img.Psn ?? "00", k.ImkAc); // what the host derives
			var (data, lines) = ReferenceAcInput(img, k, m);

			string cardKey = EmvCrypto.AcKey(m, cardMk, k.Atc, k.Un), issuerKey = EmvCrypto.AcKey(m, issuerMk, k.Atc, k.Un);
			string cardArqc = EmvCrypto.Arqc(m, cardMk, k.Atc, k.Un, data);
			string issuerArqc = EmvCrypto.Arqc(m, issuerMk, k.Atc, k.Un, data);

			r.Evidence.Add($"Method: {EmvCrypto.MethodName(m)}");
			r.Evidence.AddRange(lines);
			r.Evidence.Add($"Card side:   UDK-AC kcv {EmvCrypto.Kcv(cardMk)} → AC key {cardKey}");
			r.Evidence.Add($"Issuer side: IMK-AC kcv {EmvCrypto.Kcv(k.ImkAc)} → MK kcv {EmvCrypto.Kcv(issuerMk)} → AC key {issuerKey}");
			r.Evidence.Add($"ARQC (card)   {cardArqc}");
			r.Evidence.Add($"ARQC (issuer) {issuerArqc} {(cardArqc == issuerArqc ? "OK" : "MISMATCH")}");
			if (cardArqc == issuerArqc)
			{
				r.Evidence.Add($"ARPC method 1 (ARC 00) {EmvCrypto.ArpcMethod1(issuerKey, cardArqc, "00")}");
				r.Evidence.Add($"ARPC method 2 (CSU 00000000) {EmvCrypto.ArpcMethod2(issuerKey, cardArqc, "00000000")}");
				return r.Set(CheckStatus.Pass, $"Issuer host would accept the card's ARQC ({EmvCrypto.MethodName(m)})");
			}
			return r.Set(CheckStatus.Fail, "The card's UDK-AC does not derive from this IMK-AC: the host would reject every ARQC");
		}

		// K-03
		private static CheckResult ScriptKeys(CardImage img, TestKeys? k)
		{
			var r = NewK("K-03", "Secure messaging keys (SMI / SMC) and a reference script MAC", "EMV Book 2 §9, A1.3.2");
			if (k == null || !k.HasImk) return r.Set(CheckStatus.NotRun, "Load a test key file with IMK_AC to run");
			string? k8000 = img.First("8000");
			if (k8000 == null || k8000.Length != 96 || img.PanDigits == null) return r.Set(CheckStatus.Fail, "DGI 8000 or PAN missing");

			string cardMac = k8000.Substring(32, 32), cardEnc = k8000.Substring(64, 32);
			string issMac = EmvCrypto.DeriveMasterKey(img.PanDigits, img.Psn ?? "00", k.ImkSmi);
			string issEnc = EmvCrypto.DeriveMasterKey(img.PanDigits, img.Psn ?? "00", k.ImkSmc);
			bool macOk = cardMac.Equals(issMac, StringComparison.OrdinalIgnoreCase), encOk = cardEnc.Equals(issEnc, StringComparison.OrdinalIgnoreCase);
			r.Evidence.Add($"UDK-MAC kcv {EmvCrypto.Kcv(cardMac)} vs derived {EmvCrypto.Kcv(issMac)} {(macOk ? "OK" : "MISMATCH")}");
			r.Evidence.Add($"UDK-ENC kcv {EmvCrypto.Kcv(cardEnc)} vs derived {EmvCrypto.Kcv(issEnc)} {(encOk ? "OK" : "MISMATCH")}");

			// Reference script: PIN UNBLOCK (84 24 00 00) after an ARQC, session
			// keys diversified with that ARQC, MAC in the order TestKeys.ScriptMacOrder names.
			string arqc = "1234123412341234";
			string skMac = EmvCrypto.SessionKeyForScript(issMac, arqc);
			string header = "84240000" + "08";
			string mac = EmvCrypto.Mac(skMac, EmvCrypto.ScriptMacInput(header, k.Atc, arqc, "", k.ScriptMacOrder));
			r.Evidence.Add($"Reference: ARQC {arqc}, SK-SMI {skMac}");
			r.Evidence.Add($"PIN UNBLOCK command: {header}{mac}   (MAC over {EmvCrypto.ScriptMacOrderText(k.ScriptMacOrder)})");
			if (!macOk || !encOk) return r.Set(CheckStatus.Fail, "Secure messaging keys on the card do not derive from the IMKs given");
			return r.Set(CheckStatus.Pass, "Script keys match; issuer scripts would MAC correctly");
		}

		// K-04
		private static CheckResult TrackCvv(CardImage img, TestKeys? k)
		{
			var r = NewK("K-04", "Track 2 iCVV against the CVK", "Visa CVV generation; ISO 7813");
			if (k == null || !k.HasCvk) return r.Set(CheckStatus.NotRun, "Load a test key file with CVK to run");
			string? t2 = img.Track2?.ToUpperInvariant();
			if (t2 == null) return r.Set(CheckStatus.NotRun, "No track 2 (57) in the data");
			int sep = t2.IndexOf('D');
			if (sep < 0) return r.Set(CheckStatus.Fail, "Track 2 has no separator (D)");
			if (sep < 12) return r.Set(CheckStatus.Fail, $"Track 2 PAN is {sep} digits; at least 12 are needed");
			string pan = t2.Substring(0, sep), rest = t2.Substring(sep + 1);
			if (rest.Length < 7 + 3) return r.Set(CheckStatus.Fail, "Track 2 discretionary data too short to hold a CVC");
			string yymm = rest.Substring(0, 4), sc = rest.Substring(4, 3), disc = rest.Substring(7).TrimEnd('F');

			string icvv = EmvCrypto.Cvv(pan, yymm, "999", k.Cvk);
			string cvv1 = EmvCrypto.Cvv(pan, yymm, sc, k.Cvk);
			r.Evidence.Add($"Track 2 expiry {yymm}, service code {sc}, discretionary data {disc}");
			r.Evidence.Add($"iCVV (service code 999) computed {icvv}");
			r.Evidence.Add($"CVV1 (service code {sc}) computed {cvv1}");

			// The CVC sits where the issuer's profile puts it in the discretionary
			// data: at the offset given (0-based: 0 = first digit), or, when none is given, wherever
			// a 3-digit field matches, which is then reported.
			if (k.CvcOffset is { } off)
			{
				if (off < 0 || off + 3 > disc.Length) return r.Set(CheckStatus.Fail, $"CVC offset {off} is outside the {disc.Length}-digit discretionary data");
				string onCard = disc.Substring(off, 3);
				r.Evidence.Add($"CVC field at offset {off}: {onCard}");
				if (onCard == icvv) return r.Set(CheckStatus.Pass, $"Track 2 carries the iCVV at offset {off}, as a chip should");
				if (onCard == cvv1) return r.Set(CheckStatus.Warn, $"Track 2 carries the magnetic-stripe CVV1 at offset {off}, not the iCVV");
				return r.Set(CheckStatus.Fail, $"CVC field at offset {off} ({onCard}) matches neither the iCVV nor CVV1 under this CVK");
			}
			for (int i = 0; i + 3 <= disc.Length; i++)
			{
				string field = disc.Substring(i, 3);
				if (field == icvv) { r.Evidence.Add($"iCVV found at offset {i}"); return r.Set(CheckStatus.Pass, $"Track 2 carries the iCVV at offset {i} (no offset given; found by search)"); }
			}
			for (int i = 0; i + 3 <= disc.Length; i++)
			{
				string field = disc.Substring(i, 3);
				if (field == cvv1) { r.Evidence.Add($"CVV1 found at offset {i}"); return r.Set(CheckStatus.Warn, $"Track 2 carries the magnetic-stripe CVV1 at offset {i}, not the iCVV"); }
			}
			return r.Set(CheckStatus.Fail, "No 3-digit field of the discretionary data matches the iCVV or CVV1 under this CVK");
		}

		// S-13
		private static CheckResult SchemeLimits(CardImage img)
		{
			var r = New("S-13", "Offline limits: lower not above upper", "Scheme application spec");
			var pairs = (img.Scheme?.Name ?? "") switch
			{
				"Maal"       => new[] { ("DF1B", "DF1C", "consecutive offline"), ("DF18", "DF19", "cumulative offline amount") },
				"Visa"       => new[] { ("9F58", "9F59", "consecutive offline"), ("9F14", "9F23", "consecutive offline (EMV)") },
				"MasterCard" => new[] { ("9F14", "9F23", "counter 1"), ("DF1F", "DF21", "counter 2"), ("CA", "CB", "accumulator 1"), ("DF18", "DF19", "accumulator 2") },
				_            => new[] { ("9F14", "9F23", "consecutive offline (EMV)") }
			};
			var problems = new List<string>();
			int checkedPairs = 0;
			foreach (var (lo, hi, what) in pairs)
			{
				string? l = img.First(lo), h = img.First(hi);
				if (l == null || h == null) continue;
				checkedPairs++;
				long lv = Convert.ToInt64(l, 16), hv = Convert.ToInt64(h, 16);
				r.Evidence.Add($"{what}: {lo}={l} ({lv}) ≤ {hi}={h} ({hv}) {(lv <= hv ? "OK" : "VIOLATED")}");
				if (lv > hv) problems.Add($"{what}: lower {lo} above upper {hi}");
			}
			if (checkedPairs == 0) return r.Set(CheckStatus.NotRun, "No limit pairs found for this scheme");
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, $"{checkedPairs} limit pair(s) consistent");
		}

		// S-14
		private static CheckResult InterfaceConsistency(CardImage img)
		{
			var r = New("S-14", "Contact and contactless data agree", "Scheme perso spec");
			var problems = new List<string>();
			// Data that must be identical on both interfaces. The ICC certificate
			// (9F46) is deliberately not in this list: each interface signs its own
			// records, so two different 9F46 values are expected (S-11 verifies each).
			foreach (var (tag, name) in new[] { ("5A", "PAN"), ("5F24", "expiry"), ("57", "track 2"), ("90", "issuer certificate"), ("8F", "CA index") })
			{
				var values = img.All(tag).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
				if (values.Count <= 1) { if (values.Count == 1) r.Evidence.Add($"{name} ({tag}): 1 value across {img.All(tag).Count()} occurrence(s)"); continue; }
				problems.Add($"{name} ({tag}) has {values.Count} different values");
				r.Evidence.Add($"{name} ({tag}): {values.Count} DIFFERENT values");
			}
			int iccCerts = img.All("9F46").Distinct(StringComparer.OrdinalIgnoreCase).Count();
			if (iccCerts > 1) r.Evidence.Add($"ICC certificate (9F46): {iccCerts} values, one per interface (expected; verified separately in S-11)");
			if (!img.HasContactless) r.Evidence.Add("No contactless data detected: checked repeated tags within contact data only");
			return problems.Count > 0 ? r.Set(CheckStatus.Fail, string.Join("; ", problems)) : r.Set(CheckStatus.Pass, "Repeated data consistent across the card");
		}

		// ── helpers ──────────────────────────────────────────────────────
		public sealed class DolEntry { public string Tag = ""; public int Len; }

		public static bool DolWellFormed(string dol, out string why) => DolWellFormed(dol, out why, out _);

		public static bool DolWellFormed(string dol, out string why, out List<DolEntry> entries)
		{
			entries = new List<DolEntry>();
			why = "";
			if (!HexUtil.IsHex(dol)) { why = "not hex"; return false; }
			int i = 0;
			while (i < dol.Length)
			{
				int b = Convert.ToInt32(dol.Substring(i, 2), 16);
				string tag = dol.Substring(i, 2); i += 2;
				if ((b & 0x1F) == 0x1F)
				{
					do
					{
						if (i + 2 > dol.Length) { why = "tag truncated"; return false; }
						b = Convert.ToInt32(dol.Substring(i, 2), 16);
						tag += dol.Substring(i, 2); i += 2;
					} while ((b & 0x80) != 0 && tag.Length < 6);
				}
				if (i + 2 > dol.Length) { why = $"length missing after tag {tag}"; return false; }
				entries.Add(new DolEntry { Tag = tag, Len = Convert.ToInt32(dol.Substring(i, 2), 16) });
				i += 2;
			}
			return entries.Count > 0;
		}

		public static bool Luhn(string digits)
		{
			if (string.IsNullOrEmpty(digits) || !digits.All(char.IsDigit)) return false;
			int sum = 0; bool alt = false;
			for (int i = digits.Length - 1; i >= 0; i--)
			{
				int d = digits[i] - '0';
				if (alt) { d *= 2; if (d > 9) d -= 9; }
				sum += d; alt = !alt;
			}
			return sum % 10 == 0;
		}

		private static string Mask(string pan) => pan.Length >= 10 ? pan[..6] + new string('·', pan.Length - 10) + pan[^4..] : pan;

		private static DateTime? ParseYymmdd(string? v)
		{
			if (v == null || v.Length != 6 || !v.All(char.IsDigit)) return null;
			try { return new DateTime(2000 + int.Parse(v[..2]), int.Parse(v.Substring(2, 2)), int.Parse(v.Substring(4, 2))); }
			catch { return null; }
		}

		private static bool IsPrintableAscii(string hex)
		{
			if (!HexUtil.IsHex(hex)) return false;
			foreach (byte b in HexUtil.Bytes(hex)) if (b < 0x20 || b > 0x7E) return false;
			return true;
		}

		// ── CA public key input ──────────────────────────────────────────
		// Accepts a CA record file (.Vxx / .Cxx / .sep, as the CA tab saves it)
		// or the ca_keypair_XX.txt beside it.
		public static RsaPublicKey LoadCaPublicKey(string path)
		{
			if (path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
			{
				var lines = File.ReadAllLines(path);
				string mod = "", exp = "03";
				for (int i = 0; i < lines.Length; i++)
				{
					string l = lines[i].Trim();
					if (l.StartsWith("PUBLIC_EXPONENT", StringComparison.OrdinalIgnoreCase)) exp = l.Split('=')[1].Trim();
					if (l.StartsWith("PUBLIC_MODULUS", StringComparison.OrdinalIgnoreCase) && i + 1 < lines.Length) mod = lines[i + 1].Trim();
				}
				if (!HexUtil.IsHex(mod) || mod.Length < 128) throw new InvalidDataException("No PUBLIC_MODULUS found in the key-pair file.");
				return new RsaPublicKey { ModulusHex = mod.ToUpperInvariant(), ExponentHex = exp.ToUpperInvariant() };
			}
			var rec = CaRecordParser.Parse(File.ReadAllBytes(path));
			return new RsaPublicKey { ModulusHex = rec.ModulusHex, ExponentHex = rec.ExponentHex };
		}

		// ── Plain-text report ────────────────────────────────────────────
		public static string BuildReport(CardImage img, IEnumerable<CheckResult> results, string caLabel)
		{
			var list = results.ToList();
			var sb = new StringBuilder();
			sb.AppendLine("EMV TLV Parser — Certification report");
			sb.AppendLine($"Generated {DateTime.Now:yyyy-MM-dd HH:mm}");
			sb.AppendLine();
			foreach (var (l, v) in img.Summary()) sb.AppendLine($"{l,-12}: {v}");
			sb.AppendLine($"{"CA key",-12}: {(caLabel.Length > 0 ? caLabel : "not loaded")}");
			sb.AppendLine();
			sb.AppendLine($"Passed {list.Count(x => x.Status == CheckStatus.Pass)}, failed {list.Count(x => x.Status == CheckStatus.Fail)}, " +
						  $"warnings {list.Count(x => x.Status == CheckStatus.Warn)}, not run {list.Count(x => x.Status == CheckStatus.NotRun)}");
			sb.AppendLine(new string('═', 70));
			foreach (var g in list.GroupBy(x => x.Group))
			{
				sb.AppendLine(g.Key.ToUpperInvariant());
				foreach (var c in g)
				{
					sb.AppendLine($"{c.Id,-6} {c.Status.ToString().ToUpperInvariant(),-7} {c.Name}");
					sb.AppendLine($"       {c.Summary}");
					foreach (var e in c.Evidence) sb.AppendLine($"         {e}");
					if (c.Reference.Length > 0) sb.AppendLine($"       ref: {c.Reference}");
				}
				sb.AppendLine();
			}
			return sb.ToString();
		}
	}
}
