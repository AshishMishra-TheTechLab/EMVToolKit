using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace TLV_Parser
{
	// ── CERTIFICATION TAB ────────────────────────────────────────────────
	// Runs the static checks, cryptogram checks and simulated transactions on
	// prepared card data and shows the evidence for each. Keys are typed into
	// the form (test keys only); the cryptogram method follows the scheme.
	public partial class CertificationForm : UserControl
	{
		private readonly EmvTlvParser _parser = new();
		private CardImage? _image;
		private List<CheckResult> _results = new();
		private CertificationOptions _lastOptions = new();
		private bool _failedOnly;
		private bool _quiet;   // test mode: throw instead of showing dialogs
		private RsaPublicKey? _caOverride;   // tests: a CA key given directly instead of via the dictionary

		// The CA dictionary the tab looks keys up in. Tests point it at their own files.
		public CaKeyStore KeyStore { get; set; } = CaKeyStore.Current;

		public CertificationForm()
		{
			InitializeComponent();

			btnBrowseData.Click   += BtnBrowseData_Click;
			btnCaKeys.Click       += (s, e) =>
			{
				using var dlg = new CaKeyManagerForm(KeyStore, _image?.Aid, _image?.First("8F"));
				dlg.ShowDialog(this);
			};
			btnRun.Click          += (s, e) => Run();
			btnReport.Click       += BtnReport_Click;
			btnClear.Click        += (s, e) => Clear();
			btnClearResults.Click += (s, e) => ClearResults();
			chipAll.Click         += (s, e) => { _failedOnly = false; RenderList(); };
			chipFailed.Click      += (s, e) => { _failedOnly = true; RenderList(); };
			lvResults.SelectedIndexChanged += (s, e) => ShowSelected();

			// Evidence pane: right-click to copy (the selection, or everything).
			var menu = new ContextMenuStrip();
			menu.Items.Add("Copy", null, (s, e) => Clipboard.SetText(txtDetail.SelectionLength > 0 ? txtDetail.SelectedText : txtDetail.Text));
			menu.Items.Add("Copy all", null, (s, e) => { if (txtDetail.TextLength > 0) Clipboard.SetText(txtDetail.Text); });
			menu.Items.Add("Select all", null, (s, e) => { txtDetail.Focus(); txtDetail.SelectAll(); });
			txtDetail.ContextMenuStrip = menu;
			txtDetail.ShortcutsEnabled = true;   // Ctrl+C / Ctrl+A work too
			txtData.TextChanged   += (s, e) => { _results.Clear(); RenderCounts(); };
			// The progress bar segments are sized from their parent's width, which
			// changes with the window; recompute whenever it does.
			barPass.Parent!.Resize += (s, e) => RenderCounts();

			foreach (var tb in new[] { txtImkAc, txtImkSmi, txtImkSmc, txtCvk })
			{
				tb.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !Uri.IsHexDigit(e.KeyChar)) e.Handled = true; };
				tb.TextChanged += (s, e) => ForceUpper(tb);
			}

			RenderCounts();
			PaintChips();
		}

		// ── Inputs ───────────────────────────────────────────────────────
		private void BtnBrowseData_Click(object? sender, EventArgs e)
		{
			using var dlg = new OpenFileDialog { Title = "Select prepared EMV data", Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*" };
			if (dlg.ShowDialog() != DialogResult.OK) return;
			txtData.Text = File.ReadAllText(dlg.FileName);
			tips.SetToolTip(txtData, dlg.FileName);
		}

		private static string Clean(TextBox tb) =>
			new string((tb.Text ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();

		// The cryptogram method is decided by the scheme the data belongs to:
		// Visa-layout schemes use the Visa common session key (CVN 18), the
		// MasterCard-layout schemes the M/Chip diversification.
		public static EmvCrypto.AcMethod MethodForScheme(string? scheme) => scheme switch
		{
			"MasterCard" or "Himyan" => EmvCrypto.AcMethod.MChip,
			"UnionPay" => EmvCrypto.AcMethod.UnionPay,
			"Visa" or "Maal" or "Jaywan" => EmvCrypto.AcMethod.VisaCvn18,
			_ => EmvCrypto.AcMethod.EmvCsk
		};

		// Reads the typed keys. Empty fields simply leave the dependent checks
		// "not run"; a partially typed or wrong-length key is an error.
		private CertificationOptions ReadOptions(string? scheme, List<string> errors)
		{
			var opt = new CertificationOptions();

			if (_caOverride != null)
			{
				opt.CaKey = _caOverride; opt.CaKeyLabel = $"given, {_caOverride.Bytes * 8}-bit";
			}
			else if (_image != null)
			{
				// Nothing typed: the card names its CA (RID from the AID, index in 8F).
				var entry = KeyStore.Find(_image.Aid, _image.First("8F"));
				if (entry != null) { opt.CaKey = entry.Key; opt.CaKeyLabel = $"dictionary: {entry.Scheme} index {entry.Index}, {entry.Bits}-bit, {entry.Type}"; }
			}

			string ac = Clean(txtImkAc), smi = Clean(txtImkSmi), smc = Clean(txtImkSmc), cvk = Clean(txtCvk);
			string offText = txtCvcOffset.Text.Trim();
			int? cvcOffset = null;
			if (offText.Length > 0)
			{
				if (int.TryParse(offText, out int o) && o >= 1 && o <= 30) cvcOffset = o;
				else errors.Add("CVC offset must be a number from 1 to 30 (position in the track 2 discretionary data), or blank to search.");
			}
			foreach (var (name, v) in new[] { ("IMK-AC", ac), ("IMK-SMI", smi), ("IMK-SMC", smc) })
				if (v.Length > 0 && v.Length != 32 && v.Length != 48) errors.Add($"{name} must be 32 or 48 hex characters.");
			if (cvk.Length > 0 && cvk.Length != 32) errors.Add("CVK must be 32 hex characters.");
			if (ac.Length == 0 && (smi.Length > 0 || smc.Length > 0)) errors.Add("IMK-SMI / IMK-SMC need an IMK-AC as well.");

			if (errors.Count == 0 && (ac.Length > 0 || cvk.Length > 0))
			{
				opt.Keys = new TestKeys
				{
					ImkAc = ac,
					ImkSmi = smi.Length > 0 ? smi : ac,
					ImkSmc = smc.Length > 0 ? smc : ac,
					Cvk = cvk,
					CvcOffset = cvcOffset,
					Method = MethodForScheme(scheme),
					Label = "typed"
				};
			}
			return opt;
		}

		// ── Run ──────────────────────────────────────────────────────────
		public void Run()
		{
			string data = txtData.Text.Trim();
			if (data.Length == 0)
			{
				Fail("Paste or browse the prepared EMV data first.", "Input Required");
				return;
			}

			try
			{
				Cursor = Cursors.WaitCursor;
				var parsed = _parser.ParseEmvData(data);
				_image = CardImage.Build(parsed, _parser.Scheme);
				cardFace.Show(_image);

				var errors = new List<string>();
				var opt = ReadOptions(_parser.Scheme?.Name, errors);
				if (errors.Count > 0)
				{
					Fail("Please correct the following:\n\n• " + string.Join("\n• ", errors), "Key Input");
					return;
				}

				// The card names a CA the dictionary does not hold: say so before
				// running, and offer to add it right away.
				if (opt.CaKey == null && _image.First("8F") is { } caIndex && !_quiet)
				{
					string rid = _image.Aid is { Length: >= 10 } a ? a.Substring(0, 10) : "?";
					var answer = Msg.Show(
						$"The card is signed under CA index {caIndex} of RID {rid} ({_image.SchemeName}), " +
						"and that key is not in the CA dictionary.\n\n" +
						"The certificate chain check (S-11) cannot run without it.\n\nAdd the key now?",
						"CA key not found", MessageBoxButtons.YesNo, MessageBoxIcon.Error);
					if (answer == DialogResult.Yes)
					{
						using var dlg = new CaKeyManagerForm(KeyStore, _image.Aid, caIndex);
						dlg.ShowDialog(this);
						opt = ReadOptions(_parser.Scheme?.Name, errors);   // pick up the key if it was added
					}
					// Without the CA key the run is not meaningful: stop here
					// rather than produce a report with the chain unchecked.
					if (opt.CaKey == null)
					{
						ClearResults();
						lblCount.Text = $"Not run — CA index {caIndex} of RID {rid} is not in the CA dictionary";
						return;
					}
				}

				_results = CertificationEngine.RunAll(_image, opt);
				_lastOptions = opt;
				RenderCounts();
				RenderList();
				if (lvResults.Items.Count > 0) lvResults.Items[0].Selected = true;
			}
			catch (Exception ex) when (!_quiet)
			{
				Msg.Show($"The data could not be parsed.\n\n{ex.Message}", "Parse Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
			finally { Cursor = Cursors.Default; }
		}

		private void Fail(string message, string title)
		{
			if (_quiet) throw new InvalidOperationException(message);
			Msg.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
		}

		// Lets tests and other tabs run the same path without dialogs: the keys
		// are typed into the fields exactly as a user would, then Run() reads them.
		// keys == null leaves the fields at their defaults; pass an empty
		// TestKeys to run with no keys at all.
		// Data handed over from another tab (the card reader): shown, not run,
		// so the user can check the keys first.
		public void LoadData(string data)
		{
			txtData.Text = data;
			ClearResults();
		}

		public IReadOnlyList<CheckResult> RunOn(string data, RsaPublicKey? caKey = null, string caLabel = "", TestKeys? keys = null)
		{
			txtData.Text = data;
			_caOverride = caKey;
			if (keys != null)
			{
				txtImkAc.Text = keys.ImkAc;
				txtImkSmi.Text = keys.ImkSmi != keys.ImkAc ? keys.ImkSmi : "";
				txtImkSmc.Text = keys.ImkSmc != keys.ImkAc ? keys.ImkSmc : "";
				txtCvk.Text = keys.Cvk;
				txtCvcOffset.Text = keys.CvcOffset?.ToString() ?? "";
			}
			_quiet = true;
			try { Run(); } finally { _quiet = false; }
			return _results;
		}

		public CardImage? Image => _image;
		public EmvCrypto.AcMethod? MethodUsed => _lastOptions.Keys?.Method;

		// ── Output ───────────────────────────────────────────────────────
		private void RenderCounts()
		{
			int pass = _results.Count(r => r.Status == CheckStatus.Pass);
			int fail = _results.Count(r => r.Status == CheckStatus.Fail);
			int warn = _results.Count(r => r.Status == CheckStatus.Warn);
			int skip = _results.Count(r => r.Status == CheckStatus.NotRun);
			int total = _results.Count;

			tilePass.Text = pass.ToString();
			tileFail.Text = fail.ToString();
			tileWarn.Text = warn.ToString();
			tileSkip.Text = skip.ToString();
			lblCount.Text = total == 0 ? "No run yet" : $"{total} checks";

			int width = barPass.Parent?.ClientSize.Width ?? 0;
			barPass.Width = total == 0 ? 0 : width * pass / total;
			barFail.Width = total == 0 ? 0 : width * fail / total;
			barWarn.Width = total == 0 ? 0 : width * warn / total;
		}

		private void RenderList()
		{
			PaintChips();
			lvResults.BeginUpdate();
			lvResults.Items.Clear();
			lvResults.Groups.Clear();

			foreach (var g in _results.GroupBy(r => r.Group))
			{
				var group = new ListViewGroup(g.Key, $"{g.Key}  ·  {g.Count(x => x.Status == CheckStatus.Pass)} pass, {g.Count(x => x.Status == CheckStatus.Fail)} fail, {g.Count(x => x.Status == CheckStatus.Warn)} warn, {g.Count(x => x.Status == CheckStatus.NotRun)} not run");
				lvResults.Groups.Add(group);
				foreach (var r in g)
				{
					if (_failedOnly && r.Status != CheckStatus.Fail) continue;
					var item = new ListViewItem(new[] { r.Id, r.Name, StatusText(r.Status), r.Summary }) { Group = group, Tag = r };
					item.UseItemStyleForSubItems = false;
					item.SubItems[2].ForeColor = StatusColor(r.Status);
					item.SubItems[2].Font = new Font(lvResults.Font, FontStyle.Bold);
					lvResults.Items.Add(item);
				}
			}
			lvResults.EndUpdate();
			if (lvResults.Items.Count == 0) ShowDetail(null);
		}

		private void ShowSelected()
		{
			ShowDetail(lvResults.SelectedItems.Count > 0 ? lvResults.SelectedItems[0].Tag as CheckResult : null);
		}

		private void ShowDetail(CheckResult? r)
		{
			if (r == null)
			{
				lblDetailTitle.Text = "Select a check to see its evidence";
				lblDetailStatus.Text = "";
				txtDetail.Clear();
				return;
			}
			lblDetailTitle.Text = $"{r.Id} · {r.Name}";
			lblDetailStatus.Text = StatusText(r.Status);
			lblDetailStatus.ForeColor = StatusColor(r.Status);
			lblDetailStatus.BackColor = StatusBack(r.Status);

			txtDetail.Clear();
			txtDetail.AppendText(r.Summary + Environment.NewLine + Environment.NewLine);
			foreach (var line in r.Evidence)
			{
				int start = txtDetail.TextLength;
				txtDetail.AppendText(line + Environment.NewLine);
				if (line.Contains("MISSING") || line.Contains("FAIL") || line.Contains("VIOLATED") || line.Contains("DIFFERENT") || line.Contains("MISMATCH") || line.Contains("WRONG") || line.TrimStart().StartsWith("!"))
				{
					txtDetail.Select(start, line.Length);
					txtDetail.SelectionColor = StatusColor(CheckStatus.Fail);
				}
				else if (line.Contains("VERIFIED") || line.EndsWith(" OK") || line.TrimStart().StartsWith(">"))
				{
					txtDetail.Select(start, line.Length);
					txtDetail.SelectionColor = line.TrimStart().StartsWith(">") ? UiKit.Primary : StatusColor(CheckStatus.Pass);
				}
			}
			if (r.Reference.Length > 0)
			{
				txtDetail.AppendText(Environment.NewLine);
				int start = txtDetail.TextLength;
				txtDetail.AppendText("Reference: " + r.Reference);
				txtDetail.Select(start, txtDetail.TextLength - start);
				txtDetail.SelectionColor = UiKit.TextSecondary;
			}
			txtDetail.Select(0, 0);
		}

		private void BtnReport_Click(object? sender, EventArgs e)
		{
			if (_image == null || _results.Count == 0)
			{
				Msg.Show("Run the checks first, then save the report.", "Nothing to Report", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}
			using var dlg = new SaveFileDialog
			{
				Title = "Save certification report",
				Filter = "Text report (*.txt)|*.txt",
				FileName = $"certification_{_image.SchemeName}_{DateTime.Now:yyyyMMdd_HHmm}.txt"
			};
			if (dlg.ShowDialog() != DialogResult.OK) return;
			File.WriteAllText(dlg.FileName, CertificationEngine.BuildReport(_image, _results, _lastOptions.CaKeyLabel));
		}

		// Results only: the data and keys on the left are kept.
		private void ClearResults()
		{
			_results.Clear();
			_failedOnly = false;
			RenderCounts();
			RenderList();
		}

		// Everything: inputs back to their defaults, results gone.
		private void Clear()
		{
			txtData.Clear();
			_caOverride = null;
			txtImkAc.Text = txtImkSmi.Text = txtImkSmc.Text = DefaultImk;
			txtCvk.Text = DefaultCvk;
			txtCvcOffset.Clear();
			_image = null;
			cardFace.Show(null);
			ClearResults();
			txtData.Focus();
		}

		private static void ForceUpper(TextBox tb)
		{
			string upper = tb.Text.ToUpperInvariant();
			if (upper == tb.Text) return;
			int caret = tb.SelectionStart;
			tb.Text = upper;
			tb.SelectionStart = caret;
		}

		private void PaintChips()
		{
			foreach (var (chip, on) in new[] { (chipAll, !_failedOnly), (chipFailed, _failedOnly) })
			{
				chip.BackColor = on ? UiKit.Primary : Color.White;
				chip.ForeColor = on ? Color.White : UiKit.Primary;
			}
		}

		private static string StatusText(CheckStatus s) => s switch
		{
			CheckStatus.Pass => "PASS", CheckStatus.Fail => "FAIL", CheckStatus.Warn => "WARN", _ => "NOT RUN"
		};

		private static Color StatusColor(CheckStatus s) => s switch
		{
			CheckStatus.Pass => Color.FromArgb(20, 110, 50),
			CheckStatus.Fail => Color.FromArgb(160, 30, 30),
			CheckStatus.Warn => Color.FromArgb(130, 80, 0),
			_ => Color.FromArgb(91, 101, 119)
		};

		private static Color StatusBack(CheckStatus s) => s switch
		{
			CheckStatus.Pass => Color.FromArgb(209, 242, 220),
			CheckStatus.Fail => Color.FromArgb(252, 215, 215),
			CheckStatus.Warn => Color.FromArgb(255, 243, 205),
			_ => Color.FromArgb(232, 236, 242)
		};
	}
}
