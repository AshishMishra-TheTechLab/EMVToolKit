namespace TLV_Parser
{
	// The card verification value tests: the iCVV / iCVC in the chip's track 2
	// equivalent data (57) and the CVV / CVC1 on the magnetic stripe, each
	// recomputed with the CVK (Visa CVV algorithm, which Mastercard CVC1 /
	// iCVC and UnionPay CVN share). The chip value uses service code 999, the
	// stripe value the track's own service code; the two must differ.
	public static class CvvTests
	{
		public static readonly IReadOnlyList<(string Id, string Name, string Description)> All = new[]
		{
			("CVV-CHIP", "Chip CVV / iCVC", "The 3-digit value in the chip's track 2 equivalent data (57) equals the iCVV / iCVC computed with the CVK and service code 999, and is not the stripe CVV."),
			("CVV-MAG", "Magstripe CVV / CVC1", "The 3-digit value on the typed magnetic-stripe track 2 (and track 1) equals the CVV / CVC1 computed with the CVK and the track's service code, and is not the chip iCVV."),
			("CVV2", "CVV2 / CVC2", "The 3-digit value printed on the back of the card equals the CVV2 / CVC2 computed with the CVK and service code 000."),
			("PVV-CHIP", "Chip PVV", "The PVKI and PVV in the chip's track 2 equivalent data (57) equal the Visa PVV computed with the PVK and the card's PIN."),
			("PVV-MAG", "Magstripe PVV", "The PVKI and PVV on the typed magnetic-stripe track 2 (and track 1) equal the Visa PVV computed with the PVK and the card's PIN.")
		};

		public static bool NeedsCvk(string id) => id is "CVV-CHIP" or "CVV-MAG" or "CVV2";
		public static bool NeedsPvk(string id) => id is "PVV-CHIP" or "PVV-MAG";

		public static bool IsCvvTest(string id) => All.Any(t => t.Id == id);

		public sealed class Outcome
		{
			public StageStatus Status;
			public string Summary = "";
			public readonly List<string> Lines = new();
		}

		private static bool CvkOk(string cvk) => cvk.Length == 32 && cvk.All(Uri.IsHexDigit);

		// Where a 3-digit value sits in the discretionary data: at the given
		// 1-based offset, or every position when no offset is given.
		private static List<int> Positions(string dd, string value, int? offset)
		{
			if (offset is { } off) return off >= 1 && off + 2 <= dd.Length && dd.Substring(off - 1, 3) == value ? new List<int> { off } : new List<int>();
			var at = new List<int>();
			for (int i = 0; i + 3 <= dd.Length; i++) if (dd.Substring(i, 3) == value) at.Add(i + 1);
			return at;
		}

		private static string Where(List<int> at, int? offset) =>
			offset != null ? $"at offset {offset}" : at.Count == 1 ? $"at offset {at[0]} (no offset given; found by search)" : $"at offsets {string.Join(", ", at)} (no offset given; found by search)";

		// Chip: track 2 equivalent data (57) as hex, '9F1F' optional (ASCII hex).
		public static Outcome Chip(string? track57, string? track1Dd9F1F, string cvk, int? offset, bool contactless)
		{
			var o = new Outcome();
			if (string.IsNullOrEmpty(track57)) { o.Status = StageStatus.NotRun; o.Summary = "Not applicable: the card has no track 2 equivalent data (57) on this interface."; return o; }
			if (!CvkOk(cvk)) { o.Status = StageStatus.NotRun; o.Summary = "Not run: no CVK (32 hex). Type it in the selection box or add it to the issuer key profile."; return o; }
			var t = PvtChecks.ParseTracks(new MagstripeInput { Track2 = track57.ToUpperInvariant().TrimEnd('F') });
			if (!t.Format2Ok) { o.Status = StageStatus.Fail; o.Summary = "Track 2 equivalent data (57) is malformed: " + string.Join(" ", t.Problems2); return o; }

			string icvv = EmvCrypto.Cvv(t.Pan2, t.Exp2, "999", cvk), cvv1 = EmvCrypto.Cvv(t.Pan2, t.Exp2, t.Sc2, cvk);
			o.Lines.Add($"Track 2 equivalent (57): PAN {TransactionReport.MaskPan(t.Pan2)}, expiry {t.Exp2} (YYMM), service code {t.Sc2}, discretionary data {t.Dd2.Length} digits");
			o.Lines.Add($"CVK KCV {EmvCrypto.Kcv(cvk)}");
			o.Lines.Add($"iCVV / iCVC computed (PAN || {t.Exp2} || 999): {icvv}");
			o.Lines.Add($"Stripe CVV / CVC1 computed (PAN || {t.Exp2} || {t.Sc2}): {cvv1}");
			if (offset != null) o.Lines.Add($"Value at offset {offset} of the discretionary data: {(offset >= 1 && offset + 2 <= t.Dd2.Length ? t.Dd2.Substring(offset.Value - 1, 3) : "outside the data")}");

			var atI = Positions(t.Dd2, icvv, offset);
			var atS = Positions(t.Dd2, cvv1, offset);
			if (track1Dd9F1F is { Length: > 0 } t1)
			{
				string dd1 = Ascii(t1);
				o.Lines.Add(dd1.Contains(icvv) ? $"Track 1 discretionary data (9F1F) also carries the iCVV {icvv}" : $"Track 1 discretionary data (9F1F) \"{dd1}\" does not contain the iCVV {icvv}");
			}

			if (atI.Count > 0) { o.Status = StageStatus.Pass; o.Summary = $"Chip CVV passed: the track 2 equivalent data carries the iCVV {icvv} {Where(atI, offset)}."; return o; }
			if (atS.Count > 0) { o.Status = StageStatus.Fail; o.Summary = $"Chip CVV failed: the track 2 equivalent data carries the stripe CVV {cvv1} {Where(atS, offset)}, not the iCVV {icvv} (service code 999)."; return o; }
			string none = offset != null ? $"the value at offset {offset} matches neither the iCVV {icvv} nor the stripe CVV {cvv1}" : $"no 3-digit field of the discretionary data matches the iCVV {icvv} or the stripe CVV {cvv1}";
			if (contactless) { o.Status = StageStatus.Warn; o.Summary = $"Chip CVV not matched on contactless: {none}. A contactless track may carry a dynamic value (dCVV / CVC3) instead."; return o; }
			o.Status = StageStatus.Fail; o.Summary = $"Chip CVV failed: {none} under this CVK (KCV {EmvCrypto.Kcv(cvk)}).";
			return o;
		}

		// Magnetic stripe: the typed tracks; the chip PAN (when read) must match.
		public static Outcome Magstripe(MagstripeInput? m, string cvk, string? chipPan, int? fallbackOffset)
		{
			var o = new Outcome();
			if (m == null || m.Track2.Trim().Length == 0) { o.Status = StageStatus.NotRun; o.Summary = "Not run: type track 2 as read from the magnetic stripe in the selection box."; return o; }
			if (!CvkOk(cvk)) { o.Status = StageStatus.NotRun; o.Summary = "Not run: no CVK (32 hex). Type it in the selection box or add it to the issuer key profile."; return o; }
			var t = PvtChecks.ParseTracks(m);
			if (!t.Format2Ok) { o.Status = StageStatus.Fail; o.Summary = "Track 2 is malformed: " + string.Join(" ", t.Problems2); return o; }

			string cvv1 = EmvCrypto.Cvv(t.Pan2, t.Exp2, t.Sc2, cvk), icvv = EmvCrypto.Cvv(t.Pan2, t.Exp2, "999", cvk);
			int? off2 = m.Track2Offset ?? fallbackOffset;
			o.Lines.Add($"Track 2: PAN {TransactionReport.MaskPan(t.Pan2)}, expiry {t.Exp2} (YYMM), service code {t.Sc2}, discretionary data {t.Dd2.Length} digits");
			o.Lines.Add($"CVK KCV {EmvCrypto.Kcv(cvk)}");
			o.Lines.Add($"Stripe CVV / CVC1 computed (PAN || {t.Exp2} || {t.Sc2}): {cvv1}");
			o.Lines.Add($"iCVV computed (PAN || {t.Exp2} || 999): {icvv}");
			if (t.Sc2 == "999") o.Lines.Add("! The stripe carries service code 999, the value reserved for the chip's iCVV.");

			var problems = new List<string>();
			if (chipPan is { Length: > 0 } && chipPan != t.Pan2) problems.Add($"the stripe PAN {TransactionReport.MaskPan(t.Pan2)} is not the chip PAN {TransactionReport.MaskPan(chipPan)}");

			var at2 = Positions(t.Dd2, cvv1, off2);
			bool track2Ok = at2.Count > 0;
			if (track2Ok) o.Lines.Add($"Track 2 carries the CVV {cvv1} {Where(at2, off2)}");
			else if (Positions(t.Dd2, icvv, off2) is { Count: > 0 } atI) problems.Add($"track 2 carries the chip iCVV {icvv} {Where(atI, off2)}, not the stripe CVV {cvv1}");
			else problems.Add(off2 != null ? $"the track 2 value at offset {off2} is not the CVV {cvv1}" : $"no 3-digit field of track 2 matches the CVV {cvv1}");

			if (t.Has1)
			{
				if (!t.Format1Ok) problems.Add("track 1 is malformed: " + string.Join(" ", t.Problems1));
				else
				{
					if (t.Pan1 != t.Pan2) problems.Add("track 1 and track 2 carry different PANs");
					var at1 = Positions(t.Dd1, cvv1, m.Track1Offset);
					if (at1.Count > 0) o.Lines.Add($"Track 1 carries the CVV {cvv1} {Where(at1, m.Track1Offset)}");
					else problems.Add(m.Track1Offset != null ? $"the track 1 value at offset {m.Track1Offset} is not the CVV {cvv1}" : $"no 3-digit field of track 1 matches the CVV {cvv1}");
				}
			}

			if (problems.Count == 0) { o.Status = StageStatus.Pass; o.Summary = $"Magstripe CVV passed: the stripe carries the CVV {cvv1}" + (t.Has1 ? " on track 1 and track 2." : " on track 2."); return o; }
			o.Status = StageStatus.Fail;
			o.Summary = "Magstripe CVV failed: " + string.Join("; ", problems) + ".";
			return o;
		}

		// PVV: the discretionary data carries PVKI (1 digit) || PVV (4 digits),
		// usually at its start. Every position is tried, each with the PVKI found
		// there, so a different layout is still recognised (and named).
		public static Outcome Pvv(string pan, string dd, string where, string pvk, string pin, string? dd1 = null)
		{
			var o = new Outcome();
			if (!(pvk.Length == 32 && pvk.All(Uri.IsHexDigit))) { o.Status = StageStatus.NotRun; o.Summary = "Not run: no PVK (32 hex). Type it in the selection box or add it to the issuer key profile."; return o; }
			if (pin.Length < 4 || !pin.All(char.IsDigit)) { o.Status = StageStatus.NotRun; o.Summary = "Not run: type the card's PIN (4 to 12 digits) in the selection box; the PVV is computed from it."; return o; }
			o.Lines.Add($"{where}: PAN {TransactionReport.MaskPan(pan)}, discretionary data {dd.Length} digits");
			o.Lines.Add($"PVK KCV {EmvCrypto.Kcv(pvk)}; PIN entered (not shown)");
			int at = -1; string found = "";
			for (int i = 0; i + 5 <= dd.Length && at < 0; i++)
				if (char.IsDigit(dd[i]) && EmvCrypto.Pvv(pan, dd[i], pin, pvk) == dd.Substring(i + 1, 4)) { at = i + 1; found = dd.Substring(i, 5); }
			if (dd.Length >= 5 && char.IsDigit(dd[0]))
				o.Lines.Add($"Expected at the start (PVKI {dd[0]}): PVV {EmvCrypto.Pvv(pan, dd[0], pin, pvk)}; the data carries {dd.Substring(1, 4)}");
			if (at > 0)
			{
				o.Lines.Add($"PVKI {found[0]}, PVV {found.Substring(1)} at offset {at}");
				if (dd1 is { Length: > 0 }) o.Lines.Add(dd1.Contains(found) ? $"Track 1 carries the same PVKI and PVV ({found})" : $"! Track 1 does not carry the PVKI and PVV {found}");
				bool t1Bad = dd1 is { Length: > 0 } && !dd1.Contains(found);
				o.Status = t1Bad ? StageStatus.Fail : StageStatus.Pass;
				o.Summary = t1Bad ? $"PVV failed: track 2 carries PVKI {found[0]} PVV {found.Substring(1)} but track 1 does not." : $"PVV passed: {where.ToLowerInvariant()} carries PVKI {found[0]} and PVV {found.Substring(1)} at offset {at}, matching the PIN under this PVK.";
				return o;
			}
			o.Status = StageStatus.Fail;
			o.Summary = $"PVV failed: no PVKI + PVV in the {where.ToLowerInvariant()} matches the PIN under this PVK (KCV {EmvCrypto.Kcv(pvk)}). Wrong PIN, wrong PVK, or the PVV was not personalised.";
			return o;
		}

		public static Outcome PvvChip(string? track57, string pvk, string pin)
		{
			if (string.IsNullOrEmpty(track57)) return new Outcome { Status = StageStatus.NotRun, Summary = "Not applicable: the card has no track 2 equivalent data (57) on this interface." };
			var t = PvtChecks.ParseTracks(new MagstripeInput { Track2 = track57.ToUpperInvariant().TrimEnd('F') });
			if (!t.Format2Ok) return new Outcome { Status = StageStatus.Fail, Summary = "Track 2 equivalent data (57) is malformed: " + string.Join(" ", t.Problems2) };
			return Pvv(t.Pan2, t.Dd2, "Chip track 2 equivalent (57)", pvk, pin);
		}

		public static Outcome PvvMagstripe(MagstripeInput? m, string pvk, string pin)
		{
			if (m == null || m.Track2.Trim().Length == 0) return new Outcome { Status = StageStatus.NotRun, Summary = "Not run: type track 2 as read from the magnetic stripe in the selection box." };
			var t = PvtChecks.ParseTracks(m);
			if (!t.Format2Ok) return new Outcome { Status = StageStatus.Fail, Summary = "Track 2 is malformed: " + string.Join(" ", t.Problems2) };
			return Pvv(t.Pan2, t.Dd2, "Stripe track 2", pvk, pin, t.Has1 && t.Format1Ok ? t.Dd1 : null);
		}

		// CVV2 / CVC2: service code 000. Issuers compute it over the expiry as
		// YYMM or MMYY; both are tried and the one that matches is named.
		public static Outcome Cvv2(string? pan, string? expiryYymm, string printed, string cvk)
		{
			var o = new Outcome();
			if (printed.Length == 0) { o.Status = StageStatus.NotRun; o.Summary = "Not run: type the 3-digit CVV2 printed on the back of the card in the selection box."; return o; }
			if (!CvkOk(cvk)) { o.Status = StageStatus.NotRun; o.Summary = "Not run: no CVK (32 hex). Type it in the selection box or add it to the issuer key profile."; return o; }
			if (string.IsNullOrEmpty(pan) || expiryYymm is not { Length: >= 4 }) { o.Status = StageStatus.NotRun; o.Summary = "Not run: the card number or expiry could not be read."; return o; }
			string yymm = expiryYymm.Substring(0, 4), mmyy = yymm.Substring(2, 2) + yymm.Substring(0, 2);
			string a = EmvCrypto.Cvv(pan, yymm, "000", cvk), b = EmvCrypto.Cvv(pan, mmyy, "000", cvk);
			o.Lines.Add($"PAN {TransactionReport.MaskPan(pan)}, expiry {yymm} (YYMM), service code 000; CVK KCV {EmvCrypto.Kcv(cvk)}");
			o.Lines.Add($"CVV2 over YYMM {yymm}: {a}; over MMYY {mmyy}: {b}; printed: {printed}");
			if (printed == a || printed == b) { o.Status = StageStatus.Pass; o.Summary = $"CVV2 passed: the printed value {printed} matches the CVV2 computed over the expiry as {(printed == a ? "YYMM" : "MMYY")}."; return o; }
			o.Status = StageStatus.Fail; o.Summary = $"CVV2 failed: the printed value {printed} matches neither {a} (expiry YYMM) nor {b} (expiry MMYY) under this CVK.";
			return o;
		}

		private static string Ascii(string hex)
		{
			try { return new string(HexUtil.Bytes(hex).Select(b => b is >= 0x20 and < 0x7F ? (char)b : '.').ToArray()); }
			catch { return hex; }
		}
	}
}
