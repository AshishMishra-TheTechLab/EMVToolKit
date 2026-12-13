using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
		public Func<IReadOnlyList<CardApplication>, string?>? ApplicationSelectorOverride { get; set; }

		private LiveTransactionResult? _lastTxn;
		private readonly Dictionary<string, int> _lastAtcByPan = new();   // per tab instance: the ATC seen on each card this session   // ATC seen per card, so the next run can check it advanced

		public CardReadResult? LastRead => _last;
		public string VerdictText => _verdictText;

		public CardReaderForm()
		{
			InitializeComponent();
			btnRefresh.Click += (s, e) => RefreshReaders();
			btnRead.Click += (s, e) => ReadCard();
			btnClear.Click += (s, e) => Clear();
			btnTransaction.Click += (s, e) => RunTransaction();
			btnXemv.Click += (s, e) => SaveXemv();
			_tipsButtons.SetToolTip(btnXemv, "Save everything read from the card as XEMV data (every record by its DGI, the FCI, GPO and GET DATA objects).");
			FillKeyProfiles();
			cboKeyProfile.SelectedIndexChanged += (s, e) => { if (cboKeyProfile.SelectedItem is KeyProfile p) ApplyProfile(p); else { _profileCvk = ""; _profilePvk = ""; _profileCvcOffset = null; } };
			Action onKeys = () => { if (IsDisposed) return; if (IsHandleCreated) BeginInvoke(FillKeyProfiles); else FillKeyProfiles(); };
			KeyProfileStore.Changed += onKeys;
			Disposed += (s, e) => KeyProfileStore.Changed -= onKeys;
			btnReport.Click += (s, e) => SaveReport();
			lblSavedPath.LinkClicked += (s, e) => OpenSavedPath(e);
			lvStages.SelectedIndexChanged += (s, e) => StageSelected();
			lvChecks.SelectedIndexChanged += (s, e) => CheckSelected();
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
			LockInterfaceToReaders();
		}

		// A system with only contact readers can only do contact: the interface
		// is set to Contact and Auto / Contactless cannot be chosen. Likewise
		// for contactless-only. Readers whose name says nothing leave the choice open.
		public string InterfaceLock { get; private set; } = "";
		private void LockInterfaceToReaders()
		{
			var hints = cboReader.Items.Cast<string>().Select(EmvCardReader.ReaderHint).ToList();
			string lockTo = hints.Count > 0 && hints.All(h => h == "contact") ? "contact" : hints.Count > 0 && hints.All(h => h == "contactless") ? "contactless" : "";
			InterfaceLock = lockTo;
			var buttons = interfaceBar.Controls.OfType<Button>().ToList();   // Auto, Contact, Contactless
			for (int i = 0; i < buttons.Count; i++) buttons[i].Enabled = lockTo.Length == 0 || i == (lockTo == "contact" ? 1 : 2);
			if (lockTo == "contact" && _interfaceIndex != 1) selectInterface(1);
			if (lockTo == "contactless" && _interfaceIndex != 2) selectInterface(2);
		}
		public int InterfaceIndex => _interfaceIndex;
		public void SelectInterface(int index) => selectInterface(index);

		// The reader to use: the one chosen, else the first one that has a card
		// in it, else the first reader listed. Refreshes the list if it is empty.
		// Every reader is probed, the chosen one first; the first with a card in
		// it is used and shown in the dropdown. No card anywhere → error dialog.
		private string? PickReader()
		{
			if (ConnectOverride != null)
			{
				string wantKind = _interfaceIndex == 1 ? "contact" : _interfaceIndex == 2 ? "contactless" : "";
				var names = cboReader.Items.Cast<string>().ToList();
				if (wantKind.Length > 0)
					foreach (var n in names)
					{
						string? h = EmvCardReader.ReaderHint(n);
						if (h == wantKind) return n;
						if (h == null) { try { using var probe = ConnectOverride(n); if (EmvCardReader.AtrHint(probe.Atr) == wantKind) return n; } catch (PcscException) { } }
					}
				return cboReader.SelectedItem as string ?? (names.Count > 0 ? names[0] : null);
			}
			if (cboReader.Items.Count == 0) RefreshReaders();
			if (cboReader.Items.Count == 0)
			{
				lblStatus.Text = "No reader found. Plug one in and press Refresh.";
				AlertForm.Show(FindForm(), "Card reader", "No smart card reader is connected.", "Plug a reader in and press Refresh.");
				return null;
			}
			var order = cboReader.Items.Cast<string>().ToList();
			if (cboReader.SelectedItem is string chosen) { order.Remove(chosen); order.Insert(0, chosen); }
			// Contact or Contactless chosen: only a reader of that kind is used, by its
			// name when the name says, else by the ATR of the card found in it.
			string want = _interfaceIndex == 1 ? "contact" : _interfaceIndex == 2 ? "contactless" : "";
			var skipped = new List<string>();
			foreach (string name in order)
			{
				string? hint = EmvCardReader.ReaderHint(name);
				if (want.Length > 0 && hint != null && hint != want) { skipped.Add(name); continue; }
				try
				{
					using var probe = Pcsc.Connect(name);
					if (want.Length > 0 && hint == null && EmvCardReader.AtrHint(probe.Atr) != want) { skipped.Add(name); continue; }
					cboReader.SelectedItem = name; lblStatus.Text = $"Card found in {name}."; return name;
				}
				catch (PcscException) { }
			}
			ReaderError(new PcscException(0x8010000C), want.Length > 0 ? $"a {want} reader ({string.Join(", ", order.Except(skipped))}{(skipped.Count > 0 ? $"; not {want}: {string.Join(", ", skipped)}" : "")})" : $"any of {order.Count} reader(s): {string.Join(", ", order)}");
			return null;
		}

		// CA keys come from the shared dictionary (RID + index 8F), as on the Certification tab.
		public CaKeyStore KeyStore { get; set; } = CaKeyStore.Current;
		public TransactionPlan? PlanOverride { get; set; }   // tests and the harness: the plan without the dialog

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
			ConfigureApplicationSelection(o);
			return o;
		}

		private void ConfigureApplicationSelection(ReadOptions options)
		{
			string? chosen = options.PreferredAid;
			options.SelectApplication = applications =>
			{
				if (chosen != null && applications.Any(a => a.Aid.Equals(chosen, StringComparison.OrdinalIgnoreCase))) return chosen;
				chosen = ChooseApplication(applications);
				return chosen;
			};
		}

		private string? ChooseApplication(IReadOnlyList<CardApplication> applications)
		{
			if (ApplicationSelectorOverride != null) return ApplicationSelectorOverride(applications);

			string? selected = null;
			void Prompt()
			{
				if (IsDisposed) return;
				using var dialog = new ApplicationSelectionForm(applications);
				if (dialog.ShowDialog(FindForm()) == DialogResult.OK) selected = dialog.SelectedAid;
			}

			if (InvokeRequired) Invoke((Action)Prompt); else Prompt();
			return selected;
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
			Script = cboScript.SelectedIndex switch { 1 or 2 => ScriptChoice.PinUnblock, 3 or 4 => ScriptChoice.ApplicationUnblock, _ => ScriptChoice.None },
			ScriptTiming = cboScript.SelectedIndex is 2 or 4 ? ScriptTiming.BeforeFinalAc : ScriptTiming.AfterFinalAc,
			Oda = cboOda.SelectedIndex switch { 1 => OdaChoice.Auto, 2 => OdaChoice.DdaAndCda, 3 => OdaChoice.DdaOnly, 4 => OdaChoice.CdaOnly, _ => OdaChoice.None },
			PreviousAtc = _last?.Image?.PanDigits is { } pan && _lastAtcByPan.TryGetValue(pan, out var prevAtc) ? prevAtc : null,
			Csu = Hex(txtCsu.Text).Length == 8 ? Hex(txtCsu.Text) : "08800000",
			OfflinePin = new string(txtPin.Text.Where(char.IsDigit).ToArray()),
			FirstAc = (FirstAcChoice)Math.Max(0, cboFirstAc.SelectedIndex),
			Cvk = _profileCvk, ChipCvvOffset = _profileCvcOffset, Pvk = _profilePvk
		};
		private string _profileCvk = "", _profilePvk = "";       // CVK and CVC offset of the chosen key profile, for the CVV / CVC tests
		private int? _profileCvcOffset;

		// Tests and the harness: the transaction choices without the dropdowns.
		public void SetTransactionChoices(string offlinePin, FirstAcChoice firstAc, ScriptChoice script = ScriptChoice.None, ScriptTiming timing = ScriptTiming.AfterFinalAc, OdaChoice oda = OdaChoice.Auto)
		{
			txtPin.Text = offlinePin; cboFirstAc.SelectedIndex = (int)firstAc; cboOda.SelectedIndex = oda switch { OdaChoice.Auto => 1, OdaChoice.DdaAndCda => 2, OdaChoice.DdaOnly => 3, OdaChoice.CdaOnly => 4, _ => 0 };
			cboScript.SelectedIndex = script == ScriptChoice.None ? 0 : (script == ScriptChoice.PinUnblock ? 1 : 3) + (timing == ScriptTiming.BeforeFinalAc ? 1 : 0);
		}

		private static string Hex(string s) => new string(s.Trim().Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();

		// Keeps the Application dropdown in step with what the card listed.
		private void ShowAids(CardReadResult r)
		{
			cboAid.Items.Clear();
			cboAid.Items.Add(AutoAid);
			foreach (var aid in r.Aids)
				cboAid.Items.Add(r.AidLabels.TryGetValue(aid, out var label) && label.Length > 0 ? $"{aid}  ({label})" : aid);
			cboAid.SelectedIndex = 0;
			if (r.Aid.Length > 0) SelectAid(r.Aid);
		}

		private static string Pad(string s, int len)
		{
			s = new string(s.Trim().Where(Uri.IsHexDigit).ToArray());
			return s.Length >= len ? s.Substring(s.Length - len) : s.PadLeft(len, '0');
		}

		// ── Running work against the card ────────────────────────────────
		// With a scripted transport (tests, the render harness) the work runs
		// synchronously and the outcome is returned. With a real reader it runs
		// on a worker thread while a progress window lists each section as the
		// card goes through it; the outcome is shown when it finishes.
		public sealed class RunOutcome
		{
			public CardReadResult? Read; public LiveTransactionResult? Txn; public string? Status; public Exception? Error;
		}

		private bool _busy;
		private void SetBusy(bool busy)
		{
			_busy = busy;
			btnRead.Enabled = btnTransaction.Enabled = btnRefresh.Enabled = !busy;
			Cursor = busy ? Cursors.AppStarting : Cursors.Default;
		}

		// Runs the work on the card: once on the reader given, or, with the
		// interface on Auto and another reader present, a second time on the
		// other interface after the card is tapped or inserted there. Results
		// of two passes are merged. ConnectOverride (tests) runs synchronously.
		private RunOutcome? Execute(string title, string? reader, Func<ICardTransport, ReadInterface, Action<string>?, RunOutcome> work, Action<RunOutcome>? then = null, bool bothIfAuto = true)
		{
			ReadInterface chosen = _interfaceIndex switch { 1 => ReadInterface.Contact, 2 => ReadInterface.Contactless, _ => ReadInterface.Auto };
			var others = cboReader.Items.Cast<string>().Where(n => n != reader).ToList();
			bool wantBoth = bothIfAuto && chosen == ReadInterface.Auto && others.Count > 0;
			if (ConnectOverride != null)
			{
				RunOutcome o;
				try
				{
					ReadInterface first;
					using (var probe = ConnectOverride(reader ?? "")) first = InterfacePasses.PassInterface(chosen, probe.Name, probe.Atr);
					if (wantBoth && first == ReadInterface.Contactless)
					{
						// Contact always goes first: the chip reader is the other one here.
						RunOutcome oc; using (var c = ConnectOverride(others[0])) oc = work(c, ReadInterface.Contact, null);
						using var cl = ConnectOverride(reader ?? "");
						o = oc.Error != null ? oc : Merge(oc, Try(() => work(cl, ReadInterface.Contactless, null)), ReadInterface.Contactless);
					}
					else
					{
						using (var card = ConnectOverride(reader ?? "")) o = work(card, first, null);
						if (wantBoth && o.Error == null)
						{
							using var card2 = ConnectOverride(others[0]);
							o = Merge(o, Try(() => work(card2, InterfacePasses.Opposite(first), null)), InterfacePasses.Opposite(first));
						}
					}
				}
				catch (PcscException ex) { o = new RunOutcome { Error = ex }; }
				if (then != null) then(o); else Present(o, reader);
				return o;
			}
			if (_busy) return null;
			SetBusy(true);
			var progress = new TransactionProgressForm(title);
			progress.SetReader(reader ?? "", waiting: true);
			progress.Show(FindForm());
			Action<string> onSection = s => { try { if (!progress.Detached) BeginInvoke(() => { if (!progress.Detached) progress.Step(s); }); } catch { } };
			_onTrace = s => { try { if (!progress.Detached) BeginInvoke(() => { if (!progress.Detached) progress.Line(s); }); } catch { } };
			Task.Run(() =>
			{
				try
				{
					// The connection made to find the card is the one the pass uses:
					// reconnecting would drop a contactless card out of the field.
					var card = Pcsc.Connect(reader!);
					ReadInterface first = InterfacePasses.PassInterface(chosen, card.Name, card.Atr);
					if (wantBoth && first == ReadInterface.Contactless)
					{
						// Contact always goes first. The card was presented contactless:
						// ask for it in the chip reader, run there, then ask for the tap.
						card.Dispose();
						var contactCard = WaitForCard(others, ReadInterface.Contactless, onSection);
						if (contactCard != null)
						{
							var oc = Pass(contactCard, ReadInterface.Contact, work, onSection);
							if (oc.Error != null) return oc;
							return Merge(oc, SecondPass(new List<string> { reader! }.Concat(others.Where(n => n != contactCard.Name)).ToList(), ReadInterface.Contactless, work, onSection), ReadInterface.Contactless);
						}
						card = Pcsc.Connect(reader!);   // no chip reader answered: contactless only
					}
					var o = Pass(card, first, work, onSection);
					if (!wantBoth || o.Error != null) return o;
					return Merge(o, SecondPass(others, InterfacePasses.Opposite(first), work, onSection), InterfacePasses.Opposite(first));
				}
				catch (Exception ex) { return new RunOutcome { Error = ex }; }
			}).ContinueWith(t =>
			{
				try
				{
					BeginInvoke(() =>
					{
						SetBusy(false);
						if (then != null) { progress.Finish(); then(t.Result); return; }
						Present(t.Result, reader);
						if (!progress.Detached)
						{
							if (t.Result.Read != null) progress.MarkResults(t.Result.Read);
							progress.Done(ShortVerdict(t.Result.Read) ?? (_verdictText.Length > 0 ? _verdictText : lblStatus.Text), _verdictStatus);
						}
					});
				}
				catch { }
			});
			return null;
		}

		// The pass on the other interface: wait for the card there, run, and if
		// the card left the field mid-way ask for it again once.
		private static RunOutcome? SecondPass(List<string> readers, ReadInterface iface, Func<ICardTransport, ReadInterface, Action<string>?, RunOutcome> work, Action<string> onSection)
		{
			RunOutcome? o = null;
			for (int attempt = 1; attempt <= 2; attempt++)
			{
				var card = WaitForCard(readers, InterfacePasses.Opposite(iface), onSection, attempt == 2);
				if (card == null) { if (attempt == 2) onSection("PASS RESULT FAIL"); return o; }
				o = Pass(card, iface, work, onSection, announce: attempt == 1, close: false);
				if (o.Error is PcscException pe && IsCommunicationLoss(pe.Code) && attempt == 1) { onSection("PASS RETRY"); continue; }
				onSection("PASS RESULT " + PassVerdict(o));
				break;
			}
			return o;
		}

		private static RunOutcome Try(Func<RunOutcome> f) { try { return f(); } catch (Exception ex) { return new RunOutcome { Error = ex }; } }

		public static bool IsCommunicationLoss(uint code) => code is 0x8010002F or 0x80100069 or 0x80100066 or 0x80100067 or 0x8010000C or 0x80100068;

		// One pass over the card on one interface, announced to the progress
		// window as a branch and closed with that branch's own result. The
		// connection is closed here. A reader or card error becomes the outcome's
		// error, not an exception, so the other pass's results survive.
		private static RunOutcome Pass(ICardTransport card, ReadInterface iface, Func<ICardTransport, ReadInterface, Action<string>?, RunOutcome> work, Action<string> onSection, bool announce = true, bool close = true)
		{
			if (announce) onSection($"PASS {InterfacePasses.Label(iface)}");
			onSection($"READER {card.Name}");
			RunOutcome o;
			try { using (card) o = work(card, iface, onSection); }
			catch (Exception ex) { o = new RunOutcome { Error = ex }; }
			if (close) onSection("PASS RESULT " + PassVerdict(o));
			return o;
		}

		public static string PassVerdict(RunOutcome o)
		{
			if (o.Error != null || o.Read == null || o.Read.Aid.Length == 0 || o.Read.Stages.Count == 0) return "FAIL";
			if (o.Read.Stages.Any(s => s.Status == StageStatus.Fail) || o.Read.Checks.Any(c => c.Status == PvtStatus.Fail)) return "FAIL";
			if (o.Read.Stages.Any(s => s.Status == StageStatus.Warn) || o.Read.Checks.Any(c => c.Status == PvtStatus.Warn)) return "WARN";
			return "PASS";
		}

		// Asks for the card on the other interface and waits for it (up to 60 s),
		// returning the live connection so the pass runs on it without a reconnect.
		private static ICardTransport? WaitForCard(List<string> readers, ReadInterface current, Action<string> onSection, bool again = false)
		{
			string ask = current == ReadInterface.Contact ? "TAP THE CARD ON THE CONTACTLESS READER" : "INSERT THE CARD IN THE CHIP READER";
			onSection($"READER WAIT {string.Join(" or ", readers)}");
			onSection(again ? (current == ReadInterface.Contact ? "TAP THE CARD AGAIN AND HOLD IT STILL" : "INSERT THE CARD AGAIN AND LEAVE IT IN") : ask);
			var until = DateTime.UtcNow.AddSeconds(60);
			while (DateTime.UtcNow < until)
			{
				foreach (var name in readers)
				{
					try { return Pcsc.Connect(name); }
					catch (PcscException) { }
				}
				Thread.Sleep(300);
			}
			return null;
		}

		private static RunOutcome Merge(RunOutcome a, RunOutcome? b, ReadInterface second)
		{
			string label = InterfacePasses.Label(second);
			if (a.Read == null) return a;
			if (b == null || b.Error != null || b.Read == null)
			{
				// The other interface gave no result: no card presented in time, or
				// the card left the field. The first pass is kept, labelled by its
				// interface, and the other interface gets one stage saying what happened.
				var stub = new CardReadResult { Reader = a.Read.Reader, Interface = label.ToLowerInvariant(), Aid = a.Read.Aid };
				if (b == null)
				{
					stub.Stages.Add(new StageResult { Name = "Card presented", Status = StageStatus.Fail, Summary = "No card was presented on this interface within 60 seconds, so it was not tested; a run of both interfaces passes only when both pass." });
					stub.Warnings.Add("Pass skipped: no card presented within 60 seconds.");
				}
				else
				{
					string why = b.Error is PcscException pe ? $"PC/SC error 0x{pe.Code:X8}: {pe.Message}" : b.Error?.Message ?? "no result";
					stub.Stages.Add(new StageResult { Name = "Card communication", Status = StageStatus.Fail, Summary = $"The {label.ToLowerInvariant()} pass stopped: {why} The card must stay on the reader until every step has finished; present it again and keep it still." });
					stub.Warnings.Add($"Pass stopped: {why}");
				}
				var merged = InterfacePasses.Merge(a.Read, stub);
				if (a.Txn != null) a.Txn.Read = merged;
				return new RunOutcome { Read = merged, Txn = a.Txn, Status = a.Status };
			}
			var read = InterfacePasses.Merge(a.Read, b.Read);
			var txn = a.Txn != null && b.Txn != null ? InterfacePasses.Merge(a.Txn, b.Txn, read) : null;
			return new RunOutcome { Read = read, Txn = txn, Status = $"{a.Status} | {b.Status}".Replace("| .", "|") };
		}

		private Action<string>? _onTrace;   // set while a run is in progress: trace lines go to the progress window

		private void Present(RunOutcome o, string? reader)
		{
			if (o.Error is PcscException pex) { ReaderError(pex, reader); return; }
			if (o.Error != null) { lblStatus.Text = o.Error.Message; txtTrace.Text = o.Error.ToString(); SetVerdict("ERROR — " + o.Error.Message, StageStatus.Fail); return; }
			if (o.Read == null) return;
			if (o.Status != null) lblStatus.Text = o.Status;
			_lastTxn = o.Txn;
			if (o.Txn?.Atc is { Length: 4 } atcHex && o.Read.Image?.PanDigits is { } atcPan) _lastAtcByPan[atcPan] = Convert.ToInt32(atcHex, 16);
			Show(o.Read, o.Txn);
		}

		public CardReadResult? ReadCard()
		{
			string? reader = PickReader();
			if (reader == null && ConnectOverride == null) return null;
			var baseOpt = Options();
			baseOpt.FullRead = true;   // Read Card reads everything; transactions read only what they need
			var catalog = _parser.Catalog;
			var o = Execute("Reading the card", reader, (card, iface, onSection) =>
			{
				var oc = new RunOutcome();
				var opt = baseOpt.With(iface); opt.OnSection = onSection; opt.OnTrace = onSection == null ? null : _onTrace;
				try
				{
					oc.Read = EmvCardReader.Read(card, opt, catalog);
					oc.Status = $"Read {oc.Read.Interface}: {oc.Read.Aids.Count} application(s), {oc.Read.Records.Count} record(s)" + (oc.Read.Warnings.Count > 0 ? $", {oc.Read.Warnings.Count} warning(s)" : "") + ".";
				}
				catch (CardReadException ex) { oc.Read = ex.Partial; oc.Read.Warnings.Add(ex.Message); oc.Status = "Read stopped: " + ex.Message; }
				return oc;
			});
			return o?.Read;
		}

		public LiveTransactionResult? RunTransaction()
		{
			string? reader = PickReader();
			if (reader == null && ConnectOverride == null) return null;
			var bad = KeyFieldCheck.Problems(("IMK-AC", txtImkAc.Text), ("IMK-SMI", txtImkSmi.Text), ("IMK-SMC", txtImkSmc.Text));
			if (bad.Count > 0)
			{
				lblStatus.Text = "Fix the issuer keys first — " + string.Join("; ", bad);
				SetVerdict("KEYS INVALID — " + string.Join("; ", bad), StageStatus.Fail);
				return null;
			}
			var keys = TransactionOptions();
			bool imkOk = keys.ImkAc.Length is 32 or 48;
			if (ConnectOverride != null)
			{
				var plan = PlanOverride ?? new TransactionPlan();
				if (!imkOk) plan.Transaction = false;
				plan.ApplyTo(keys);
				return RunTransactionWith(reader, keys, plan.Transaction, plan.OfflineTests)?.Txn;
			}
			// Read the card first (nothing on it changes), so the selection box
			// asks for a PIN only when the CVM list wants one and offers a script
			// only when the card's state calls for one. Then run what was ticked.
			var readOpt = Options();
			Execute("Reading the card", reader, (card, iface, onSection) =>
			{
				var oc = new RunOutcome();
				var opt = readOpt.With(iface); opt.OnSection = onSection; opt.OnTrace = onSection == null ? null : _onTrace;
				try { oc.Read = EmvCardReader.Read(card, opt, _parser.Catalog); }
				catch (CardReadException ex) { oc.Read = ex.Partial; oc.Read.Warnings.Add(ex.Message); }
				return oc;
			}, look =>
			{
				if (look.Error != null) { Present(look, reader); return; }
				if (look.Read != null)
				{
					ShowAids(look.Read);
					SelectAid(look.Read.Aid);
				}
				if (AutoProfileFor(look.Read) is { } prof)
				{
					keys.ImkAc = prof.ImkAc; keys.ImkSmi = prof.ImkSmi.Length > 0 ? prof.ImkSmi : prof.ImkAc; keys.ImkSmc = prof.ImkSmc.Length > 0 ? prof.ImkSmc : prof.ImkAc;
					keys.Cvk = prof.Cvk; keys.ChipCvvOffset = prof.CvcOffset; keys.Pvk = prof.Pvk;
					imkOk = keys.ImkAc.Length is 32 or 48;
				}
				using var plan = new TransactionPlanForm(reader ?? "the reader", keys, cboOda.Text, cboScript.Text, PlanFacts.From(look.Read), imkOk);
				if (plan.ShowDialog(this) != DialogResult.OK) { if (look.Read != null) Show(look.Read); return; }
				plan.Plan.ApplyTo(keys);
				RunTransactionWith(reader, keys, plan.Plan.Transaction, plan.Plan.OfflineTests);
			}, bothIfAuto: false);
			return null;
		}

		private LiveTransactionOptions? _lastKeys;   // the options the last transaction actually ran with (after the plan), for the report
		// The run itself: a transaction, or offline data authentication alone
		// when the first GENERATE AC was left out of the plan.
		// The offline cryptography tests ticked in the selection box, each its own run and verdict.
		public RunOutcome? RunOfflineTests(string? reader, LiveTransactionOptions keys, IReadOnlyList<string> tests)
		{
			_lastKeys = keys;
			var baseOpt = Options();
			var catalog = _parser.Catalog;
			return Execute("Offline cryptography tests", reader, (card, iface, onSection) =>
			{
				var opt = baseOpt.With(iface); opt.OnSection = onSection; opt.OnTrace = onSection == null ? null : _onTrace;
				var read = OfflineTests.Run(card, opt, keys, catalog, tests, onSection);
				int passed = read.OfflineTests.Count(t => t.Status == StageStatus.Pass), failed = read.OfflineTests.Count(t => t.Status == StageStatus.Fail);
				return new RunOutcome { Read = read, Status = $"Offline tests: {passed} passed, {failed} failed, {read.OfflineTests.Count - passed - failed} not applicable or not verified." };
			});
		}

		// The transaction (or ODA alone), then on the same card the offline and
		// CVV tests ticked in the selection box, each with its own verdict.
		// Tests and the harness answer the PIN question without a dialog.
		public Func<bool, string?, string?>? PinPromptOverride { get; set; }

		// Called from the run's thread when the CVM list selects an offline PIN and
		// none was typed: the PIN dialog on the UI thread. The PIN is kept for the
		// other interface's pass only once the card accepts it (see PinAccepted),
		// so a mistyped PIN is asked again instead of spending a second PIN try.
		private string? AskForPin(bool enciphered, string? tries)
		{
			string? pin = null;
			if (PinPromptOverride != null) pin = PinPromptOverride(enciphered, tries);
			else if (ConnectOverride != null) return null;   // scripted runs never block on a dialog
			else
				Invoke(() =>
				{
					using var f = new PinPromptForm(PinPromptForm.Message(enciphered, tries));
					if (f.ShowDialog(FindForm()) == DialogResult.OK) pin = f.Pin;
				});
			return pin;
		}

		private RunOutcome? RunTransactionWith(string? reader, LiveTransactionOptions keys, bool transaction = true, IReadOnlyList<string>? tests = null)
		{
			_lastKeys = keys;
			var baseOpt = Options();
			var catalog = _parser.Catalog;
			bool withTests = tests is { Count: > 0 };
			return Execute((transaction ? "Running the transaction" : "Offline data authentication") + (withTests ? " and the tests" : ""), reader, (card, iface, onSection) =>
			{
				var oc = new RunOutcome();
				var opt = baseOpt.With(iface); opt.OnSection = onSection; opt.OnTrace = onSection == null ? null : _onTrace;
				if (keys.AskPin)
				{
					opt.AskPin = AskForPin;
					opt.PinAccepted = pin => keys.OfflinePin = pin;
				}
				try
				{
					oc.Txn = transaction ? LiveTransaction.Run(card, opt, keys, catalog) : LiveTransaction.RunOda(card, opt, catalog);
					oc.Txn.Read.Checks.RemoveAll(c => !transaction && c.Group.EndsWith("Dynamic"));
					oc.Read = oc.Txn.Read;
					oc.Status = !transaction ? "ODA run complete."
						: oc.Txn.ArqcVerified
						? (oc.Txn.TcVerified ? "Transaction complete: ARQC and TC verified." : "ARQC verified; see the result for the second GENERATE AC.")
						: "Transaction ran, but the cryptogram did not verify with this IMK-AC.";
					if (withTests)
					{
						OfflineTests.AppendTo(oc.Read, OfflineTests.Run(card, opt, keys, catalog, tests!, onSection));
						int passed = oc.Read.OfflineTests.Count(t => t.Status == StageStatus.Pass), failed = oc.Read.OfflineTests.Count(t => t.Status == StageStatus.Fail);
						oc.Status += $" Tests: {passed} passed, {failed} failed.";
					}
				}
				catch (CardReadException ex) { oc.Read = ex.Partial; oc.Read.Warnings.Add(ex.Message); oc.Status = (transaction ? "Transaction stopped: " : "ODA stopped: ") + ex.Message; }
				return oc;
			});
		}

		// Offline data authentication on its own (the plan with the first
		// GENERATE AC left out): certificates, DDA, CDA, no issuer keys needed.
		public LiveTransactionResult? RunOda()
		{
			string? reader = PickReader();
			if (reader == null && ConnectOverride == null) return null;
			var keys = TransactionOptions();
			var plan = new TransactionPlan { Transaction = false };
			plan.ApplyTo(keys);
			return RunTransactionWith(reader, keys, transaction: false)?.Txn;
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

			AutoProfileFor(r);
			bool haveImage = r.Perso.Length > "XEMV".Length;
			cardFace.Show(r.Image);
			btnXemv.Enabled = haveImage;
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

		// ── Key profiles ─────────────────────────────────────────────────
		private const string ManualKeys = "Keys typed below", AutoKeys = "Auto: profile matching the card's BIN";
		public KeyProfileStore KeyProfiles { get; set; } = KeyProfileStore.Current;
		public void FillKeyProfiles()
		{
			object? keep = cboKeyProfile.SelectedItem;
			cboKeyProfile.Items.Clear();
			cboKeyProfile.Items.Add(ManualKeys);
			cboKeyProfile.Items.Add(AutoKeys);
			foreach (var p in KeyProfiles.Profiles) cboKeyProfile.Items.Add(p);
			int at = keep is KeyProfile kp ? cboKeyProfile.Items.Cast<object>().ToList().FindIndex(o => o is KeyProfile q && q.Name == kp.Name) : keep as string == ManualKeys ? 0 : -1;
			cboKeyProfile.SelectedIndex = at >= 0 ? at : KeyProfiles.Profiles.Count > 0 ? 1 : 0;
		}

		public string KeyProfileChoice => cboKeyProfile.SelectedItem?.ToString() ?? "";
		public void SelectKeyProfile(string name)
		{
			for (int i = 0; i < cboKeyProfile.Items.Count; i++)
				if (cboKeyProfile.Items[i] is KeyProfile p ? p.Name == name : cboKeyProfile.Items[i] as string == name) { cboKeyProfile.SelectedIndex = i; return; }
		}

		private void ApplyProfile(KeyProfile p)
		{
			_profileCvk = p.Cvk; _profileCvcOffset = p.CvcOffset; _profilePvk = p.Pvk;
			if (p.ImkAc.Length == 0) return;
			txtImkAc.Text = p.ImkAc;
			txtImkSmi.Text = p.ImkSmi.Length > 0 ? p.ImkSmi : p.ImkAc;
			txtImkSmc.Text = p.ImkSmc.Length > 0 ? p.ImkSmc : p.ImkAc;
			lblStatus.Text = $"Issuer keys from the profile {p.Name}.";
		}

		// With "Auto", the profile whose BIN matches the card's PAN fills the keys.
		private KeyProfile? AutoProfileFor(CardReadResult? r)
		{
			if (cboKeyProfile.SelectedItem as string != AutoKeys || r?.Image?.PanDigits is not { } pan) return null;
			var p = KeyProfiles.ForPan(pan);
			if (p != null) ApplyProfile(p);
			return p;
		}

		// The full XEMV image when the card was read completely, else the AFL image.
		public static string XemvOf(CardReadResult r) => r.FullPerso.Length > "XEMV".Length ? r.FullPerso : r.Perso;

		private void SaveXemv()
		{
			if (_last == null) return;
			string pan = TransactionReport.MaskPan(_last.Image?.PanDigits) ?? "card";
			using var dlg = new SaveFileDialog { Filter = "XEMV data (*.txt)|*.txt|All files (*.*)|*.*", FileName = $"{pan}_{DateTime.Now:dd_MM_yyyy_HH_mm_ss}_XEMV", Title = "Save the card data as XEMV", AddExtension = true };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			try { SaveXemvTo(dlg.FileName); }
			catch (Exception ex) { AlertForm.Show(FindForm(), "Save XEMV", "The XEMV data could not be saved.", ex.Message); }
		}

		public void SaveXemvTo(string path)
		{
			if (_last == null) return;
			File.WriteAllText(path, XemvOf(_last));
			ShowSavedPath(Path.GetDirectoryName(path) ?? "");
		}

		private int _reportFormat = 1;   // 1 = .docx, 2 = .pdf: the last choice is offered first next time
		private void SaveReport()
		{
			if (_last == null) { lblStatus.Text = "Read a card or run a transaction first."; return; }
			// The user picks the format in the dialog: Word (.docx) or PDF (.pdf).
			using var dlg = new SaveFileDialog { Filter = "Word document (*.docx)|*.docx|PDF document (*.pdf)|*.pdf", FilterIndex = _reportFormat, FileName = Path.GetFileNameWithoutExtension(ReportFileName), Title = "Save transaction report", AddExtension = true };
			if (dlg.ShowDialog(this) != DialogResult.OK) return;
			_reportFormat = dlg.FilterIndex;
			try { SaveReportTo(dlg.FileName); }
			catch (Exception ex) { AlertForm.Show(FindForm(), "Report", "The report could not be saved.", ex.Message); }
		}

		// Writes the report and shows the folder as a link. Tests call this directly.
		public void SaveReportTo(string path)
		{
			if (_last == null) return;
			var keys = _lastTxn != null ? _lastKeys ?? TransactionOptions() : null;
			bool pdf = Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
			File.WriteAllBytes(path, pdf ? TransactionReport.BuildPdf(_last, _lastTxn, _verdictText, Options(), keys) : TransactionReport.Build(_last, _lastTxn, _verdictText, Options(), keys));
			lblStatus.Text = "";
			ShowSavedPath(Path.GetDirectoryName(path) ?? "");
		}

		// The reader could not give us a card: say so in a dialog, the banner
		// and the status line, and leave the previous results untouched.
		public string? LastReaderError { get; private set; }
		private void ReaderError(PcscException ex, string? reader)
		{
			string what = ex.Message;
			LastReaderError = what;
			lblStatus.Text = what;
			SetVerdict("NO CARD — " + what.TrimEnd('.'), StageStatus.Fail);
			if (ConnectOverride == null)
				AlertForm.Show(FindForm(), "Card reader", what, reader == null ? null : (reader.StartsWith("any of") || reader.StartsWith("a ") ? "Looked in " + reader + "." : "Reader: " + reader + "."));
		}

		// ── Stage list and verdict banner ────────────────────────────────
		private void RenderStages(CardReadResult r, LiveTransactionResult? txn)
		{
			lvStages.BeginUpdate();
			lvStages.Items.Clear();
			lvStages.Groups.Clear();
			lvStages.ShowGroups = true;
			foreach (var s in r.Stages)
			{
				var item = new ListViewItem(new[] { s.Name, StatusText(s.Status), s.Summary }) { Tag = s, ToolTipText = s.Summary };
				item.Group = GroupFor(lvStages, StageGroup(s.Name));
				lvStages.Items.Add(item);
			}
			lvStages.EndUpdate();
			RenderChecks(r);
			lblStageDetail.Text = _resultsView == 0 ? "Select a stage to read its full result; the APDU trace jumps to it." : ChecksSummary(r);

			var (text, status) = Verdict(r, txn);
			// A personalisation check that fails fails the card, as it would on a
			// validation tool; every failed check is named with its reason.
			var failedChecks = r.Checks.Where(c => c.Status == PvtStatus.Fail).ToList();
			if (failedChecks.Count > 0 && r.Aid.Length > 0)
			{
				string failures = $"{failedChecks.Count} validation check{(failedChecks.Count == 1 ? "" : "s")} FAILED: " + string.Join("; ", failedChecks.Select(c => $"{c.Id} ({Plain(c.Summary)})"));
				// A passing headline under a red banner reads as a contradiction; an already-failing one stays as it is.
				if (status != StageStatus.Fail)
				{
					int dash = text.IndexOf(" — ", StringComparison.Ordinal);
					string outcome = (dash > 0 ? text.Substring(0, dash) : text).ToLowerInvariant();
					text = $"VALIDATION FAILED — {outcome}; {failures}";
				}
				else text += $" — {failures}";
				status = StageStatus.Fail;
			}
			SetVerdict(text, status);
			FailureReasons = FailureList(r);
			if (failedChecks.Count > 0 && !r.Stages.Any(s => s.Status == StageStatus.Fail))
			{
				// Nothing wrong in the flow itself: show the checks, the first failed one selected.
				selectResultsView(1);
				int at = r.Checks.IndexOf(failedChecks[0]);
				if (at >= 0 && at < lvChecks.Items.Count) { lvChecks.Items[at].Selected = true; lvChecks.EnsureVisible(at); }
			}
			if (FailureReasons.Count > 0 && lvChecks.SelectedItems.Count == 0 && lvStages.SelectedItems.Count == 0)
			{
				lblStageDetail.Text = "Failed: " + string.Join("   •   ", FailureReasons.Take(4)) + (FailureReasons.Count > 4 ? $"   … and {FailureReasons.Count - 4} more (see the report)" : "");
				SetDetailStatus(StageStatus.Fail);
			}
		}

		// The progress window's last line: the outcome and the names of what failed,
		// without the reasons (the tree marks each failed step with its reason).
		public static string? ShortVerdict(CardReadResult? r)
		{
			if (r == null) return null;
			var failed = r.Stages.Where(s => s.Status == StageStatus.Fail).Select(s => s.Name.Split(" (")[0])
				.Concat(r.Checks.Where(c => c.Status == PvtStatus.Fail).Select(c => (c.Group.Contains(" · ") ? c.Group.Split(" · ")[0] + " · " : "") + c.Id)).ToList();
			if (failed.Count == 0) return null;
			string list = string.Join(", ", failed.Take(4)) + (failed.Count > 4 ? $" and {failed.Count - 4} more" : "");
			return $"FAILED — {failed.Count} problem{(failed.Count == 1 ? "" : "s")}: {list}. Failed steps are marked in red above.";
		}

		// Every failed stage and failed check with its reason, for the banner tooltip and the operator.
		public IReadOnlyList<string> FailureReasons { get; private set; } = Array.Empty<string>();
		public static List<string> FailureList(CardReadResult r)
		{
			var list = new List<string>();
			list.AddRange(r.Stages.Where(s => s.Status == StageStatus.Fail).Select(s => $"{s.Name}: {s.Summary}"));
			list.AddRange(r.Checks.Where(c => c.Status == PvtStatus.Fail).Select(c => $"{c.Id} — {c.Description}: {string.Join(" ", c.Lines.Where(l => l.StartsWith("✘")).Select(l => l.Substring(2)))}"));
			return list;
		}

		// The validation checks, grouped as the PVT report lists them.
		private int _resultsView;
		public int ResultsView => _resultsView;
		public bool TransactionFlowVisible => stageResultsWell.Visible && lvStages.Visible;
		public bool ValidationChecksVisible => checkResultsWell.Visible && lvChecks.Visible;
		public IReadOnlyList<PvtCheck> ShownChecks => lvChecks.Items.Cast<ListViewItem>().Select(i => (PvtCheck)i.Tag!).ToList();
		private void RenderChecks(CardReadResult r)
		{
			lvChecks.BeginUpdate();
			lvChecks.Items.Clear();
			lvChecks.Groups.Clear();
			lvChecks.ShowGroups = true;
			foreach (var c in r.Checks)
				lvChecks.Items.Add(new ListViewItem(new[] { c.Id, c.Group, CheckStatusText(c.Status), Plain(c.Summary) }) { Tag = c, ToolTipText = c.Description, Group = GroupFor(lvChecks, c.Group) });
			lvChecks.EndUpdate();
		}

		// The stage list reads as a tree: the interface (when two passes were
		// made), then the phase of the transaction the stage belongs to.
		public static string StageGroup(string stageName)
		{
			string iface = "", name = stageName;
			int dot = stageName.IndexOf(" · ", StringComparison.Ordinal);
			if (dot > 0) { iface = stageName.Substring(0, dot); name = stageName.Substring(dot + 3); }
			string key = name.Split(" (")[0].Split(" with ")[0];
			string phase = key switch
			{
				"Reset and ATR" or "Application selection" or "Transaction log" or "GPO and records" or "GET DATA" or "Cardholder data" or "Processing restrictions" => "Card read",
				"Offline data authentication" or "Dynamic data authentication" or "Combined DDA/AC" => "Offline data authentication",
				"Terminal risk management" or "Terminal action analysis" or "Cardholder verification" => "Terminal decisions",
				_ => "Transaction with the issuer"
			};
			return iface.Length > 0 ? $"{iface} · {phase}" : phase;
		}

		private static ListViewGroup GroupFor(ListView lv, string name)
		{
			foreach (ListViewGroup g in lv.Groups) if (g.Header == name) return g;
			var ng = new ListViewGroup(name, name);
			lv.Groups.Add(ng);
			return ng;
		}
		public IEnumerable<string> StageGroups => lvStages.Groups.Cast<ListViewGroup>().Select(g => g.Header);

		public static string ChecksSummary(CardReadResult r)
		{
			if (r.Checks.Count == 0) return r.OfflineTests.Count > 0
				? "No validation checks in this run: it ran the offline tests only. Read Card or Run Transaction runs the validation checks."
				: "No validation checks: the card could not be read far enough to check its data (see the APDU trace for where it stopped).";
			int pass = r.Checks.Count(c => c.Status == PvtStatus.Pass), fail = r.Checks.Count(c => c.Status == PvtStatus.Fail), warn = r.Checks.Count(c => c.Status == PvtStatus.Warn), na = r.Checks.Count(c => c.Status == PvtStatus.NotApplicable);
			return $"{r.Checks.Count} validation checks: {pass} passed, {fail} failed, {warn} with observations, {na} not applicable. Select a check for its findings.";
		}

		private void ShowResultsView(int index)
		{
			_resultsView = index;
			stageResultsWell.Visible = index == 0;
			checkResultsWell.Visible = index == 1;
			if (index == 0) stageResultsWell.BringToFront(); else checkResultsWell.BringToFront();
			if (index == 1) { lblStageDetail.Text = _last != null ? ChecksSummary(_last) : ""; SetDetailStatus(null); if (lvChecks.SelectedItems.Count > 0) CheckSelected(); }
			else { lblStageDetail.Text = "Select a stage to read its full result; the APDU trace jumps to it."; SetDetailStatus(null); if (lvStages.SelectedItems.Count > 0) StageSelected(); }
		}

		public void SelectResultsView(int index) => selectResultsView(index);

		private static string Plain(string line) => line.Length > 2 && line[1] == ' ' && line[0] is '✔' or '✘' or '!' or '•' ? line.Substring(2) : line;
		public static string CheckStatusText(PvtStatus s) => s switch { PvtStatus.Pass => "PASS", PvtStatus.Fail => "FAIL", PvtStatus.Warn => "OBSERVATION", _ => "N/A" };
		public static StageStatus AsStage(PvtStatus s) => s switch { PvtStatus.Pass => StageStatus.Pass, PvtStatus.Fail => StageStatus.Fail, PvtStatus.Warn => StageStatus.Warn, _ => StageStatus.NotRun };

		private void CheckSelected()
		{
			if (lvChecks.SelectedItems.Count == 0 || lvChecks.SelectedItems[0].Tag is not PvtCheck c) return;
			lblStageDetail.Text = $"{c.Id} — {c.Description}: {CheckStatusText(c.Status)}" + Environment.NewLine + string.Join(Environment.NewLine, c.Lines.Take(6)) + (c.Lines.Count > 6 ? $"{Environment.NewLine}… {c.Lines.Count - 6} more in the report" : "");
			_tips.SetToolTip(lblStageDetail, string.Join(Environment.NewLine, c.Lines));
			SetDetailStatus(c.Status is PvtStatus.Fail or PvtStatus.Warn ? AsStage(c.Status) : null);
		}

		// The banner: the headline verdict with the rest of the sentence as the
		// detail line beneath it.
		private string _verdictText = "";
		private StageStatus _verdictStatus = StageStatus.Info;
		private void SetVerdict(string text, StageStatus status)
		{
			_verdictText = text; _verdictStatus = status;
			// "VERDICT — detail" splits across the banner's two lines.
			int split = text.IndexOf(" — ", StringComparison.Ordinal);
			string headline = split > 0 ? text.Substring(0, split) : text;
			string detail = split > 0 ? text.Substring(split + 3) : "";
			verdictBanner.Set(Semantic(status), headline, detail);
			_tips.SetToolTip(verdictBanner, text);
		}

		private readonly ToolTip _tips = new() { AutoPopDelay = 30000, InitialDelay = 300 };
		private readonly ToolTip _tipsButtons = new() { AutoPopDelay = 15000, InitialDelay = 400 };

		// Both lists use the shared table renderer; only the status lookup, the
		// GENERATE AC row tint and the failure-red result column differ.
		private void StyleStageList() { StyleList(lvStages, 1, 2); StyleList(lvChecks, 2, 3); }

		private void StyleList(ListView lv, int statusColumn, int resultColumn)
		{
			Theme.Status StatusOf(ListViewItem item) => item.Tag switch
			{
				StageResult st => Semantic(st.Status),
				PvtCheck pc => Semantic(AsStage(pc.Status)),
				_ => Theme.Status.Idle
			};

			UiKit.StyleList(lv, statusColumn, StatusOf,
				rowTint: item => item.Tag is StageResult { Name: var n } && n.Contains("GENERATE AC")
					? Theme.Mix(Theme.P.SurfaceSunken, Theme.P.Accent, 0.06) : null,
				cellColor: (item, column) =>
					column == resultColumn && StatusOf(item) == Theme.Status.Fail ? Theme.Fg(Theme.Status.Fail)
					: item.Tag is PvtCheck { Status: PvtStatus.NotApplicable } ? Theme.P.InkMuted
					: null);
		}

		// One line that says what happened, coloured like the worst stage that matters.
		private static (string Text, StageStatus Status) Verdict(CardReadResult r, LiveTransactionResult? txn) => Verdict(r, txn, true);

		private static (string Text, StageStatus Status) Verdict(CardReadResult r, LiveTransactionResult? txn, bool withTests)
		{
			if (r.Aid.Length == 0) return ("READ FAILED — " + (r.Warnings.LastOrDefault() ?? "no application selected"), StageStatus.Fail);
			if (withTests && r.OfflineTests.Count > 0 && (txn != null || r.Checks.Count > 0))
			{
				// A transaction with tests: its own verdict, then the tests'.
				var b = Verdict(r, txn, false);
				var bad = r.OfflineTests.Where(t => t.Status == StageStatus.Fail).ToList();
				string tests = bad.Count > 0 ? "TESTS FAILED: " + string.Join(", ", bad.Select(t => t.Label)) : $"tests passed or not applicable ({r.OfflineTests.Count})";
				if (bad.Count > 0 && b.Text.StartsWith("TRANSACTION APPROVED", StringComparison.Ordinal))
					return ($"TESTS FAILED — card approved the transaction; {string.Join(", ", bad.Select(t => t.Label))}", StageStatus.Fail);
				return ($"{b.Text} · {tests}", bad.Count > 0 || b.Status == StageStatus.Fail ? StageStatus.Fail : b.Status);
			}
			if (withTests && r.OfflineTests.Count > 0)
			{
				var failedTests = r.OfflineTests.Where(t => t.Status == StageStatus.Fail).ToList();
				string list = string.Join(", ", r.OfflineTests.Select(t => $"{t.Label} {(t.Status == StageStatus.Pass ? "passed" : t.Status == StageStatus.Fail ? "FAILED" : t.Status == StageStatus.Warn ? "not verified" : "not applicable")}"));
				var failedSteps = r.Stages.Where(st => st.Status == StageStatus.Fail).ToList();
				if (failedSteps.Count > 0)
					return ($"FAILED — {string.Join("; ", failedSteps.Select(st => st.Name + ": " + st.Summary))} · {list}", StageStatus.Fail);
				return (failedTests.Count > 0 ? "OFFLINE TESTS FAILED — " + list : "OFFLINE TESTS PASSED — " + list, failedTests.Count > 0 ? StageStatus.Fail : r.OfflineTests.Any(t => t.Status == StageStatus.Pass) ? StageStatus.Pass : StageStatus.Warn);
			}
			if (txn is { OdaOnly: true })
			{
				var odaStages = r.Stages.Where(s => s.Name.StartsWith("Offline data authentication") || s.Name.StartsWith("Dynamic data authentication") || s.Name.StartsWith("Combined DDA/AC")).ToList();
				var done = odaStages.Where(s => s.Status is StageStatus.Pass or StageStatus.Fail).ToList();
				bool anyFail = r.Stages.Any(s => s.Status == StageStatus.Fail);
				string what = string.Join(", ", odaStages.Select(s => $"{s.Name.Replace("Offline data authentication", "certificates").Replace("Dynamic data authentication", "DDA").Replace("Combined DDA/AC (CDA)", "CDA")} {(s.Status == StageStatus.Pass ? "passed" : s.Status == StageStatus.Fail ? "FAILED" : "not run")}"));
				return (anyFail ? "ODA FAILED — " + what : done.Count == 0 ? "ODA NOT POSSIBLE — " + what : "ODA PASSED — " + what, anyFail ? StageStatus.Fail : done.Count == 0 ? StageStatus.Warn : StageStatus.Pass);
			}
			if (txn == null)
			{
				var failed = r.Stages.Where(s => s.Status == StageStatus.Fail).ToList();
				string oda = r.OdaVerified == true ? "certificates verified" : r.OdaVerified == false ? "certificate chain FAILED" : "certificates not checked";
				if (failed.Count > 0)
					return ($"CARD READ WITH ERRORS — {string.Join("; ", failed.Select(s => s.Name == "Cardholder data" ? s.Summary : s.Name + ": " + s.Summary))}", StageStatus.Fail);
				return ($"CARD READ — {r.Records.Count} records, {oda}", r.OdaVerified == false ? StageStatus.Fail : StageStatus.Info);
			}
			// A transaction: the verdict follows the stages, the same rule the report
			// applies (one failed stage fails the card), so banner and report agree.
			// With two interfaces the names carry a prefix; the key is what follows it.
			static string Key(string name) { int d = name.IndexOf(" · ", StringComparison.Ordinal); string n = d > 0 ? name.Substring(d + 3) : name; return n.Split(" (")[0].Split(" with ")[0]; }
			var failedStages = r.Stages.Where(s => s.Status == StageStatus.Fail).ToList();
			// An offline decline (AAC on the first GENERATE AC, or in the contactless GPO) fails the card.
			bool IsDecline(StageResult s) => Key(s.Name) is "First GENERATE AC" && (s.Summary.Contains("card returned AAC") || s.Summary.Contains("Card returned AAC"));
			if (failedStages.Count > 0 && failedStages.All(IsDecline))
				return ("DECLINED OFFLINE — " + string.Join("; ", failedStages.Select(s => $"{s.Name}: {s.Summary}")), StageStatus.Fail);
			if (failedStages.Count > 0)
				return ("TRANSACTION FAILED — " + string.Join("; ", failedStages.Select(s => $"{s.Name}: {s.Summary}")), StageStatus.Fail);
			var parts = new List<string>();
			bool Has(string key, StageStatus st) => r.Stages.Any(s => Key(s.Name) == key && s.Status == st);
			bool Any(string key) => r.Stages.Any(s => Key(s.Name) == key);
			if (Has("Cryptogram validation", StageStatus.Pass)) parts.Add("ARQC verified");
			if (Has("Issuer authentication", StageStatus.Pass)) parts.Add("ARPC accepted"); else if (r.Stages.Any(s => Key(s.Name) == "Issuer authentication" && s.Status == StageStatus.Info && s.Summary.Contains("tag 91"))) parts.Add("ARPC sent in tag 91");
			if (Has("Second GENERATE AC", StageStatus.Pass)) parts.Add("TC verified");
			if (r.Stages.Any(s => s.Name.Contains("First GENERATE AC (in GPO)") && s.Status == StageStatus.Pass)) parts.Add("contactless completed in the GPO");
			if (r.Stages.Any(s => s.Name.Contains("with CDA") && s.Status == StageStatus.Pass)) parts.Add("CDA passed");
			if (r.Stages.Any(s => s.Name.Contains("(fDDA)") && s.Status == StageStatus.Pass)) parts.Add("fDDA passed");
			if (Has("Dynamic data authentication", StageStatus.Pass)) parts.Add("DDA passed");
			if (Has("Issuer script", StageStatus.Pass)) parts.Add("script accepted");
			bool declined = r.Stages.Any(s => Key(s.Name) == "First GENERATE AC" && s.Status == StageStatus.Warn && s.Summary.Contains("AAC"));
			if (declined) return ("DECLINED OFFLINE — the card returned an AAC on the first GENERATE AC" + (parts.Count > 0 ? "; " + string.Join(", ", parts) : ""), StageStatus.Fail);
			if (Any("First GENERATE AC") && Has("First GENERATE AC", StageStatus.Pass) && r.Stages.Any(s => Key(s.Name) == "First GENERATE AC" && s.Summary.Contains("returned TC"))) parts.Insert(0, "approved offline with a TC");
			string approved = parts.Count > 0 ? string.Join(", ", parts.Distinct()) : "all planned steps completed";
			return ("TRANSACTION APPROVED — " + approved, StageStatus.Pass);
		}

		private static string StatusText(StageStatus s) => s switch
		{
			StageStatus.Pass => "PASS", StageStatus.Fail => "FAIL", StageStatus.Warn => "WARN", StageStatus.Info => "INFO", _ => "NOT RUN"
		};

		// The semantic palette lives in Theme; these map the stage enum onto it.
		internal static Theme.Status Semantic(StageStatus s) => s switch
		{
			StageStatus.Pass => Theme.Status.Pass,
			StageStatus.Fail => Theme.Status.Fail,
			StageStatus.Warn => Theme.Status.Warn,
			StageStatus.Info => Theme.Status.Info,
			_ => Theme.Status.Idle
		};

		private static Color StatusColor(StageStatus s) => Theme.Fg(Semantic(s));

		// The colour is resolved on every theme change, so it never keeps the other palette's red.
		private StageStatus? _detailStatus;
		private void SetDetailStatus(StageStatus? status)
		{
			_detailStatus = status;
			ApplyDetailTheme();
		}

		// Text and wash come from the same semantic pair, which is tested for contrast in both palettes.
		private void ApplyDetailTheme()
		{
			var back = _detailStatus is { } s ? StatusBack(s) : Theme.P.SurfaceSunken;
			lblStageDetail.ForeColor = _detailStatus is { } f ? StatusColor(f) : Theme.P.Ink;
			lblStageDetail.BackColor = back;
			if (lblStageDetail.Parent is { } well) { well.BackColor = back; well.Invalidate(); }
		}

		private static Color StatusBack(StageStatus s) => Theme.Bg(Semantic(s));

		// Clicking a stage scrolls the APDU trace to its section.
		private void StageSelected()
		{
			if (lvStages.SelectedItems.Count == 0 || lvStages.SelectedItems[0].Tag is not StageResult s) return;
			lblStageDetail.Text = $"{s.Name} — {StatusText(s.Status)}: {s.Summary}";
			SetDetailStatus(s.Status is StageStatus.Fail or StageStatus.Warn ? s.Status : null);
			if (s.Evidence.Count == 0) return;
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
			lvChecks.Items.Clear();
			_verdictText = "";
			verdictBanner.Set(Theme.Status.Idle, "No card read yet", "Read a card to see the transaction flow and checks.");
			lblStageDetail.Text = "";
			cboAid.Items.Clear();
			cboAid.Items.Add(AutoAid);
			cboAid.SelectedIndex = 0;
			cardFace.Show(null);
			btnReport.Enabled = btnXemv.Enabled = false;
			_lastTxn = null;
			lblStatus.Text = "";
			ShowSavedPath("");
		}
	}
}
