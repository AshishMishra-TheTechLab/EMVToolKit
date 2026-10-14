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
		private Color _searchHitBg = Color.FromArgb(255, 220, 80);
		private Color _searchActiveBg = Color.FromArgb(255, 140, 0);

		private readonly EmvTlvParser _parser = new EmvTlvParser();

		// ── CONSTRUCTOR ──────────────────────────────────────────────────
		public Form1()
		{
			InitializeComponent();
		}

		// ── PARSE ────────────────────────────────────────────────────────
		private void BtnParse_Click(object sender, EventArgs e)
		{
			if (!RequireInput("parse")) return;

			try
			{
				lblStatus.Text = "●  Parsing...";
				lblStatus.ForeColor = Color.FromArgb(195, 120, 20);

				var parsed = _parser.ParseEmvData(txtInput.Text.Trim());
				_parser.FormatOutputColored(txtOutput, parsed);

				ClearSearch();

				int total = CountAll(parsed);
				if (_parser.RawDgis.Count > 0)
				{
					// Parsed, but some DGIs are not tag lists: say which, without stopping.
					string which = string.Join(", ", _parser.RawDgis.Select(d => d.Split(':')[0]));
					lblStatus.Text = $"●  Done — {total} tags; {which} not TLV, shown as raw data";
					lblStatus.ForeColor = Color.FromArgb(195, 120, 20);
				}
				else
				{
					lblStatus.Text = $"●  Done — {total} tags";
					lblStatus.ForeColor = Color.FromArgb(34, 163, 105);
				}
			}
			catch (Exception ex)
			{
				lblStatus.Text = "●  Error";
				lblStatus.ForeColor = Color.FromArgb(190, 45, 45);
				Msg.Show(ex.Message, "Parse Error",
					MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		// ── INPUT GUARD ──────────────────────────────────────────────────
		private bool RequireInput(string action)
		{
			if (!string.IsNullOrWhiteSpace(txtInput.Text)) return true;

			lblStatus.Text = "●  Input is empty";
			lblStatus.ForeColor = Color.FromArgb(190, 45, 45);
			Msg.Show(
				$"The input box is empty. Please paste or load EMV data before you {action}.",
				"Input Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
				lblStatus.Text = "●  File loaded";
				lblStatus.ForeColor = Color.FromArgb(58, 120, 210);
			}
		}

		// ── COPY ─────────────────────────────────────────────────────────
		private void BtnCopy_Click(object sender, EventArgs e)
		{
			if (!RequireInput("copy")) return;

			if (string.IsNullOrEmpty(txtOutput.Text))
			{
				lblStatus.Text = "●  Nothing to copy";
				lblStatus.ForeColor = Color.FromArgb(190, 45, 45);
				Msg.Show("There is no parsed output to copy. Click Parse first.",
					"Nothing to Copy", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			Clipboard.SetText(txtOutput.Text);
			lblStatus.Text = "●  Copied to clipboard";
			lblStatus.ForeColor = Color.FromArgb(34, 163, 105);
		}

		// ── SAVE ─────────────────────────────────────────────────────────
		private void BtnSave_Click(object sender, EventArgs e)
		{
			if (!RequireInput("save")) return;

			if (string.IsNullOrWhiteSpace(txtOutput.Text))
			{
				lblStatus.Text = "●  Nothing to save";
				lblStatus.ForeColor = Color.FromArgb(190, 45, 45);
				Msg.Show("There is no parsed output to save. Click Parse first.",
					"Nothing to Save", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
				lblStatus.Text = "●  Saved";
				lblStatus.ForeColor = Color.FromArgb(34, 163, 105);
			}
		}

		// ── CLEAR ────────────────────────────────────────────────────────
		private void BtnClear_Click(object sender, EventArgs e)
		{
			txtInput.Clear();
			txtOutput.Clear();
			ClearSearch();
			lblStatus.Text = "●  Ready";
			lblStatus.ForeColor = Color.FromArgb(34, 163, 105);
		}

		// ── SCREENS ──────────────────────────────────────────────────────
		// Each screen is a page of the headerless host; the Screens menu lists
		// them by group, ticks the open one, and the title bar names it.
		private void RegisterScreen(TabPage page, string group, string title, string description, Keys shortcut)
		{
			tabs.TabPages.Add(page);
			_screens.Add(new ScreenInfo { Page = page, Group = group, Title = title, Description = description, Shortcut = shortcut });
		}

		public IReadOnlyList<ScreenInfo> Screens => _screens;
		public string CurrentScreenTitle => lblScreenTitle?.Text ?? "";

		public void ShowScreen(string title)
		{
			var s = _screens.FirstOrDefault(x => x.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
			if (s != null) { tabs.SelectedTab = s.Page; ScreenChanged(); }
		}

		private ToolStripMenuItem BuildScreensMenu()
		{
			var menu = new ToolStripMenuItem("&Screens");
			string? group = null;
			// Grouped in the order each group first appears; screens keep their order within a group.
			var order = _screens.Select(x => x.Group).Distinct().ToList();
			foreach (var s in _screens.OrderBy(x => order.IndexOf(x.Group)))
			{
				if (s.Group != group)
				{
					if (group != null) menu.DropDownItems.Add(new ToolStripSeparator());
					menu.DropDownItems.Add(new ToolStripMenuItem(s.Group.ToUpperInvariant()) { Enabled = false, Font = new Font("Segoe UI", 8f, FontStyle.Bold) });
					group = s.Group;
				}
				var info = s;
				var item = new ToolStripMenuItem(s.Title) { ToolTipText = s.Description };
				if (s.Shortcut != Keys.None) item.ShortcutKeys = s.Shortcut;
				item.Click += (o, e) => { tabs.SelectedTab = info.Page; ScreenChanged(); };
				s.MenuItem = item;
				menu.DropDownItems.Add(item);
			}
			return menu;
		}

		private void ScreenChanged()
		{
			var current = _screens.FirstOrDefault(x => x.Page == tabs.SelectedTab);
			foreach (var s in _screens) if (s.MenuItem != null) s.MenuItem.Checked = s == current;
			if (current == null) return;
			lblScreenTitle.Text = current.Title;
			lblScreenDescription.Text = current.Description;
			Text = $"EMV TLV Parser — {current.Title}";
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
				.OfType<System.Reflection.AssemblyProductAttribute>().FirstOrDefault()?.Product ?? "EMV TLV Parser";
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
				lblSearchStatus.ForeColor = Color.FromArgb(100, 110, 130);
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
				lblSearchStatus.ForeColor = Color.FromArgb(180, 40, 40);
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
				txtOutput.SelectionColor = Color.FromArgb(30, 35, 45);
			}

			// Current match — orange + white text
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
			lblSearchStatus.ForeColor = Color.FromArgb(34, 130, 80);
		}

		// ── CLEAR SEARCH STATE ────────────────────────────────────────────
		private void ClearSearch()
		{
			_searchMatches.Clear();
			_searchIndex = -1;
			lblSearchStatus.Text = "";
			lblSearchStatus.ForeColor = Color.FromArgb(100, 110, 130);
			RestoreOutputColors();
		}

		// ── RESTORE ORIGINAL COLORED OUTPUT ──────────────────────────────
		private void RestoreOutputColors()
		{
			if (string.IsNullOrEmpty(txtInput.Text.Trim())) return;
			try
			{
				var parsed = _parser.ParseEmvData(txtInput.Text.Trim());
				if (parsed.Count > 0)
					_parser.FormatOutputColored(txtOutput, parsed);
			}
			catch { /* silently ignore during restore */ }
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