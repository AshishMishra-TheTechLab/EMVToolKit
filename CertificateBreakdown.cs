namespace TLV_Parser
{
	// The issuer (90) and ICC (9F46) public key certificates of parsed data,
	// laid out field by field as a validation tool shows them: ciphertext,
	// plaintext recovered with the CA key (then the issuer key), every field
	// of the recovered block, the SHA-1 input and result, the full modulus and
	// exponent, and a PASS / FAIL line for each rule the certificate must meet.
	public static class CertificateBreakdown
	{
		public enum Kind { Section, Rule, Label, Value, Field, Ok, Fail, Note }
		public sealed record Line(Kind Kind, string Label, string Value = "");

		public static List<Line> Build(List<EmvTlvParser.TlvData> nodes, SchemeCatalog? scheme, Func<string, string, RsaPublicKey?>? caLookup)
		{
			var o = new List<Line>();
			if (nodes.Count == 0) return o;
			CardImage img;
			try { img = CardImage.Build(nodes, scheme); } catch { return o; }
			string? cert90 = img.First("90");
			if (cert90 == null) return o;

			Section(o, "ISSUER PUBLIC KEY");
			string rid = img.Aid is { Length: >= 10 } a ? a.Substring(0, 10).ToUpperInvariant() : "";
			string index = img.First("8F") ?? "";
			string ridFrom = rid.Length > 0 ? "from the AID" : "";
			var ca = rid.Length > 0 && index.Length == 2 ? caLookup?.Invoke(rid, index) : null;
			// XEMV data often has no AID (4F / 84). The RID then comes from the
			// detected scheme, or else from the CA key with this index whose
			// recovery gives a valid issuer certificate (header 6A 02, trailer BC).
			if (ca == null && rid.Length == 0 && index.Length == 2 && caLookup != null)
			{
				var candidates = new List<(string Rid, string From)>();
				if (scheme?.Rid is { Length: 10 } sr) candidates.Add((sr.ToUpperInvariant(), $"from the scheme {scheme.Name} (the data has no AID)"));
				foreach (var sc in TagCatalog.Current.Schemes)
					if (sc.Rid.Length == 10 && !candidates.Any(c => c.Rid.Equals(sc.Rid, StringComparison.OrdinalIgnoreCase)))
						candidates.Add((sc.Rid.ToUpperInvariant(), $"found by index {index}: the CA key of {sc.Name} recovers the certificate (the data has no AID)"));
				foreach (var (cr, from) in candidates)
				{
					var key = caLookup(cr, index);
					if (key == null) continue;
					var probe = EmvCertificates.VerifyIssuerCert(key, cert90, img.First("92") ?? "", img.First("9F32") ?? "03", img.PanDigits ?? "");
					if (probe.RecoveredHex.StartsWith("6A02", StringComparison.OrdinalIgnoreCase) && probe.RecoveredHex.EndsWith("BC", StringComparison.OrdinalIgnoreCase))
					{ ca = key; rid = cr; ridFrom = from; break; }
				}
			}
			o.Add(new Line(Kind.Label, "CA Public Key", $"RID {(rid.Length > 0 ? rid : "?")}{(ridFrom.Length > 0 ? " (" + ridFrom + ")" : "")}, index {(index.Length > 0 ? index : "? (no 8F)")}" + (ca != null ? $", {ca.Bytes * 8}-bit, exponent {ca.ExponentHex}" : "")));
			if (ca == null)
			{
				o.Add(new Line(Kind.Fail, rid.Length == 0
					? $"✘ The data has no AID (4F / 84), so the CA key RID is unknown, and no CA key with index {index} in the CA dictionary (Settings > CA Keys) recovers this issuer certificate."
					: $"✘ CA public key RID {rid} index {index} is not in the CA dictionary (Settings > CA Keys): the certificate cannot be recovered."));
				return o;
			}

			string rem92 = img.First("92") ?? "", exp32 = img.First("9F32") ?? "";
			var issuer = EmvCertificates.VerifyIssuerCert(ca, cert90, rem92, exp32.Length > 0 ? exp32 : "03", img.PanDigits ?? "");
			IssuerFields(o, ca, cert90, rem92, exp32, issuer, img);

			if (issuer.Key == null) return o;
			int n = 0;
			foreach (var occ in img.Occurrences("9F46"))
			{
				n++;
				string rem = img.Tags.FirstOrDefault(t => t.Tag == "9F48" && t.Dgi == occ.Dgi)?.Value ?? img.First("9F48") ?? "";
				string exp = img.Tags.FirstOrDefault(t => t.Tag == "9F47" && t.Dgi == occ.Dgi)?.Value ?? img.First("9F47") ?? "03";
				string iface = img.InterfaceOf(occ) ?? "contact";
				var notes = new List<string>();
				string staticData = img.StaticDataToBeAuthenticated(iface == "contactless" ? img.ContactlessAfl ?? img.Afl : img.Afl, iface == "contactless" ? img.ContactlessAip ?? img.Aip : img.Aip, notes);
				var icc = EmvCertificates.VerifyIccCert(issuer.Key, occ.Value, rem, exp, staticData, img.PanDigits ?? "");
				string signs = $"static data of the {iface} AFL";
				if (!icc.Verified && icc.RecoveredHex.StartsWith("6A04"))
					foreach (var (label, data) in CertificationEngine.StaticDataCandidates(img))
					{
						var alt = EmvCertificates.VerifyIccCert(issuer.Key, occ.Value, rem, exp, data, img.PanDigits ?? "");
						if (alt.Verified) { icc = alt; staticData = data; signs = label; break; }
					}
				Section(o, $"ICC PUBLIC KEY{(img.Occurrences("9F46").Count() > 1 ? $" {n} ({iface}, DGI {occ.Dgi})" : "")}");
				IccFields(o, issuer.Key, occ.Value, rem, exp, staticData, signs, icc, img);
				var twins = img.Occurrences("9F46").Where(x => x.Dgi != occ.Dgi && x.Value.Equals(occ.Value, StringComparison.OrdinalIgnoreCase)).ToList();
				foreach (var t in twins)
				{
					string ti = img.InterfaceOf(t) ?? "interface unknown";
					o.Add(new Line(Kind.Fail, $"✘ Same ICC certificate (9F46) as DGI {t.Dgi} ({ti}): contact and contactless need their own certificate, each signing its own static data."));
				}
			}
			return o;
		}

		private static void Section(List<Line> o, string title)
		{
			o.Add(new Line(Kind.Rule, new string('-', 70)));
			o.Add(new Line(Kind.Section, title));
			o.Add(new Line(Kind.Rule, new string('-', 70)));
		}

		private static string Hx(string s, int byteOffset, int bytes) => s.Length >= (byteOffset + bytes) * 2 ? s.Substring(byteOffset * 2, bytes * 2) : "";

		private static void IssuerFields(List<Line> o, RsaPublicKey ca, string cert90, string rem92, string exp32, CertCheck v, CardImage img)
		{
			o.Add(new Line(Kind.Label, "Ciphertext IPK Certificate:"));
			o.Add(new Line(Kind.Value, cert90));
			string rec = v.RecoveredHex;
			if (rec.Length == 0)
			{
				foreach (var p in v.Problems) o.Add(new Line(Kind.Fail, "✘ " + p));
				return;
			}
			o.Add(new Line(Kind.Label, "Plaintext IPK Certificate:"));
			o.Add(new Line(Kind.Value, rec));
			o.Add(new Line(Kind.Note, ""));
			int nca = ca.Bytes;
			int ni = Convert.ToInt32(Hx(rec, 13, 1).PadLeft(2, '0'), 16);
			string leftmost = Hx(rec, 15, nca - 36);
			bool padded = ni <= nca - 36;
			string keyPart = padded && leftmost.Length >= ni * 2 ? leftmost.Substring(0, ni * 2) : leftmost;
			string pad = padded && leftmost.Length >= ni * 2 ? leftmost.Substring(ni * 2) : "";

			o.Add(new Line(Kind.Label, "Recovered Data Header:", Hx(rec, 0, 1)));
			o.Add(new Line(Kind.Field, "*Certificate Format:", Hx(rec, 1, 1)));
			o.Add(new Line(Kind.Field, "*Issuer Identification Number:", Hx(rec, 2, 4)));
			o.Add(new Line(Kind.Field, "*Certificate Expiration Date (mmyy):", Hx(rec, 6, 2)));
			o.Add(new Line(Kind.Field, "*Certificate Serial Number:", Hx(rec, 8, 3)));
			o.Add(new Line(Kind.Field, "*Hash Algorithm Indicator:", Hx(rec, 11, 1)));
			o.Add(new Line(Kind.Field, "*IPK Algorithm Indicator:", Hx(rec, 12, 1)));
			o.Add(new Line(Kind.Field, "*IPK Length:", $"{Hx(rec, 13, 1)} ({ni})"));
			o.Add(new Line(Kind.Field, "*IPK Exponent Length:", Hx(rec, 14, 1)));
			o.Add(new Line(Kind.Field, "*IPK or Leftmost digits of the IPK:"));
			o.Add(new Line(Kind.Value, keyPart));
			if (pad.Length > 0) o.Add(new Line(Kind.Field, "*Pad Pattern:", pad));
			o.Add(new Line(Kind.Label, "Hash Result:", v.EmbeddedHashHex));
			o.Add(new Line(Kind.Label, "Recovered Data Trailer:", rec.Substring(rec.Length - 2)));
			o.Add(new Line(Kind.Note, ""));
			o.Add(new Line(Kind.Field, "*IPK Remainder:", rem92));
			o.Add(new Line(Kind.Field, "*IPK Exponent:", exp32));
			o.Add(new Line(Kind.Note, ""));
			o.Add(new Line(Kind.Label, "Input to SHA-1 Hash:"));
			o.Add(new Line(Kind.Value, Hx(rec, 1, 14) + leftmost + (padded ? "" : rem92) + exp32));
			HashResult(o, v);
			o.Add(new Line(Kind.Note, ""));
			if (v.Key != null)
			{
				o.Add(new Line(Kind.Label, "Full IPK Modulus:"));
				o.Add(new Line(Kind.Value, v.Key.ModulusHex));
				o.Add(new Line(Kind.Label, "IPK Exponent:", v.Key.ExponentHex));
				o.Add(new Line(Kind.Note, ""));
			}

			o.Add(new Line(Kind.Label, "Validation:"));
			Rule(o, cert90.Length / 2 == nca, $"Certificate length {cert90.Length / 2} bytes equals the CA key length {nca} bytes");
			Rule(o, Hx(rec, 0, 1) == "6A", "Recovered data header is 6A");
			Rule(o, Hx(rec, 1, 1) == "02", "Certificate format is 02");
			Rule(o, rec.EndsWith("BC"), "Recovered data trailer is BC");
			string id = Hx(rec, 2, 4).TrimEnd('F', 'f'), pan = img.PanDigits ?? "";
			Rule(o, id.Length >= 3 && pan.StartsWith(id), $"Issuer identification number {id} is the leftmost part of the PAN");
			ExpiryRules(o, Hx(rec, 6, 2), "Issuer certificate", ca.Expiry);
			Rule(o, Hx(rec, 11, 1) == "01", "Hash algorithm indicator is 01 (SHA-1)");
			Rule(o, Hx(rec, 12, 1) == "01", "IPK algorithm indicator is 01 (RSA)");
			Rule(o, exp32.Length > 0 && Convert.ToInt32(Hx(rec, 14, 1).PadLeft(2, '0'), 16) == exp32.Length / 2, $"IPK exponent length matches 9F32 ({(exp32.Length > 0 ? exp32 : "absent")})");
			Rule(o, exp32 is "03" or "010001", "IPK exponent is 3 or 65537");
			Rule(o, padded ? rem92.Length == 0 : rem92.Length / 2 == ni - (nca - 36), padded ? "No IPK remainder needed (92 absent)" : $"IPK remainder (92) holds the {ni - (nca - 36)} bytes the certificate cannot");
			Rule(o, v.EmbeddedHashHex.Length > 0 && v.EmbeddedHashHex == v.ExpectedHashHex, "Hash result matches the SHA-1 of the certificate data");
		}

		private static void IccFields(List<Line> o, RsaPublicKey ipk, string cert, string rem, string exp, string staticData, string signs, CertCheck v, CardImage img)
		{
			o.Add(new Line(Kind.Label, "Ciphertext ICC Certificate:"));
			o.Add(new Line(Kind.Value, cert));
			string rec = v.RecoveredHex;
			if (rec.Length == 0)
			{
				foreach (var p in v.Problems) o.Add(new Line(Kind.Fail, "✘ " + p));
				return;
			}
			o.Add(new Line(Kind.Label, "Plaintext ICC Certificate:"));
			o.Add(new Line(Kind.Value, rec));
			o.Add(new Line(Kind.Note, ""));
			int ni = ipk.Bytes;
			int nic = Convert.ToInt32(Hx(rec, 19, 1).PadLeft(2, '0'), 16);
			string leftmost = Hx(rec, 21, ni - 42);
			bool padded = nic <= ni - 42;
			string keyPart = padded && leftmost.Length >= nic * 2 ? leftmost.Substring(0, nic * 2) : leftmost;
			string pad = padded && leftmost.Length >= nic * 2 ? leftmost.Substring(nic * 2) : "";

			o.Add(new Line(Kind.Label, "Recovered Data Header:", Hx(rec, 0, 1)));
			o.Add(new Line(Kind.Field, "*Certificate Format:", Hx(rec, 1, 1)));
			o.Add(new Line(Kind.Field, "*Application PAN:", Hx(rec, 2, 10)));
			o.Add(new Line(Kind.Field, "*Certificate Expiration Date (mmyy):", Hx(rec, 12, 2)));
			o.Add(new Line(Kind.Field, "*Certificate Serial Number:", Hx(rec, 14, 3)));
			o.Add(new Line(Kind.Field, "*Hash Algorithm Indicator:", Hx(rec, 17, 1)));
			o.Add(new Line(Kind.Field, "*ICC PK Algorithm Indicator:", Hx(rec, 18, 1)));
			o.Add(new Line(Kind.Field, "*ICC PK Length:", $"{Hx(rec, 19, 1)} ({nic})"));
			o.Add(new Line(Kind.Field, "*ICC PK Exponent Length:", Hx(rec, 20, 1)));
			o.Add(new Line(Kind.Field, "*ICC PK or Leftmost digits of the ICC PK:"));
			o.Add(new Line(Kind.Value, keyPart));
			if (pad.Length > 0) o.Add(new Line(Kind.Field, "*Pad Pattern:", pad));
			o.Add(new Line(Kind.Label, "Hash Result:", v.EmbeddedHashHex));
			o.Add(new Line(Kind.Label, "Recovered Data Trailer:", rec.Substring(rec.Length - 2)));
			o.Add(new Line(Kind.Note, ""));
			o.Add(new Line(Kind.Field, "*ICC PK Remainder:", rem));
			o.Add(new Line(Kind.Field, "*ICC PK Exponent:", exp));
			o.Add(new Line(Kind.Field, $"*Static Data to be Authenticated ({staticData.Length / 2} bytes, {signs}):"));
			o.Add(new Line(Kind.Value, staticData));
			o.Add(new Line(Kind.Note, ""));
			o.Add(new Line(Kind.Label, "Input to SHA-1 Hash:"));
			o.Add(new Line(Kind.Value, Hx(rec, 1, 20) + leftmost + (padded ? "" : rem) + exp + staticData));
			HashResult(o, v);
			o.Add(new Line(Kind.Note, ""));
			if (v.Key != null)
			{
				o.Add(new Line(Kind.Label, "Full ICC PK Modulus:"));
				o.Add(new Line(Kind.Value, v.Key.ModulusHex));
				o.Add(new Line(Kind.Label, "ICC PK Exponent:", v.Key.ExponentHex));
				o.Add(new Line(Kind.Note, ""));
			}

			o.Add(new Line(Kind.Label, "Validation:"));
			Rule(o, cert.Length / 2 == ni, $"Certificate length {cert.Length / 2} bytes equals the issuer key length {ni} bytes");
			Rule(o, Hx(rec, 0, 1) == "6A", "Recovered data header is 6A");
			Rule(o, Hx(rec, 1, 1) == "04", "Certificate format is 04");
			Rule(o, rec.EndsWith("BC"), "Recovered data trailer is BC");
			string certPan = Hx(rec, 2, 10).TrimEnd('F', 'f');
			Rule(o, certPan.Length > 0 && string.Equals(certPan, img.PanDigits, StringComparison.OrdinalIgnoreCase), "Application PAN in the certificate equals 5A");
			ExpiryRules(o, Hx(rec, 12, 2), "ICC certificate", "");
			if (img.Expiry is { Length: 6 } appExp && Hx(rec, 12, 2) is { Length: 4 } ce)
				Rule(o, string.CompareOrdinal(ce.Substring(2) + ce.Substring(0, 2), appExp.Substring(0, 4)) >= 0, "ICC certificate does not expire before the application (5F24)");
			Rule(o, Hx(rec, 17, 1) == "01", "Hash algorithm indicator is 01 (SHA-1)");
			Rule(o, Hx(rec, 18, 1) == "01", "ICC PK algorithm indicator is 01 (RSA)");
			Rule(o, Convert.ToInt32(Hx(rec, 20, 1).PadLeft(2, '0'), 16) == exp.Length / 2, $"ICC PK exponent length matches 9F47 ({exp})");
			Rule(o, padded ? rem.Length == 0 : rem.Length / 2 == nic - (ni - 42), padded ? "No ICC PK remainder needed (9F48 absent)" : $"ICC PK remainder (9F48) holds the {nic - (ni - 42)} bytes the certificate cannot");
			Rule(o, v.EmbeddedHashHex.Length > 0 && v.EmbeddedHashHex == v.ExpectedHashHex, "Hash result matches the SHA-1 of the certificate data and the static data");
		}

		private static void HashResult(List<Line> o, CertCheck v)
		{
			if (v.EmbeddedHashHex.Length > 0 && v.EmbeddedHashHex == v.ExpectedHashHex) o.Add(new Line(Kind.Ok, $"-> Hash matched ({v.ExpectedHashHex})"));
			else o.Add(new Line(Kind.Fail, $"-> Hash MISMATCH: computed {v.ExpectedHashHex}, certificate {v.EmbeddedHashHex}"));
		}

		// MMYY: a real month, not passed, and (when the CA key's expiry is known) not after it.
		private static void ExpiryRules(List<Line> o, string mmyy, string what, string caExpiry)
		{
			bool ok = mmyy.Length == 4 && mmyy.All(char.IsDigit) && int.Parse(mmyy.Substring(0, 2)) is >= 1 and <= 12;
			Rule(o, ok, $"{what} expiry {mmyy} is a valid MMYY date");
			if (!ok) return;
			var end = new DateTime(2000 + int.Parse(mmyy.Substring(2)), int.Parse(mmyy.Substring(0, 2)), 1).AddMonths(1).AddDays(-1);
			Rule(o, end >= DateTime.Today, $"{what} is valid until {end:dd MMM yyyy}" + (end < DateTime.Today ? " — EXPIRED" : ""));
			if (caExpiry.Length == 4 && caExpiry.All(char.IsDigit))
			{
				var ca = new DateTime(2000 + int.Parse(caExpiry.Substring(2)), int.Parse(caExpiry.Substring(0, 2)), 1).AddMonths(1).AddDays(-1);
				Rule(o, end <= ca, $"{what} expires no later than the CA key ({caExpiry.Substring(0, 2)}/{caExpiry.Substring(2)})");
			}
		}

		private static void Rule(List<Line> o, bool ok, string text) => o.Add(new Line(ok ? Kind.Ok : Kind.Fail, (ok ? "✔ " : "✘ ") + text));

		// Plain text, for Copy and Save.
		public static string Text(List<Line> lines) =>
			string.Join(Environment.NewLine, lines.Select(l => l.Value.Length > 0 && l.Label.Length > 0 ? $"{l.Label} {l.Value}" : l.Label.Length > 0 ? l.Label : l.Value));
	}
}
