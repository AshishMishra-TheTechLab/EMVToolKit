using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace TLV_Parser
{
	public partial class Form1 : Form
	{
		// ── SEARCH STATE ─────────────────────────────────────────────────
		private List<int> _searchMatches = new List<int>();
		private int _searchIndex = -1;
		private Color _searchHitBg => Theme.P.SearchHit;
		private Color _searchActiveBg => Theme.P.SearchActive;

		private readonly EmvTlvParser _parser = new EmvTlvParser();
		private List<EmvTlvParser.TlvData>? _lastParsed;   // what the output shows, so it can be redrawn without re-parsing

		// Redraws the parsed output in the current palette, keeping the scroll position and any search highlights.
		private void RecolorOutput()
		{
			if (txtOutput == null || _lastParsed == null || txtOutput.TextLength == 0) return;
			int caret = txtOutput.SelectionStart;
			int firstLine = txtOutput.GetLineFromCharIndex(txtOutput.GetCharIndexFromPosition(new Point(1, 1)));
			_parser.FormatOutputColored(txtOutput, _lastParsed);
			txtOutput.Select(Math.Min(caret, txtOutput.TextLength), 0);
			if (firstLine > 0 && firstLine < txtOutput.Lines.Length)
			{
				txtOutput.Select(txtOutput.GetFirstCharIndexFromLine(firstLine), 0);
				txtOutput.ScrollToCaret();
			}
			if (_searchMatches.Count > 0 && _searchIndex >= 0) JumpToMatch(_searchIndex);
		}

		// ── STATUS BAR ───────────────────────────────────────────────────
		private void SetStatus(Theme.Status state, string text)
		{
			lblStatus.Text = "●  " + text;
			lblStatus.ForeColor = Theme.Bar(state);
		}

		// ── CONSTRUCTOR ──────────────────────────────────────────────────
		public Form1()
		{
			InitializeComponent();
			_parser.CaLookup = (rid, index) => CaKeyStore.Current.Find(rid, index)?.Key;   // certificate breakdown after the tags
		}

		// ── PARSE ────────────────────────────────────────────────────────
		private void BtnParse_Click(object sender, EventArgs e)
		{
			if (!RequireInput("parse")) return;

			try
			{
				SetStatus(Theme.Status.Warn, "Parsing…");

				var parsed = _parser.ParseEmvData(txtInput.Text.Trim());
				_lastParsed = parsed;
				_parser.FormatOutputColored(txtOutput, parsed);

				ClearSearch();

				int total = CountAll(parsed);
				if (_parser.RawDgis.Count > 0)
				{
					// Parsed, but some DGIs are not tag lists: say which, without stopping.
					string which = string.Join(", ", _parser.RawDgis.Select(d => d.Split(':')[0]));
					SetStatus(Theme.Status.Warn, $"Done — {total} tags; {which} not TLV, shown as raw data");
					Toast.Warn(this, $"Parsed {total} tags", $"{which} is not a tag list and is shown as raw data.");
				}
				else
				{
					SetStatus(Theme.Status.Pass, $"Done — {total} tags");
				}
			}
			catch (Exception ex)
			{
				SetStatus(Theme.Status.Fail, "Error");
				Msg.Show(ex.Message, "Parse Error",
					MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		// ── INPUT GUARD ──────────────────────────────────────────────────
		private bool RequireInput(string action)
		{
			if (!string.IsNullOrWhiteSpace(txtInput.Text)) return true;

			SetStatus(Theme.Status.Fail, "Input is empty");
			Toast.Warn(this, "Nothing to " + action, "Paste or open EMV data first.");
			txtInput.Focus();
			return false;
		}

		// ── BROWSE ───────────────────────────────────────────────────────
		private void BtnBrowse_Click(object sender, EventArgs e)
		{
			using var dlg = new OpenFileDialog { Filter = "All Files|*.*" };
			if (dlg.ShowDialog() == DialogResult.OK)
			{
				txtInput.Text = File.ReadAllText(dlg.FileName);
				SetStatus(Theme.Status.Info, "File loaded");
				Toast.Info(this, "File loaded", Path.GetFileName(dlg.FileName));
			}
		}

		// ── COPY ─────────────────────────────────────────────────────────
		private void BtnCopy_Click(object sender, EventArgs e)
		{
			if (!RequireInput("copy")) return;

			if (string.IsNullOrEmpty(txtOutput.Text))
			{
				SetStatus(Theme.Status.Fail, "Nothing to copy");
				Toast.Warn(this, "Nothing to copy", "Press Parse first.");
				return;
			}

			Clipboard.SetText(txtOutput.Text);
			SetStatus(Theme.Status.Pass, "Copied to clipboard");
			Toast.Ok(this, "Copied to clipboard");
		}

		// ── SAVE ─────────────────────────────────────────────────────────
		private void BtnSave_Click(object sender, EventArgs e)
		{
			if (!RequireInput("save")) return;

			if (string.IsNullOrWhiteSpace(txtOutput.Text))
			{
				SetStatus(Theme.Status.Fail, "Nothing to save");
				Toast.Warn(this, "Nothing to save", "Press Parse first.");
				return;
			}

			using var dlg = new SaveFileDialog
			{
				Filter = "Text Files|*.txt|All Files|*.*",
				FileName = "parsed_output.txt"
			};
			if (dlg.ShowDialog() == DialogResult.OK)
			{
				File.WriteAllText(dlg.FileName, txtOutput.Text);
				SetStatus(Theme.Status.Pass, "Saved");
				Toast.Ok(this, "Output saved", Path.GetFileName(dlg.FileName));
			}
		}

		// ── CLEAR ────────────────────────────────────────────────────────
		private void BtnClear_Click(object sender, EventArgs e)
		{
			txtInput.Clear();
			_lastParsed = null;
			txtOutput.Clear();
			ClearSearch();
			SetStatus(Theme.Status.Pass, "Ready");
		}

		// ── SCREENS ──────────────────────────────────────────────────────
		// Each screen is a page of the headerless host; the nav rail lists them
		// by group, marks the open one, and the header names it.
		private void RegisterScreen(TabPage page, string group, string title, string description, Keys shortcut, string glyph = "")
		{
			// A screen joins the end of its own group, so pages follow the rail
			// even when a group gains a screen after later groups were added.
			var info = new ScreenInfo { Page = page, Group = group, Title = title, Description = description, Shortcut = shortcut, Glyph = glyph };
			int last = _screens.FindLastIndex(x => x.Group == group);
			if (last >= 0 && last < _screens.Count - 1)
			{
				tabs.TabPages.Insert(tabs.TabPages.IndexOf(_screens[last].Page) + 1, page);
				_screens.Insert(last + 1, info);
			}
			else
			{
				tabs.TabPages.Add(page);
				_screens.Add(info);
			}
		}

		public IReadOnlyList<ScreenInfo> Screens => _screens;
		public string CurrentScreenTitle => lblScreenTitle?.Text ?? "";

		public void ShowScreen(string title)
		{
			var s = _screens.FirstOrDefault(x => x.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
			if (s != null) { tabs.SelectedTab = s.Page; ScreenChanged(); }
		}

		// The rail replaced the Screens menu, so the accelerators each screen
		// declares are handled here instead of by menu items.
		protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
		{
			var hit = _screens.FirstOrDefault(s => s.Shortcut != Keys.None && s.Shortcut == keyData);
			if (hit != null) { tabs.SelectedTab = hit.Page; ScreenChanged(); return true; }
			return base.ProcessCmdKey(ref msg, keyData);
		}

		private void ScreenChanged()
		{
			var current = _screens.FirstOrDefault(x => x.Page == tabs.SelectedTab);
			if (current == null) return;
			nav?.SetCurrent(current);
			lblScreenTitle.Text = current.Title;
			lblScreenDescription.Text = current.Description;
			Text = $"EMV Toolkit — {current.Title}";
		}

		// ── SWITCH TO COMPARE TAB ─────────────────────────────────────────
		private void BtnOpenDecoder_Click(object sender, EventArgs e)
		{
			tabs.SelectedTab = tabCompare;
		}

		// ── ABOUT DIALOG ─────────────────────────────────────────────────
		private void ShowAboutDialog()
		{
			var asm = System.Reflection.Assembly.GetExecutingAssembly();
			var name = asm.GetName();
			var product = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyProductAttribute), false)
				.OfType<System.Reflection.AssemblyProductAttribute>().FirstOrDefault()?.Product ?? "EMV Toolkit";
			var informational = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
				.OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
			var fileVer = System.Diagnostics.FileVersionInfo.GetVersionInfo(asm.Location).FileVersion;
			var buildDate = File.GetLastWriteTime(asm.Location);

			string version = informational ?? name.Version?.ToString(3) ?? "1.0.0";
			string framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;

			string body =
				$"{product}\n" +
				$"A lightweight tool for decoding and comparing EMV TLV data.\n\n" +
				$"Version:       {version}\n" +
				$"File version:  {fileVer}\n" +
				$"Build date:    {buildDate:yyyy-MM-dd HH:mm}\n" +
				$"Runtime:       {framework}";

			Msg.Show(body, "About " + product,
				MessageBoxButtons.OK, MessageBoxIcon.Information);
		}

		// ── SEARCH: TEXT CHANGED (live) ───────────────────────────────────
		private void TxtSearch_TextChanged(object sender, EventArgs e)
		{
			RunSearch();
		}

		// ── SEARCH: KEYBOARD NAV ──────────────────────────────────────────
		private void TxtSearch_KeyDown(object sender, KeyEventArgs e)
		{
			if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down)
			{
				e.Handled = true;
				BtnSearchNext_Click(sender, e);
			}
			else if (e.KeyCode == Keys.Up)
			{
				e.Handled = true;
				BtnSearchPrev_Click(sender, e);
			}
			else if (e.KeyCode == Keys.Escape)
			{
				BtnSearchClear_Click(sender, e);
			}
		}

		private void BtnSearchNext_Click(object sender, EventArgs e)
		{
			if (_searchMatches.Count == 0) return;
			_searchIndex = (_searchIndex + 1) % _searchMatches.Count;
			JumpToMatch(_searchIndex);
		}

		private void BtnSearchPrev_Click(object sender, EventArgs e)
		{
			if (_searchMatches.Count == 0) return;
			_searchIndex = (_searchIndex - 1 + _searchMatches.Count)
						   % _searchMatches.Count;
			JumpToMatch(_searchIndex);
		}

		private void BtnSearchClear_Click(object sender, EventArgs e)
		{
			txtSearch.Clear();
			ClearSearch();
		}

		// ── CORE SEARCH ───────────────────────────────────────────────────
		private void RunSearch()
		{
			RestoreOutputColors();
			_searchMatches.Clear();
			_searchIndex = -1;

			string query = txtSearch.Text.Trim();

			if (string.IsNullOrEmpty(query))
			{
				lblSearchStatus.Text = "";
				lblSearchStatus.ForeColor = Theme.P.InkMuted;
				return;
			}

			string fullText = txtOutput.Text;
			string fullLower = fullText.ToLower();
			string queryLower = query.ToLower();

			int pos = 0;
			while ((pos = fullLower.IndexOf(queryLower, pos)) >= 0)
			{
				_searchMatches.Add(pos);
				pos += queryLower.Length;
			}

			if (_searchMatches.Count == 0)
			{
				lblSearchStatus.Text = "No matches";
				lblSearchStatus.ForeColor = Theme.Fg(Theme.Status.Fail);
				return;
			}

			// Highlight all matches yellow
			txtOutput.SuspendLayout();
			foreach (int matchPos in _searchMatches)
			{
				txtOutput.Select(matchPos, query.Length);
				txtOutput.SelectionBackColor = _searchHitBg;
			}
			txtOutput.Select(0, 0);
			txtOutput.ResumeLayout();

			// Jump to first match
			_searchIndex = 0;
			JumpToMatch(_searchIndex);
		}

		// ── JUMP TO MATCH ─────────────────────────────────────────────────
		private void JumpToMatch(int matchIndex)
		{
			if (_searchMatches.Count == 0) return;

			string query = txtSearch.Text.Trim();

			txtOutput.SuspendLayout();

			// Reset all to yellow
			foreach (int pos in _searchMatches)
			{
				txtOutput.Select(pos, query.Length);
				txtOutput.SelectionBackColor = _searchHitBg;
				txtOutput.SelectionColor = Theme.IsDark ? Color.White : Color.FromArgb(30, 35, 45);
			}

			// Current match
			int current = _searchMatches[matchIndex];
			txtOutput.Select(current, query.Length);
			txtOutput.SelectionBackColor = _searchActiveBg;
			txtOutput.SelectionColor = Color.White;

			// Scroll to current match
			txtOutput.Select(current, 0);
			txtOutput.ScrollToCaret();
			txtOutput.Select(current, query.Length);

			txtOutput.ResumeLayout();

			lblSearchStatus.Text = $"Match {matchIndex + 1} of {_searchMatches.Count}";
			lblSearchStatus.ForeColor = Theme.Fg(Theme.Status.Pass);
		}

		// ── CLEAR SEARCH STATE ────────────────────────────────────────────
		private void ClearSearch()
		{
			_searchMatches.Clear();
			_searchIndex = -1;
			lblSearchStatus.Text = "";
			lblSearchStatus.ForeColor = Theme.P.InkMuted;
			RestoreOutputColors();
		}

		// ── RESTORE ORIGINAL COLORED OUTPUT ──────────────────────────────
		private void RestoreOutputColors()
		{
			if (_lastParsed is { Count: > 0 }) _parser.FormatOutputColored(txtOutput, _lastParsed);
		}

		// ── COUNT ALL NODES RECURSIVELY ───────────────────────────────────
		private int CountAll(List<EmvTlvParser.TlvData> items)
		{
			int count = items.Count;
			foreach (var item in items)
				count += CountAll(item.Children);
			return count;
		}
	}
}