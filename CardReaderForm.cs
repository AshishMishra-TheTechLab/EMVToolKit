using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace TLV_Parser
{
	public partial class CardReaderForm : UserControl
	{
		private readonly EmvTlvParser _parser = new EmvTlvParser();
		private CardReadResult? _last;

		// Tests: a scripted card instead of a PC/SC reader.
		public Func<string, ICardTransport>? ConnectOverride { get; set; }
		public Func<IReadOnlyList<string>>? ListOverride { get; set; }

		public event Action<string>? SendToParser;
		private LiveTransactionResult? _lastTxn;

		public CardReadResult? LastRead => _last;
		public string VerdictText => lblVerdict.Text;

		public CardReaderForm()
		{
			InitializeComponent();
			btnRefresh.Click += (s, e) => RefreshReaders();
			btnRead.Click += (s, e) => ReadCard();
			btnClear.Click += (s, e) => Clear();
			btnTransaction.Click += (s, e) => RunTransaction();
			btnToParser.Click += (s, e) => { if (_last != null) SendToParser?.Invoke(_last.Perso); };
			btnReport.Click += (s, e) => SaveReport();
			lblSavedPath.LinkClicked += (s, e) => OpenSavedPath(e);
			lvStages.SelectedIndexChanged += (s, e) => StageSelected();
			this.Load += (s, e) => RefreshReaders();
		}

		public void RefreshReaders()
		{
			string? keep = cboReader.SelectedItem as string;
			cboReader.Items.Clear();
			try
			{
				var readers = ListOverride?.Invoke() ?? Pcsc.ListReaders();
				foreach (var r in readers) cboReader.Items.Add(r);
				lblStatus.Text = readers.Count == 0 ? "No reader found. Plug one in and press Refresh." : $"{readers.Count} reader(s) found.";
			}
			catch (Exception ex) { lblStatus.Text = ex.Message; }
			if (cboReader.Items.Count > 0)
				cboReader.SelectedIndex = keep != null && cboReader.Items.Contains(keep) ? cboReader.Items.IndexOf(keep) : 0;
		}

		// The reader to use: the one chosen, else the first one that has a card
		// in it, else the first reader listed. Refreshes the list if it is empty.
		private string? PickReader()
		{
			if (cboReader.SelectedItem is string chosen) return chosen;
			if (ConnectOverride != null) return cboReader.Items.Count > 0 ? cboReader.Items[0] as string : null;
			if (cboReader.Items.Count == 0) RefreshReaders();
			if (cboReader.Items.Count == 0) { lblStatus.Text = "No reader found. Plug one in and press Refresh."; return null; }
			foreach (string name in cboReader.Items)
			{
				try { using var probe = Pcsc.Connect(name); cboReader.SelectedItem = name; lblStatus.Text = $"Using {name} (card present)."; return name; }
				catch (PcscException) { }
			}
			cboReader.SelectedIndex = 0;
			return cboReader.Items[0] as string;
		}

		// CA keys come from the shared dictionary (RID + index 8F), as on the Certification tab.
		public CaKeyStore KeyStore { get; set; } = CaKeyStore.Current;

		public ReadOptions Options()
		{
			var o = new ReadOptions
			{
				Interface = _interfaceIndex switch { 1 => ReadInterface.Contact, 2 => ReadInterface.Contactless, _ => ReadInterface.Auto },
				Amount = Pad(txtAmount.Text, 12), Country = Pad(txtCountry.Text, 4), Currency = Pad(txtCurrency.Text, 4),
				PreferredAid = SelectedAid,
				CaLookup = (rid, index) => KeyStore.Find(rid, index)?.Key
			};
			foreach (var line in txtTerminal.Text.Split('\n'))
			{
				int eq = line.IndexOf('=');
				if (eq <= 0) continue;
				string key = line.Substring(0, eq).Trim().ToUpperInvariant(), value = Hex(line.Substring(eq + 1));
				switch (key)
				{
					case "FLOOR": if (value.Length == 12) o.FloorLimit = value; break;
					case "TAC_DENIAL": if (value.Length == 10) o.TacDenial = value; break;
					case "TAC_ONLINE": if (value.Length == 10) o.TacOnline = value; break;
					case "TAC_DEFAULT": if (value.Length == 10) o.TacDefault = value; break;
					default:
						string tag = Hex(key);
						if (tag.Length >= 2 && tag == key && value.Length % 2 == 0) o.Terminal[tag] = value;
						break;
				}
			}
			return o;
		}

		// The AID chosen in the Application dropdown, or null for the first listed.
		public string? SelectedAid => cboAid.SelectedItem is string s && s != AutoAid ? s.Split(' ')[0] : null;

		public void SelectAid(string aid)
		{
			for (int i = 0; i < cboAid.Items.Count; i++)
				if (cboAid.Items[i] is string s && s.StartsWith(aid, StringComparison.OrdinalIgnoreCase)) { cboAid.SelectedIndex = i; return; }
		}

		public void SetIssuerKeys(string imkAc, string imkSmi, string imkSmc)
		{
			txtImkAc.Text = imkAc; txtImkSmi.Text = imkSmi; txtImkSmc.Text = imkSmc;
		}

		public LiveTransactionOptions TransactionOptions() => new LiveTransactionOptions
		{
			ImkAc = Hex(txtImkAc.Text), ImkSmi = Hex(txtImkSmi.Text), ImkSmc = Hex(txtImkSmc.Text),
			Arpc = (ArpcChoice)Math.Max(0, cboArpc.SelectedIndex),
			Script = (ScriptChoice)Math.Max(0, cboScript.SelectedIndex),
			Csu = Hex(txtCsu.Text).Length == 8 ? Hex(txtCsu.Text) : "08800000",
			OfflinePin = new string(txtPin.Text.Where(char.IsDigit).ToArray()),
			FirstAc = (FirstAcChoice)Math.Max(0, cboFirstAc.SelectedIndex),
			ScriptTiming = (ScriptTiming)Math.Max(0, cboScriptTiming.SelectedIndex)
		};

		// Tests and the harness: the transaction choices without the dropdowns.
		public void SetTransactionChoices(string offlinePin, FirstAcChoice firstAc, ScriptTiming timing)
		{
			txtPin.Text = offlinePin; cboFirstAc.SelectedIndex = (int)firstAc; cboScriptTiming.SelectedIndex = (int)timing;
		}

		private static string Hex(string s) => new string(s.Trim().Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();

		// Keeps the Application dropdown in step with what the card listed.
		private void ShowAids(CardReadResult r)
		{
			string? keep = SelectedAid;
			cboAid.Items.Clear();
			cboAid.Items.Add(AutoAid);
			foreach (var aid in r.Aids)
				cboAid.Items.Add(r.AidLabels.TryGetValue(aid, out var label) && label.Length > 0 ? $"{aid}  ({label})" : aid);
			cboAid.SelectedIndex = 0;
			if (keep != null) SelectAid(keep);
		}

		public LiveTransactionResult? RunTransaction()
		{
			string? reader = PickReader();
			if (reader == null && ConnectOverride == null) return null;
			var keys = TransactionOptions();
			if (keys.ImkAc.Length is not (32 or 48)) { lblStatus.Text = "IMK-AC must be 32 or 48 hex characters."; return null; }
			if (ConnectOverride == null)
			{
				string what = keys.Script == ScriptChoice.None ? "The ATC will move on." : "The ATC will move on and the script will change the card's counters.";
				if (MessageBox.Show($"This runs a real transaction on the card in {reader}: GENERATE AC, issuer authentication, GENERATE AC.\n{what}\n\nContinue?",
					"Run Transaction", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return null;
			}

			Cursor = Cursors.WaitCursor;
			LiveTransactionResult? result = null;
			CardReadResult? read = null;
			try
			{
				using var card = ConnectOverride != null ? ConnectOverride(reader ?? "") : Pcsc.Connect(reader!);
				result = LiveTransaction.Run(card, Options(), keys, _parser.Catalog);
				read = result.Read;
				lblStatus.Text = result.ArqcVerified
					? (result.TcVerified ? "Transaction complete: ARQC and TC verified." : "ARQC verified; see the result for the second GENERATE AC.")
					: "Transaction ran, but the cryptogram did not verify with this IMK-AC.";
			}
			catch (CardReadException ex)
			{
				read = ex.Partial;
				read.Warnings.Add(ex.Message);
				lblStatus.Text = "Transaction stopped: " + ex.Message;
			}
			catch (PcscException ex) { ReaderError(ex, reader); return null; }
			catch (Exception ex)
			{
				lblStatus.Text = ex.Message;
				txtTrace.Text = ex.Message;
				return null;
			}
			finally { Cursor = Cursors.Default; }

			_lastTxn = result;
			Show(read!, result);
			return result;
		}

		private static string Pad(string s, int len)
		{
			s = new string(s.Trim().Where(Uri.IsHexDigit).ToArray());
			return s.Length >= len ? s.Substring(s.Length - len) : s.PadLeft(len, '0');
		}

		public CardReadResult? ReadCard()
		{
			string? reader = PickReader();
			if (reader == null && ConnectOverride == null) return null;
			Cursor = Cursors.WaitCursor;
			CardReadResult? result = null;
			try
			{
				using var card = ConnectOverride != null ? ConnectOverride(reader ?? "") : Pcsc.Connect(reader!);
				result = EmvCardReader.Read(card, Options(), _parser.Catalog);
				lblStatus.Text = $"Read {result.Interface}: {result.Aids.Count} application(s), {result.Records.Count} record(s)" +
								 (result.Warnings.Count > 0 ? $", {result.Warnings.Count} warning(s)" : "") + ".";
			}
			catch (CardReadException ex)
			{
				result = ex.Partial;
				result.Warnings.Add(ex.Message);
				lblStatus.Text = "Read stopped: " + ex.Message;
			}
			catch (PcscException ex) { ReaderError(ex, reader); return null; }
			catch (Exception ex)
			{
				lblStatus.Text = ex.Message;
				txtTrace.Text = ex.Message;
				return null;
			}
			finally { Cursor = Cursors.Default; }

			Show(result);
			return result;
		}

		// Renders a result (from a reader or a test) into the two panes.
		public void Show(CardReadResult r, LiveTransactionResult? txn = null)
		{
			_last = r;
			ShowAids(r);
			var trace = new StringBuilder();
			foreach (var line in r.Trace) trace.AppendLine(line);
			if (r.Warnings.Count > 0)
			{
				trace.AppendLine();
				foreach (var w in r.Warnings) trace.AppendLine("! " + w);
			}
			if (txn != null)
			{
				// The transaction summary closes the trace; the parsed records are on the Parser tab.
				trace.AppendLine();
				trace.AppendLine("──── TRANSACTION SUMMARY ────");
				foreach (var line in txn.Summary) trace.AppendLine("  " + line);
				trace.AppendLine($"  Result: ARQC {(txn.ArqcVerified ? "verified" : "NOT verified")}" +
								 (txn.Cid2.Length > 0 ? $", second AC {LiveTransaction.CidName(txn.Cid2)} {(txn.TcVerified ? "verified" : "NOT verified")}" : "") +
								 (txn.ScriptSent ? $", script {(txn.ScriptAccepted ? "accepted" : "rejected")}" : ""));
			}
			txtTrace.Text = trace.ToString();
			RenderStages(r, txn);

			bool haveImage = r.Perso.Length > "XEMV".Length;
			cardFace.Show(r.Image);
			btnToParser.Enabled = haveImage;
			btnReport.Enabled = true;
		}

		// "Saved → folder (click to open)", the same link the CA tab shows.
		public string SavedPathText => lblSavedPath.Text;
		private void ShowSavedPath(string folder)
		{
			if (folder.Length == 0) { lblSavedPath.Text = ""; lblSavedPath.Links.Clear(); return; }
			lblSavedPath.Text = $"Saved → {folder}  (click to open)";
			lblSavedPath.Links.Clear();
			lblSavedPath.Links.Add(new LinkLabel.Link(lblSavedPath.Text.IndexOf(folder, StringComparison.Ordinal), folder.Length, folder));
		}

		private void OpenSavedPath(LinkLabelLinkClickedEventArgs e)
		{
			if (e.Link?.LinkData is not string path || !Directory.Exists(path)) return;
			try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true }); }
			catch { /* non-fatal */ }
		}

		// ── Word report ──────────────────────────────────────────────────
		// PAN_DD_MM_YYYY_HH_MM_SS_Verdict.docx
		public string ReportFileName => $"{TransactionReport.MaskPan(_last?.Image?.PanDigits) ?? "card"}_{DateTime.Now:dd_MM_yyyy_HH_mm_ss}_{(_last != null ? TransactionReport.Verdict(_last) : "READ")}.docx";

		private void SaveReport()
		{
			if (_last == null) { lblStatus.Text = "Read a card or run a transaction first."; return; }
			using var dlg = new SaveFileDialog { Filter = "Word document (*.docx)|*.docx", FileName = ReportFileName, Title = "Save transaction report" };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			try { SaveReportTo(dlg.FileName); }
			catch (Exception ex) { MessageBox.Show(ex.Message, "Report", MessageBoxButtons.OK, MessageBoxIcon.Error); }
		}

		// Writes the report and shows the folder as a link. Tests call this directly.
		public void SaveReportTo(string path)
		{
			if (_last == null) return;
			File.WriteAllBytes(path, TransactionReport.Build(_last, _lastTxn, lblVerdict.Text, Options(), _lastTxn != null ? TransactionOptions() : null));
			lblStatus.Text = "Report saved: " + Path.GetFileName(path);
			ShowSavedPath(Path.GetDirectoryName(path) ?? "");
		}

		// The reader could not give us a card: say so in a dialog, the banner
		// and the status line, and leave the previous results untouched.
		public string? LastReaderError { get; private set; }
		private void ReaderError(PcscException ex, string? reader)
		{
			string what = ex.Message;
			string text = $"{what}\n\nReader: {reader ?? "(none)"}";
			LastReaderError = what;
			lblStatus.Text = what;
			lblVerdict.Text = "NO CARD — " + what.TrimEnd('.');
			lblVerdict.ForeColor = StatusColor(StageStatus.Fail);
			lblVerdict.BackColor = StatusBack(StageStatus.Fail);
			if (ConnectOverride == null)
				MessageBox.Show(text, "Card reader", MessageBoxButtons.OK, MessageBoxIcon.Error);
		}

		// ── Stage list and verdict banner ────────────────────────────────
		private void RenderStages(CardReadResult r, LiveTransactionResult? txn)
		{
			lvStages.BeginUpdate();
			lvStages.Items.Clear();
			foreach (var s in r.Stages)
			{
				var item = new ListViewItem(new[] { s.Name, StatusText(s.Status), s.Summary }) { Tag = s, UseItemStyleForSubItems = false };
				item.SubItems[1].ForeColor = StatusColor(s.Status);
				item.SubItems[1].Font = new Font(lvStages.Font, FontStyle.Bold);
				if (s.Status is StageStatus.Fail or StageStatus.Pass && s.Name.Contains("GENERATE AC"))
					item.BackColor = StatusBack(s.Status);   // the two GENERATE AC rows and any failure stand out
				lvStages.Items.Add(item);
			}
			lvStages.EndUpdate();

			var (text, status) = Verdict(r, txn);
			lblVerdict.Text = text;
			lblVerdict.ForeColor = StatusColor(status);
			lblVerdict.BackColor = StatusBack(status);
		}

		// One line that says what happened, coloured like the worst stage that matters.
		private static (string Text, StageStatus Status) Verdict(CardReadResult r, LiveTransactionResult? txn)
		{
			if (r.Aid.Length == 0) return ("READ FAILED — " + (r.Warnings.LastOrDefault() ?? "no application selected"), StageStatus.Fail);
			if (txn == null)
			{
				var failed = r.Stages.Where(s => s.Status == StageStatus.Fail).ToList();
				string oda = r.OdaVerified == true ? "certificates verified" : r.OdaVerified == false ? "certificate chain FAILED" : "certificates not checked";
				if (failed.Count > 0)
					return ($"CARD READ WITH ERRORS — {string.Join("; ", failed.Select(s => s.Name == "Cardholder data" ? s.Summary : s.Name + ": " + s.Summary))}", StageStatus.Fail);
				return ($"CARD READ — {r.Records.Count} records, {oda}", r.OdaVerified == false ? StageStatus.Fail : StageStatus.Info);
			}
			if (!txn.ArqcVerified)
				return (txn.Cid1.Length == 0 ? "TRANSACTION FAILED — first GENERATE AC refused" : txn.Cid1.StartsWith("0") ? "DECLINED OFFLINE — card returned AAC on the first GENERATE AC" : "TRANSACTION FAILED — cryptogram not verified with the IMK-AC", StageStatus.Fail);
			if (txn.Cid1.StartsWith("4"))
				return ("APPROVED OFFLINE — TC on the first GENERATE AC, verified by the host" + (txn.CdaRequested ? (txn.CdaVerified1 ? ", CDA passed" : ", CDA FAILED") : ""), txn.CdaRequested && !txn.CdaVerified1 ? StageStatus.Fail : StageStatus.Pass);
			bool tc = txn.Cid2.StartsWith("4") && txn.TcVerified;
			bool cdaOk = !txn.CdaRequested || (txn.CdaVerified1 && (txn.Cid2.Length == 0 || txn.CdaVerified2));
			bool scriptBad = txn.ScriptSent && !txn.ScriptAccepted;
			if (tc && cdaOk && !scriptBad)
				return ("TRANSACTION APPROVED — ARQC verified, ARPC accepted, TC verified" + (txn.CdaRequested ? ", CDA passed" : "") + (txn.ScriptSent ? ", script accepted" : ""), StageStatus.Pass);
			if (tc && cdaOk)
				return ("TRANSACTION APPROVED, SCRIPT REJECTED — ARQC and TC verified but the card refused the script MAC", StageStatus.Warn);
			if (txn.Cid2.Length == 0)
				return ("TRANSACTION INCOMPLETE — ARQC verified, second GENERATE AC refused", StageStatus.Fail);
			if (!txn.Cid2.StartsWith("4"))
				return ("DECLINED AFTER ISSUER AUTHENTICATION — ARQC verified but the card returned " + LiveTransaction.CidName(txn.Cid2) + " instead of a TC", StageStatus.Fail);
			return ("TRANSACTION FAILED — " + (!txn.TcVerified ? "TC not verified by the host" : "CDA FAILED"), StageStatus.Fail);
		}

		private static string StatusText(StageStatus s) => s switch
		{
			StageStatus.Pass => "PASS", StageStatus.Fail => "FAIL", StageStatus.Warn => "WARN", StageStatus.Info => "INFO", _ => "NOT RUN"
		};

		private static Color StatusColor(StageStatus s) => s switch
		{
			StageStatus.Pass => Color.FromArgb(20, 110, 50),
			StageStatus.Fail => Color.FromArgb(160, 30, 30),
			StageStatus.Warn => Color.FromArgb(130, 80, 0),
			StageStatus.Info => Color.FromArgb(14, 76, 146),
			_ => Color.FromArgb(91, 101, 119)
		};

		private static Color StatusBack(StageStatus s) => s switch
		{
			StageStatus.Pass => Color.FromArgb(209, 242, 220),
			StageStatus.Fail => Color.FromArgb(252, 215, 215),
			StageStatus.Warn => Color.FromArgb(255, 243, 205),
			StageStatus.Info => Color.FromArgb(226, 236, 250),
			_ => Color.FromArgb(232, 236, 242)
		};

		// Clicking a stage scrolls the APDU trace to its section.
		private void StageSelected()
		{
			if (lvStages.SelectedItems.Count == 0 || lvStages.SelectedItems[0].Tag is not StageResult s || s.Evidence.Count == 0) return;
			int at = txtTrace.Text.IndexOf(s.Evidence[0], StringComparison.Ordinal);
			if (at < 0) return;
			txtTrace.Select(at, 0);
			txtTrace.ScrollToCaret();
		}

		private void Clear()
		{
			_last = null;
			txtTrace.Clear();
			lvStages.Items.Clear();
			lblVerdict.Text = "No card read yet";
			lblVerdict.ForeColor = UiKit.TextSecondary;
			lblVerdict.BackColor = UiKit.DisabledBg;
			cboAid.Items.Clear();
			cboAid.Items.Add(AutoAid);
			cboAid.SelectedIndex = 0;
			cardFace.Show(null);
			btnToParser.Enabled = btnReport.Enabled = false;
			_lastTxn = null;
			lblStatus.Text = "";
			ShowSavedPath("");
		}
	}
}
