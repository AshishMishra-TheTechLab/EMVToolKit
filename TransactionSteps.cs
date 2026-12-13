using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace TLV_Parser
{
	// The complete cycle of one terminal transaction, step by step: the
	// terminal data used, then each EMV section with its verdicts and every
	// command, response and value from the trace. PAN and track data are
	// masked (8 + 4, track 2 PAN only); keys show only their length and KCV;
	// the PIN never reaches the trace.
	public static class TransactionSteps
	{
		public enum Kind { Heading, Section, Pass, Fail, Warn, Info, Value, Line }
		public sealed record Step(Kind Kind, string Text);

		public static List<Step> Build(TerminalOutcome o)
		{
			var steps = new List<Step>();
			var req = o.Request;
			var r = o.Txn?.Read;
			var mask = Masker(o);

			steps.Add(new(Kind.Info, "TRANSACTION STEPS: every command, response and value (PAN masked, keys shown as KCV)"));
			steps.Add(new(Kind.Heading, $"{TerminalEngine.TypeName(req.Type)}  ·  {o.Result}{(o.ResponseCode.Length > 0 ? "  ·  RC " + o.ResponseCode : "")}"));
			steps.Add(new(o.Approved ? Kind.Pass : Kind.Fail, o.Reason));

			steps.Add(new(Kind.Section, "0. TERMINAL DATA"));
			steps.Add(new(Kind.Value, $"Transaction type 9C        {TerminalEngine.TypeCode(req.Type)} ({TerminalEngine.TypeName(req.Type)})"));
			steps.Add(new(Kind.Value, $"Amount authorised 9F02    {o.Options.Amount}  ({TerminalEngine.Money(TerminalEngine.NeedsAmount(req.Type) ? o.Total : 0, req.Currency)})"));
			if (o.Options.Terminal.TryGetValue("9F03", out var other)) steps.Add(new(Kind.Value, $"Amount other 9F03         {other}"));
			steps.Add(new(Kind.Value, $"Terminal country 9F1A     {req.Country}"));
			steps.Add(new(Kind.Value, $"Currency 5F2A             {TransactionReport.CurrencyText(req.Currency)}"));
			steps.Add(new(Kind.Value, $"Terminal ID 9F1C          {req.TerminalId}"));
			steps.Add(new(Kind.Value, $"Card entry                {o.Entry}"));
			if (o.Options.ContactlessCvmLimit is { Length: > 0 } lim) steps.Add(new(Kind.Value, $"Contactless CVM limit     {lim}"));
			steps.Add(new(Kind.Value, $"Floor limit               {o.Options.FloorLimit}"));
			steps.Add(new(Kind.Value, $"TAC denial / online / default   {o.Options.TacDenial} / {o.Options.TacOnline} / {o.Options.TacDefault}"));
			foreach (var (k, v) in o.Options.Terminal.Where(kv => kv.Key is not ("9C" or "9F03")).OrderBy(kv => kv.Key))
				steps.Add(new(Kind.Value, $"{k,-25} {v}"));
			if (r != null && r.Un.Length > 0) steps.Add(new(Kind.Value, $"Unpredictable number 9F37 {r.Un}"));
			steps.Add(new(Kind.Value, "Issuer keys               " + (o.KeyProfile.Length > 0 ? o.KeyProfile : o.Txn?.NoIssuerKeys == true ? "none (host unavailable)" : "—")));
			if (o.HostPin.Length > 0) steps.Add(new(Kind.Value, $"Online PIN at the host    {o.HostPin}"));
			if (o.Wallet is { } w) steps.Add(new(Kind.Value, $"Form factor               {w.Device}{(w.Evidence.Length > 0 ? "  (" + w.Evidence + ")" : "")}"));

			if (r == null)
			{
				if (req.Original is { } orig)
				{
					HostMessages(steps, o, 1);
					steps.Add(new(Kind.Section, "2. HOST DECISION"));
					steps.Add(new(Kind.Value, $"Original transaction      {TerminalEngine.TypeName(orig.Request.Type)} {TerminalEngine.Money(orig.Total, orig.Request.Currency)} at {orig.When:HH:mm:ss}, auth code {orig.AuthCode}"));
					steps.Add(new(Kind.Value, $"Card                      {orig.MaskedPan}"));
					steps.Add(new(o.Approved ? Kind.Pass : Kind.Fail, $"{o.Result}: {o.Reason}"));
				}
				return steps;
			}

			// Card detection: ATR and anything before the first section.
			int first = r.Sections.Count > 0 ? r.Sections[0].Start - 2 : r.Trace.Count;
			int n = 1;
			if (first > 0)
			{
				steps.Add(new(Kind.Section, $"{n++}. CARD DETECTED"));
				foreach (var l in r.Trace.Take(first)) if (l.Length > 0) steps.Add(new(LineKind(l), mask(l)));
			}
			var shown = new HashSet<StageResult>();
			bool hostShown = false;
			foreach (var (title, _) in r.Sections)
			{
				// The host messages go where the terminal goes online: before the
				// cryptogram is validated (or the terminal finds it cannot go online).
				if (!hostShown && (title.Contains("CRYPTOGRAM VALIDATION") || title.Contains("UNABLE TO GO ONLINE") || title.StartsWith("ISSUER AUTHENTICATION")))
				{ HostMessages(steps, o, n++); hostShown = true; }
				steps.Add(new(Kind.Section, $"{n++}. {title}"));
				foreach (var st in r.Stages.Where(s => s.Section == title))
				{
					shown.Add(st);
					steps.Add(new(StageKind(st.Status), $"{st.Name}: {mask(st.Summary)}"));
				}
				foreach (var l in r.SectionLines(title)) if (l.Length > 0 && !l.StartsWith("────")) steps.Add(new(LineKind(l), mask(l)));
			}
			var rest = r.Stages.Where(s => !shown.Contains(s)).ToList();
			if (rest.Count > 0)
			{
				steps.Add(new(Kind.Section, $"{n++}. RESULTS OF THE OTHER STEPS"));
				foreach (var st in rest) steps.Add(new(StageKind(st.Status), $"{st.Name}: {mask(st.Summary)}"));
			}
			if (!hostShown) HostMessages(steps, o, n++);
			var t = o.Txn!;
			steps.Add(new(Kind.Section, $"{n}. OUTCOME"));
			if (t.Cid1.Length > 0) steps.Add(new(Kind.Value, $"1st cryptogram            CID {t.Cid1}  AC {t.Arqc}  ATC {t.Atc}  IAD {t.Iad1}"));
			if (t.Cid2.Length > 0) steps.Add(new(Kind.Value, $"2nd cryptogram            CID {t.Cid2}  AC {t.Tc}  IAD {t.Iad2}"));
			if (t.Method.Length > 0) steps.Add(new(Kind.Value, $"Cryptogram method         {t.Method}"));
			steps.Add(new(Kind.Value, $"TVR 95                    {r.Tvr}"));
			steps.Add(new(Kind.Value, $"CVM                       {o.Cvm}"));
			foreach (var s in t.Summary) steps.Add(new(Kind.Info, mask(s)));
			steps.Add(new(o.Approved ? Kind.Pass : Kind.Fail, $"{o.Result}{(o.ResponseCode.Length > 0 ? " (RC " + o.ResponseCode + ")" : "")}{(o.AuthCode.Length > 0 ? ", auth code " + o.AuthCode : "")}: {o.Reason}"));
			return steps;
		}

		// ISO 8583 request and response: MTI, bitmap, the bits set and every data element.
		private static void HostMessages(List<Step> steps, TerminalOutcome o, int n)
		{
			steps.Add(new(Kind.Section, $"{n}. HOST MESSAGES (ISO 8583, test host in the app)"));
			if (o.Issuer is { } d)
			{
				steps.Add(new(Kind.Heading, $"ISSUER CHECKS  ·  {(d.Bin != null ? "card range " + d.Bin.Bin : "")}  ·  RC {d.Rc} {Iso8583.ResponseText(d.Rc)}"));
				foreach (var (ok, check, detail) in d.Checks) steps.Add(new(ok ? Kind.Pass : Kind.Fail, $"{check,-20} {detail}"));
				if (d.Card is { } c) steps.Add(new(Kind.Value, $"Account after: balance {TerminalEngine.Money(c.Balance, c.Currency)}, held {TerminalEngine.Money(c.Held, c.Currency)}, PIN tries {c.PinTries}"));
			}
			else if (o.Txn != null && o.Request.Original == null)
				steps.Add(new(Kind.Info, "No issuer set-up for this card's BIN: the test host checks only the cryptogram (Settings > Issuer Setup adds card records, PIN, balance and limits)."));
			if (o.Messages.Count == 0) { steps.Add(new(Kind.Info, o.HostNote.Length > 0 ? o.HostNote : "No host message.")); return; }
			foreach (var m in o.Messages)
			{
				bool first = true;
				foreach (var line in Iso8583.Lines(m))
				{
					if (first) { steps.Add(new(Kind.Heading, line)); first = false; continue; }
					var k = line.StartsWith("  DE 039") ? (line.Contains(" 00 ") || line.Contains(" 00   (") ? Kind.Pass : Kind.Fail)
						: line.StartsWith("            ") ? Kind.Line : Kind.Value;
					steps.Add(new(k, line));
				}
			}
		}

		private static Kind StageKind(StageStatus s) => s switch { StageStatus.Pass => Kind.Pass, StageStatus.Fail => Kind.Fail, StageStatus.Warn => Kind.Warn, _ => Kind.Info };
		private static Kind LineKind(string l) => l.TrimStart().StartsWith("!") || l.Contains("FAILED") || l.Contains("MISMATCH") ? Kind.Warn : Kind.Line;

		private static readonly Regex KeyLine = new(@"\b(IMK|MK-AC|MK|SK-AC|SK|UDK|KMC|CVK|PVK|session key|master key)\b", RegexOptions.IgnoreCase);
		private static readonly Regex Hex32 = new(@"\b([0-9A-Fa-f]{48}|[0-9A-Fa-f]{32})\b");

		// PAN (BCD and ASCII forms) masked 8 + 4; key values, on a line that
		// names a key, replaced with their length and KCV; the typed issuer
		// keys replaced wherever they appear.
		public static Func<string, string> Masker(TerminalOutcome o)
		{
			string? pan = o.Txn?.Read.Image?.PanDigits;
			var keys = new[] { o.Keys.ImkAc, o.Keys.ImkSmi, o.Keys.ImkSmc, o.Request.TestImkAc }.Where(k => k.Length is 32 or 48).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			string masked = pan is { Length: >= 12 } ? Sensitive.Pan(pan) : "";
			string panAsciiHex = pan is { Length: >= 12 } ? HexUtil.Hex(System.Text.Encoding.ASCII.GetBytes(pan)) : "";
			string maskedAsciiHex = masked.Length > 0 ? HexUtil.Hex(System.Text.Encoding.ASCII.GetBytes(masked)) : "";
			return line =>
			{
				if (string.IsNullOrEmpty(line)) return line;
				string s = line;
				foreach (var k in keys) s = Regex.Replace(s, Regex.Escape(k), Key(k), RegexOptions.IgnoreCase);
				if (KeyLine.IsMatch(s)) s = Hex32.Replace(s, m => Key(m.Value));
				// Key derivation input (Y1 / Y2) is built from the PAN digits: hidden.
				if (s.Contains("PAN||PSN") || s.Contains(" Y1 ")) s = Regex.Replace(s, @"\b[0-9A-Fa-f]{16}\b", "•••••••••••••••• (from PAN)");
				if (pan is { Length: >= 12 })
				{
					s = Regex.Replace(s, Regex.Escape(pan), masked, RegexOptions.IgnoreCase);
					s = Regex.Replace(s, Regex.Escape(panAsciiHex), maskedAsciiHex, RegexOptions.IgnoreCase);
				}
				return s;
			};
		}

		private static string Key(string hex)
		{
			string kcv;
			try { kcv = EmvCrypto.Kcv(hex); } catch { kcv = "—"; }
			return Sensitive.Key(hex.Length / 2, kcv);
		}

		// Writes the steps into a rich text box: sections as headings, verdicts
		// coloured, commands and values in a monospaced font.
		public static void Render(RichTextBox box, IReadOnlyList<Step> steps)
		{
			box.SuspendLayout();
			box.Clear();
			var mono = UiFonts.Get("Consolas", 9f);
			var bold = UiFonts.Get("Segoe UI", 10f, FontStyle.Bold);
			var body = UiFonts.Get("Segoe UI", 9f);
			void Add(string text, Font f, Color c, Color? back = null)
			{
				box.SelectionStart = box.TextLength; box.SelectionLength = 0;
				box.SelectionFont = f; box.SelectionColor = c; box.SelectionBackColor = back ?? box.BackColor;
				box.AppendText(text);
			}
			foreach (var s in steps)
			{
				switch (s.Kind)
				{
					case Kind.Heading: Add(s.Text + "\n", UiFonts.Get("Segoe UI", 11f, FontStyle.Bold), Color.FromArgb(25, 30, 38)); break;
					case Kind.Section: Add("\n" + s.Text + "\n", bold, Theme.Bar(Theme.Status.Info)); break;
					case Kind.Pass: Add("  ✔  " + s.Text + "\n", body, Theme.Bar(Theme.Status.Pass), Theme.Bg(Theme.Status.Pass)); break;
					case Kind.Fail: Add("  ✘  " + s.Text + "\n", body, Theme.Bar(Theme.Status.Fail), Theme.Bg(Theme.Status.Fail)); break;
					case Kind.Warn: Add("  !  " + s.Text + "\n", mono, Theme.Bar(Theme.Status.Warn)); break;
					case Kind.Info: Add("  ·  " + s.Text + "\n", body, Color.FromArgb(95, 102, 114)); break;
					case Kind.Value: Add("     " + s.Text + "\n", mono, Color.FromArgb(25, 30, 38)); break;
					default: Add("     " + s.Text + "\n", mono, Color.FromArgb(95, 102, 114)); break;
				}
			}
			box.SelectionStart = 0; box.ScrollToCaret();
			box.ResumeLayout();
		}

		public static string Text(IReadOnlyList<Step> steps) => string.Join(Environment.NewLine, steps.Select(s => s.Text));
	}
}
