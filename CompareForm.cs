using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TLV_Parser
{
	public partial class CompareForm : UserControl
	{
		//private RichTextBox txtLeft;
		//private RichTextBox txtRight;
		//private Button btnBrowseLeft;
		//private Button btnBrowseRight;
		//private Button btnCompare;
		//private Button btnClear;
		//private Label lblSummary;

		private SyncedRichTextBox txtLeft;
		private SyncedRichTextBox txtRight;
		private Button btnBrowseLeft;
		private Button btnBrowseRight;
		private Button btnCompare;
		private Button btnClear;
		private Label lblSummary;

		// ── FIELDS ───────────────────────────────────────────────────────
		private List<DiffEntry> _lastDiff = new List<DiffEntry>();
		private int _lastFocusedLineLeft = -1;
		private int _lastFocusedLineRight = -1;

		// ── WIN32 — scroll a RichTextBox to a given line ─────────────────
		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, IntPtr lp);
		private const int EM_LINESCROLL = 0x00B6;
		private const int EM_GETFIRSTVISIBLELINE = 0x00CE;



		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref Point lParam);

	
		public CompareForm()
		{
			InitializeComponent();
		}
		// ── BROWSE HANDLERS ──────────────────────────────────────────────
		private void BtnBrowseLeft_Click(object sender, EventArgs e)
		{
			using var dlg = new OpenFileDialog { Filter = "All Files|*.*" };
			if (dlg.ShowDialog() == DialogResult.OK)
			{
				txtLeft.Text = File.ReadAllText(dlg.FileName);
				txtLeft.Tag = dlg.FileName;
			}
		}

		private void BtnBrowseRight_Click(object sender, EventArgs e)
		{
			using var dlg = new OpenFileDialog { Filter = "All Files|*.*" };
			if (dlg.ShowDialog() == DialogResult.OK)
			{
				txtRight.Text = File.ReadAllText(dlg.FileName);
				txtRight.Tag = dlg.FileName;
			}
		}

		// ── CLICK HANDLERS ───────────────────────────────────────────────
		private void TxtLeft_MouseClick(object sender, MouseEventArgs e)
		{
			if (_lastDiff.Count == 0) return;

			// Get the line number the user clicked in the LEFT box
			int charIndex = txtLeft.GetCharIndexFromPosition(e.Location);
			int clickedLine = txtLeft.GetLineFromCharIndex(charIndex);

			// Find a diff entry whose LEFT line matches
			var entry = _lastDiff.FirstOrDefault(d =>
				d.Kind != DiffKind.Equal && d.LeftIndex == clickedLine);

			if (entry == null) return;   // clicked an equal (unhighlighted) line

			// For Modified / Removed — jump RIGHT panel to RightIndex
			// For Removed (RightIndex == -1) — jump to closest right-side entry
			int targetLine = entry.RightIndex >= 0
				? entry.RightIndex
				: FindNearestRightLine(clickedLine);

			if (targetLine < 0) return;

			NavigateToLine(txtRight, targetLine);
			FlashLine(txtRight, targetLine, DiffSide.Right, entry.Kind);
		}

		private void TxtRight_MouseClick(object sender, MouseEventArgs e)
		{
			if (_lastDiff.Count == 0) return;

			int charIndex = txtRight.GetCharIndexFromPosition(e.Location);
			int clickedLine = txtRight.GetLineFromCharIndex(charIndex);

			var entry = _lastDiff.FirstOrDefault(d =>
				d.Kind != DiffKind.Equal && d.RightIndex == clickedLine);

			if (entry == null) return;

			int targetLine = entry.LeftIndex >= 0
				? entry.LeftIndex
				: FindNearestLeftLine(clickedLine);

			if (targetLine < 0) return;

			NavigateToLine(txtLeft, targetLine);
			FlashLine(txtLeft, targetLine, DiffSide.Left, entry.Kind);
		}

		// ── FIND NEAREST MATCH when one side has no direct counterpart ────
		private int FindNearestRightLine(int leftLine)
		{
			return _lastDiff
				.Where(d => d.RightIndex >= 0)
				.OrderBy(d => Math.Abs(d.LeftIndex - leftLine))
				.FirstOrDefault()?.RightIndex ?? -1;
		}

		private int FindNearestLeftLine(int rightLine)
		{
			return _lastDiff
				.Where(d => d.LeftIndex >= 0)
				.OrderBy(d => Math.Abs(d.RightIndex - rightLine))
				.FirstOrDefault()?.LeftIndex ?? -1;
		}

		// ── NAVIGATE: scroll so targetLine is vertically centred ──────────
		private void NavigateToLine(RichTextBox rtb, int targetLine)
		{
			if (targetLine < 0 || targetLine >= rtb.Lines.Length) return;

			int firstVisible = (int)SendMessage(
				rtb.Handle, EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero);

			int visibleLines = rtb.ClientSize.Height / TextRenderer.MeasureText("X", rtb.Font).Height;
			int desiredFirst = Math.Max(0, targetLine - visibleLines / 2);
			int delta = desiredFirst - firstVisible;

			if (delta != 0)
				SendMessage(rtb.Handle, EM_LINESCROLL, IntPtr.Zero, new IntPtr(delta));
		}

		// ── FLASH: briefly highlight the matched line in blue ─────────────
		// ── FLASH: blue pulse → restore original diff colour ─────────────
		private async void FlashLine(RichTextBox rtb, int lineIndex, DiffSide side, DiffKind kind)
		{
			if (lineIndex < 0 || lineIndex >= rtb.Lines.Length) return;

			int start = rtb.GetFirstCharIndexFromLine(lineIndex);
			int length = rtb.Lines[lineIndex].Length;
			if (length == 0) length = 1;

			// Flash ON — bright blue
			rtb.Select(start, length);
			rtb.SelectionBackColor = Theme.P.Accent;
			rtb.SelectionColor = Theme.IsDark ? Theme.P.Canvas : Color.White;
			rtb.Select(start + length, 0);

			await Task.Delay(700);

			// Restore — put back the correct diff colour for this line
			if (lineIndex < rtb.Lines.Length)
			{
				GetDiffColours(kind, side, out Color bg, out Color fg);
				rtb.Select(start, length);
				rtb.SelectionBackColor = bg;
				rtb.SelectionColor = fg;
				rtb.Select(start + length, 0);
			}
		}
		// ── COLOUR LOOKUP (shared with ApplyDiffHighlights) ───────────────
		private void GetDiffColours(DiffKind kind, DiffSide side, out Color bg, out Color fg)
		{
			bg = Theme.P.SurfaceSunken;
			fg = Theme.P.Ink;

			var state =
				kind == DiffKind.Modified ? Theme.Status.Warn :
				kind == DiffKind.Added && side == DiffSide.Right ? Theme.Status.Pass :
				kind == DiffKind.Removed && side == DiffSide.Left ? Theme.Status.Fail :
				(Theme.Status?)null;

			if (state is { } s) { bg = Theme.Bg(s); fg = Theme.Fg(s); }
		}

		// ── COMPARE ──────────────────────────────────────────────────────
		private void BtnCompare_Click(object sender, EventArgs e)
		{
			txtLeft.SuspendLayout();
			txtRight.SuspendLayout();

			ResetHighlights(txtLeft);
			ResetHighlights(txtRight);

			var leftLines = txtLeft.Lines;
			var rightLines = txtRight.Lines;

			if (leftLines.Length == 0 && rightLines.Length == 0)
			{
				Msg.Show("Both panels are empty. Please load or paste data first.",
					"Nothing to Compare", MessageBoxButtons.OK, MessageBoxIcon.Information);
				txtLeft.ResumeLayout();
				txtRight.ResumeLayout();
				return;
			}

			_lastDiff = ComputeDiff(leftLines, rightLines);

			ApplyDiffHighlights(txtLeft, _lastDiff, DiffSide.Left);
			ApplyDiffHighlights(txtRight, _lastDiff, DiffSide.Right);

			int changed = _lastDiff.Count(d => d.Kind == DiffKind.Modified);
			int added = _lastDiff.Count(d => d.Kind == DiffKind.Added);
			int removed = _lastDiff.Count(d => d.Kind == DiffKind.Removed);

			int total = changed + added + removed;
			lblSummary.Text = total == 0
				? "Files are identical — no differences found."
				: $"Summary:   {changed} modified     {added} added     {removed} removed";

			lblSummary.ForeColor = total == 0 ? Theme.Fg(Theme.Status.Pass) : Theme.P.Ink;

			txtLeft.ResumeLayout();
			txtRight.ResumeLayout();
		}

		// ── CLEAR ────────────────────────────────────────────────────────
		private void BtnClear_Click(object sender, EventArgs e)
		{
			txtLeft.Clear();
			txtRight.Clear();
			txtLeft.Tag = null;
			txtRight.Tag = null;
			_lastDiff = new List<DiffEntry>();
			lblSummary.Text = "No comparison run yet.";
			lblSummary.ForeColor = Theme.P.InkMuted;
		}

		// ── DIFF MODEL ───────────────────────────────────────────────────
		private enum DiffKind { Equal, Modified, Added, Removed }
		private enum DiffSide { Left, Right }

		private class DiffEntry
		{
			public DiffKind Kind { get; set; }
			public string LeftLine { get; set; }
			public string RightLine { get; set; }
			public int LeftIndex { get; set; }
			public int RightIndex { get; set; }
		}

		// ── LCS DIFF ─────────────────────────────────────────────────────
		private List<DiffEntry> ComputeDiff(string[] left, string[] right)
		{
			int m = left.Length, n = right.Length;

			var lcs = new int[m + 1, n + 1];
			for (int i = m - 1; i >= 0; i--)
				for (int j = n - 1; j >= 0; j--)
					lcs[i, j] = left[i].TrimEnd() == right[j].TrimEnd()
						? lcs[i + 1, j + 1] + 1
						: Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

			var result = new List<DiffEntry>();
			int li = 0, ri = 0, leftRow = 0, rightRow = 0;

			while (li < m || ri < n)
			{
				if (li < m && ri < n && left[li].TrimEnd() == right[ri].TrimEnd())
				{
					result.Add(new DiffEntry
					{
						Kind = DiffKind.Equal,
						LeftLine = left[li],
						RightLine = right[ri],
						LeftIndex = leftRow++,
						RightIndex = rightRow++
					});
					li++; ri++;
				}
				else if (ri < n && (li >= m || lcs[li, ri + 1] >= lcs[li + 1, ri]))
				{
					result.Add(new DiffEntry
					{
						Kind = DiffKind.Added,
						RightLine = right[ri],
						LeftIndex = -1,
						RightIndex = rightRow++
					});
					ri++;
				}
				else
				{
					result.Add(new DiffEntry
					{
						Kind = DiffKind.Removed,
						LeftLine = left[li],
						LeftIndex = leftRow++,
						RightIndex = -1
					});
					li++;
				}
			}

			// Pair adjacent Removed + Added → Modified
			var merged = new List<DiffEntry>();
			for (int i = 0; i < result.Count; i++)
			{
				if (i + 1 < result.Count
					&& result[i].Kind == DiffKind.Removed
					&& result[i + 1].Kind == DiffKind.Added)
				{
					merged.Add(new DiffEntry
					{
						Kind = DiffKind.Modified,
						LeftLine = result[i].LeftLine,
						RightLine = result[i + 1].RightLine,
						LeftIndex = result[i].LeftIndex,
						RightIndex = result[i + 1].RightIndex
					});
					i++;
				}
				else
				{
					merged.Add(result[i]);
				}
			}

			return merged;
		}

		// ── APPLY HIGHLIGHTS ─────────────────────────────────────────────
		private void ApplyDiffHighlights(RichTextBox rtb, List<DiffEntry> diff, DiffSide side)
		{
			foreach (var entry in diff)
			{
				if (entry.Kind == DiffKind.Equal) continue;
				if (entry.Kind == DiffKind.Added && side == DiffSide.Left) continue;
				if (entry.Kind == DiffKind.Removed && side == DiffSide.Right) continue;

				int lineIndex = side == DiffSide.Left ? entry.LeftIndex : entry.RightIndex;
				if (lineIndex < 0) continue;

				GetDiffColours(entry.Kind, side, out Color bg, out Color fg);
				HighlightLine(rtb, lineIndex, bg, fg);
			}
		}

		private void HighlightLine(RichTextBox rtb, int lineIndex, Color bg, Color fg)
		{
			if (lineIndex >= rtb.Lines.Length) return;

			int start = rtb.GetFirstCharIndexFromLine(lineIndex);
			int length = rtb.Lines[lineIndex].Length;
			if (length == 0) length = 1;

			rtb.Select(start, length);
			rtb.SelectionBackColor = bg;
			rtb.SelectionColor = fg;
			rtb.SelectionFont = new Font(rtb.Font, FontStyle.Regular);
			rtb.Select(start + length, 0);
		}

		private void ResetHighlights(RichTextBox rtb)
		{
			rtb.Select(0, rtb.TextLength);
			rtb.SelectionBackColor = Theme.P.SurfaceSunken;
			rtb.SelectionColor = Theme.P.Ink;
			rtb.Select(0, 0);
		}

		// Re-applies the plain and diff colours in the current palette, keeping the caret.
		private void RecolorPane(RichTextBox rtb, DiffSide side)
		{
			int caret = rtb.SelectionStart;
			rtb.SuspendLayout();
			ResetHighlights(rtb);
			if (_lastDiff.Count > 0) ApplyDiffHighlights(rtb, _lastDiff, side);
			rtb.Select(Math.Min(caret, rtb.TextLength), 0);
			rtb.ResumeLayout();
		}

		private void RecolorPanes()
		{
			if (txtLeft == null || txtRight == null) return;
			RecolorPane(txtLeft, DiffSide.Left);
			RecolorPane(txtRight, DiffSide.Right);
		}
	}
}


