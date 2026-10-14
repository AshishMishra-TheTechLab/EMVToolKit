namespace TLV_Parser
{
	// With the interface on Auto the card is run twice, once through the chip
	// contacts and once contactless, and the two results are shown and
	// reported as one: stages and checks labelled by interface, traces one
	// after the other, the verdict the worse of the two.
	public static class InterfacePasses
	{
		public static ReadOptions With(this ReadOptions o, ReadInterface iface)
		{
			var c = (ReadOptions)o.GetType().GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(o, null)!;
			c.Interface = iface;
			return c;
		}

		public static ReadInterface Opposite(ReadInterface i) => i == ReadInterface.Contact ? ReadInterface.Contactless : ReadInterface.Contact;

		// Which interface a connected card is on: the operator's choice, else the
		// reader's name, else the shape of the ATR.
		public static ReadInterface PassInterface(ReadInterface chosen, string readerName, string atr)
		{
			if (chosen != ReadInterface.Auto) return chosen;
			return (EmvCardReader.ReaderHint(readerName) ?? EmvCardReader.AtrHint(atr)) == "contactless" ? ReadInterface.Contactless : ReadInterface.Contact;
		}

		public static string Label(ReadInterface i) => i == ReadInterface.Contactless ? "Contactless" : "Contact";

		public static CardReadResult Merge(CardReadResult a, CardReadResult b)
		{
			var m = new CardReadResult
			{
				Reader = a.Reader == b.Reader ? a.Reader : $"{a.Reader} + {b.Reader}",
				Atr = a.Atr, Interface = $"{a.Interface} + {b.Interface}", Aid = a.Aid.Length > 0 ? a.Aid : b.Aid, Label = a.Label.Length > 0 ? a.Label : b.Label,
				Fci = a.Fci, PdolData = a.PdolData, Tvr = a.Tvr, TerminalDecision = a.TerminalDecision, DefaultDecision = a.DefaultDecision,
				LogFormat = a.LogFormat, IssuerKey = a.IssuerKey ?? b.IssuerKey, IccKey = a.IccKey ?? b.IccKey, CaKeyUsed = a.CaKeyUsed ?? b.CaKeyUsed,
				OdaVerified = a.OdaVerified == false || b.OdaVerified == false ? false : a.OdaVerified == true || b.OdaVerified == true ? true : null,
				Aip = a.Aip, Afl = a.Afl, GpoResponse = a.GpoResponse, Un = a.Un, Perso = a.Perso.Length > b.Perso.Length ? a.Perso : b.Perso, Image = a.Image ?? b.Image,
				PseFciRaw = a.PseFciRaw, PpseFciRaw = b.PpseFciRaw.Length > 0 ? b.PpseFciRaw : a.PpseFciRaw, AppFciRaw = a.AppFciRaw, GpoRaw = a.GpoRaw, InternalAuthRaw = a.InternalAuthRaw, GenAcRaw = a.GenAcRaw, GenAcRequest = a.GenAcRequest
			};
			m.Log.AddRange(a.Log);
			m.OdaLines.AddRange(a.OdaLines.Select(l => Cap(a.Interface) + ": " + l)); m.OdaLines.AddRange(b.OdaLines.Select(l => Cap(b.Interface) + ": " + l));
			m.DataChecks.AddRange(a.DataChecks); m.DataChecks.AddRange(b.DataChecks.Where(d => !a.DataChecks.Any(x => x.Point == d.Point)));
			m.Aids.AddRange(a.Aids); m.Aids.AddRange(b.Aids.Where(x => !a.Aids.Contains(x)));
			foreach (var kv in a.AidLabels) m.AidLabels[kv.Key] = kv.Value; foreach (var kv in b.AidLabels) m.AidLabels.TryAdd(kv.Key, kv.Value);
			m.Records.AddRange(a.Records); foreach (var kv in a.Data) m.Data[kv.Key] = kv.Value;
			m.PseRecordsRaw.AddRange(a.PseRecordsRaw); m.RecordsRaw.AddRange(a.RecordsRaw); foreach (var kv in a.GetDataRaw) m.GetDataRaw[kv.Key] = kv.Value;
			m.Trace.Add($"════════ {Cap(a.Interface).ToUpperInvariant()} PASS ({a.Reader}) ════════"); m.Trace.AddRange(a.Trace);
			m.Trace.Add(""); m.Trace.Add($"════════ {Cap(b.Interface).ToUpperInvariant()} PASS ({b.Reader}) ════════"); m.Trace.AddRange(b.Trace);
			m.Warnings.AddRange(a.Warnings.Select(w => Cap(a.Interface) + ": " + w)); m.Warnings.AddRange(b.Warnings.Select(w => Cap(b.Interface) + ": " + w));
			foreach (var s in a.Stages) m.Stages.Add(Prefixed(s, Cap(a.Interface)));
			foreach (var s in b.Stages) m.Stages.Add(Prefixed(s, Cap(b.Interface)));
			m.OfflineTests.AddRange(a.OfflineTests); m.OfflineTests.AddRange(b.OfflineTests);
			m.Checks.AddRange(a.Checks);
			m.Checks.AddRange(b.Checks.Where(c => !c.Group.StartsWith("Magstripe")));   // the stripe is checked once
			return m;
		}

		public static LiveTransactionResult Merge(LiveTransactionResult a, LiveTransactionResult b, CardReadResult read)
		{
			var m = new LiveTransactionResult
			{
				Read = read, Method = a.Method.Length > 0 ? a.Method : b.Method,
				Cid1 = a.Cid1, Cid2 = a.Cid2, Atc = a.Atc, Arqc = a.Arqc, Iad1 = a.Iad1, Tc = a.Tc, Iad2 = a.Iad2,
				CdaRequested = a.CdaRequested || b.CdaRequested, CdaVerified1 = a.CdaVerified1 && b.CdaVerified1, CdaVerified2 = a.CdaVerified2 && b.CdaVerified2,
				ArqcVerified = a.ArqcVerified && b.ArqcVerified, IssuerAuthSent = a.IssuerAuthSent || b.IssuerAuthSent, TcVerified = a.TcVerified && b.TcVerified,
				ScriptSent = a.ScriptSent || b.ScriptSent, ScriptAccepted = (!a.ScriptSent || a.ScriptAccepted) && (!b.ScriptSent || b.ScriptAccepted) && (a.ScriptSent || b.ScriptSent),
				Completed = a.Completed && b.Completed, OdaOnly = a.OdaOnly && b.OdaOnly
			};
			m.Summary.Add($"— {Cap(a.Read.Interface)} —"); m.Summary.AddRange(a.Summary);
			m.Summary.Add($"— {Cap(b.Read.Interface)} —"); m.Summary.AddRange(b.Summary);
			return m;
		}

		private static StageResult Prefixed(StageResult s, string label)
		{
			var p = new StageResult { Name = $"{label} · {s.Name}", Status = s.Status, Summary = s.Summary, Section = s.Section };
			p.Evidence.AddRange(s.Evidence);
			return p;
		}

		public static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
	}
}
