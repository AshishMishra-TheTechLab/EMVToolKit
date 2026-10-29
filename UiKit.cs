using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TLV_Parser
{
	// ── SHARED DESIGN KIT ────────────────────────────────────────────────
	// One source for the look every screen uses. Colours come from Theme so a
	// light/dark switch repaints instead of restarting; sizes come from
	// Theme.H / Theme.S so density is tuned in one place.
	internal static class UiKit
	{
		// ── Tokens ───────────────────────────────────────────────────────
		// Kept under their original names so existing screens need no edits,
		// but now resolved per paint against the active palette.
		public static Color Canvas        => Theme.P.Canvas;
		public static Color CardBg        => Theme.P.Surface;
		public static Color BorderSubtle  => Theme.P.Line;
		public static Color BorderInput   => Theme.P.LineStrong;
		public static Color Primary       => Theme.P.Accent;
		public static Color PrimaryHover  => Theme.P.AccentHover;
		public static Color PrimaryPress  => Theme.P.AccentPress;
		public static Color Danger        => Theme.P.FailBar;
		public static Color TextPrimary   => Theme.P.Ink;
		public static Color TextSecondary => Theme.P.InkMuted;
		public static Color LabelCaption  => Theme.P.InkFaint;
		public static Color InputBg       => Theme.P.SurfaceRaised;
		public static Color DisabledBg    => Theme.P.SurfaceSunken;
		public static Color SelectionBg   => Theme.P.AccentSubtle;

		public static Color HoverFill => Theme.Mix(Theme.P.Surface, Theme.P.Accent, 0.06);
		public static Color PressFill => Theme.Mix(Theme.P.Surface, Theme.P.Accent, 0.14);

		// Inputs, dropdowns and buttons share this height so rows align.
		public const int ControlHeight = Theme.H.Default;

		// ── Painting helpers ─────────────────────────────────────────────
		// Gives a control rounded corners without a Region (which leaves jagged
		// edges): the control keeps its opaque fill and only the four corner
		// wedges are repainted in the colour showing behind it.
		public static void RoundCorners(Control c, int radius, Func<Color> outside, Func<Color>? border = null)
		{
			c.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.SmoothingMode = SmoothingMode.AntiAlias;
				using var path = Rounded(new Rectangle(0, 0, c.Width - 1, c.Height - 1), radius);
				var saved = g.Save();
				g.SetClip(new Rectangle(0, 0, c.Width, c.Height));
				using (var region = new Region(path)) g.ExcludeClip(region);
				g.Clear(outside());
				g.Restore(saved);
				if (border != null)
				{
					using var pen = new Pen(border(), 1);
					g.DrawPath(pen, path);
				}
			};
		}

		// Soft shadow for floating surfaces, where the caller owns the space
		// around the shape.
		public static void DropShadow(Graphics g, Rectangle r, int radius, int depth = 3)
		{
			g.SmoothingMode = SmoothingMode.AntiAlias;
			for (int i = depth; i >= 1; i--)
			{
				var rect = new Rectangle(r.X - i, r.Y - i + 1, r.Width + i * 2, r.Height + i * 2);
				using var path = Rounded(rect, radius + i);
				using var pen = new Pen(Color.FromArgb(Theme.IsDark ? 26 : Math.Max(2, 14 - i * 3), 0, 0, 0), 1);
				g.DrawPath(pen, path);
			}
		}

		// ── Cards ────────────────────────────────────────────────────────
		// A single surface: rounded, hairline border, and a slightly weighted
		// bottom edge in place of a drop shadow so it still reads as raised
		// when cards sit edge to edge.
		public static Panel Card()
		{
			var card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.P.Surface, Margin = new Padding(0) };
			Themed(card, c => c.BackColor = Theme.P.Surface);
			card.Paint += (s, e) =>
			{
				e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
				using var edge = new Pen(Theme.Mix(Theme.P.Line, Theme.P.Ink, 0.10), 1);
				e.Graphics.DrawLine(edge, Theme.R.Card, card.Height - 1, card.Width - Theme.R.Card, card.Height - 1);
			};
			RoundCorners(card, Theme.R.Card, () => EffectiveBack(card), () => Theme.P.Line);
			return card;
		}

		// Card with a caption row and an optional slot for icon actions on the
		// right, replacing the loose caption label every screen placed itself
		// and the accent stripe that used to run across every card.
		public static Panel SectionCard(string caption, out Panel body, params Control[] actions)
		{
			var card = Card();
			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				BackColor = Color.Transparent,
				Margin = new Padding(0)
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

			var head = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(Theme.S.Lg, 0, Theme.S.Sm, 0) };
			if (actions.Length > 0)
			{
				var bar = new FlowLayoutPanel
				{
					Dock = DockStyle.Right,
					FlowDirection = FlowDirection.RightToLeft,
					AutoSize = true,
					WrapContents = false,
					BackColor = Color.Transparent,
					Padding = new Padding(0, 3, 0, 3)
				};
				foreach (var a in actions) bar.Controls.Add(a);
				head.Controls.Add(bar);
			}
			var title = SectionCaption(caption);
			title.Dock = DockStyle.Fill;
			head.Controls.Add(title);
			head.Paint += (s, e) =>
			{
				using var pen = new Pen(Theme.P.Line, 1);
				e.Graphics.DrawLine(pen, Theme.S.Md, head.Height - 1, head.Width - Theme.S.Md, head.Height - 1);
			};

			body = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(Theme.S.Lg, Theme.S.Md, Theme.S.Lg, Theme.S.Lg) };
			layout.Controls.Add(head, 0, 0);
			layout.Controls.Add(body, 0, 1);
			card.Controls.Add(layout);
			return card;
		}

		public static Label SectionCaption(string text)
		{
			var lbl = new Label
			{
				Text = Spaced(text.ToUpperInvariant()),
				Font = UiFonts.Caption,
				ForeColor = Theme.P.InkFaint,
				TextAlign = ContentAlignment.MiddleLeft,
				BackColor = Color.Transparent,
				AutoSize = false,
				Height = 26
			};
			Themed(lbl, c => c.ForeColor = Theme.P.InkFaint);
			return lbl;
		}

		// Captions read as labels rather than words when letter-spaced; GDI has
		// no tracking so a hair space is inserted between characters.
		public static string Spaced(string s) => string.Join("\u200A", s.ToCharArray());

		// Tabs drawn by us: the selected tab carries an accent underline and
		// semibold text rather than a filled block, which is quieter beside
		// the nav rail.
		public static void StyleTabs(TabControl tabs)
		{
			int hover = -1;
			tabs.MouseMove += (s, e) =>
			{
				int h = -1;
				for (int i = 0; i < tabs.TabCount; i++) if (tabs.GetTabRect(i).Contains(e.Location)) h = i;
				if (h != hover) { hover = h; tabs.Invalidate(); }
			};
			tabs.MouseLeave += (s, e) => { hover = -1; tabs.Invalidate(); };
			tabs.DrawItem += (s, e) =>
			{
				var g = e.Graphics;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
				var rect = e.Bounds;
				bool selected = e.Index == tabs.SelectedIndex;
				bool hot = e.Index == hover && !selected;
				var fill = hot ? Theme.P.AccentSubtle : Theme.P.Surface;
				var text = selected ? Theme.P.Accent : Theme.P.InkMuted;
				using (var b = new SolidBrush(fill)) g.FillRectangle(b, rect);
				if (selected)
					using (var b = new SolidBrush(Theme.P.Accent)) g.FillRectangle(b, rect.X, rect.Bottom - 3, rect.Width, 3);
				TextRenderer.DrawText(g, tabs.TabPages[e.Index].Text.Trim(), selected ? UiFonts.BodyStrong : UiFonts.Body, rect, text,
					TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			};
			tabs.SelectedIndexChanged += (s, e) => tabs.Invalidate();
		}

		// Read-only output area: caption row above a recessed monospace well.
		public static Panel OutputCard(string caption, out RichTextBox output)
		{
			output = MonoOutput();
			var card = SectionCard(caption, out var body);
			body.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);
			body.Controls.Add(Sunken(output));
			return card;
		}

		public static RichTextBox MonoOutput()
		{
			var output = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = UiFonts.Mono,
				BackColor = Theme.P.SurfaceSunken,
				ForeColor = Theme.P.Ink,
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = false,
				ScrollBars = RichTextBoxScrollBars.Both
			};
			Themed(output, c => { c.BackColor = Theme.P.SurfaceSunken; c.ForeColor = Theme.P.Ink; });
			return output;
		}

		// Recessed, rounded well for code, traces, lists and trees.
		public static Panel Sunken(Control inner, int padding = Theme.S.Md)
		{
			var wrap = new Panel
			{
				Dock = DockStyle.Fill,
				BackColor = Theme.P.SurfaceSunken,
				Padding = new Padding(padding),
				Margin = new Padding(0)
			};
			Themed(wrap, c => c.BackColor = Theme.P.SurfaceSunken);
			RoundCorners(wrap, Theme.R.Input, () => EffectiveBack(wrap), () => Theme.P.Line);
			inner.Dock = DockStyle.Fill;
			wrap.Controls.Add(inner);
			return wrap;
		}

		// ── Form scaffold ────────────────────────────────────────────────
		// A scrolling, single-column stack that fills a card. Rows are added
		// with AddRow and size themselves.
		public static TableLayoutPanel FormStack(Control card)
		{
			var scroller = new Panel
			{
				Dock = DockStyle.Fill,
				AutoScroll = true,
				BackColor = Color.Transparent,
				Padding = new Padding(1)   // keep the card border visible
			};
			var stack = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				ColumnCount = 1,
				BackColor = Color.Transparent,
				Padding = new Padding(Theme.S.Xl, Theme.S.Lg, Theme.S.Xl, Theme.S.Md)
			};
			stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			scroller.Controls.Add(stack);
			card.Controls.Add(scroller);
			return stack;
		}

		public static void AddRow(TableLayoutPanel stack, Control c)
		{
			stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			stack.Controls.Add(c, 0, stack.RowCount);
			stack.RowCount++;
		}

		// Caption plus the one-line description that used to be discarded.
		public static void AddHeader(TableLayoutPanel stack, string caption, string description)
		{
			var title = SectionCaption(caption);
			title.AutoSize = true;
			title.Margin = new Padding(0, 0, 0, string.IsNullOrEmpty(description) ? Theme.S.Md : 2);
			AddRow(stack, title);

			if (string.IsNullOrEmpty(description)) return;
			var hint = Hint(description);
			hint.Margin = new Padding(0, 0, 0, Theme.S.Md);
			stack.SizeChanged += (s, e) => hint.MaximumSize = new Size(Math.Max(80, stack.Width - Theme.S.Xxl), 0);
			AddRow(stack, hint);
		}

		public static Label Hint(string text)
		{
			var lbl = new Label
			{
				Text = text,
				AutoSize = true,
				Font = UiFonts.Micro,
				ForeColor = Theme.P.InkMuted,
				BackColor = Color.Transparent,
				Margin = new Padding(1, 5, 0, 0)
			};
			Themed(lbl, c => c.ForeColor = Theme.P.InkMuted);
			return lbl;
		}

		public static Panel Divider()
		{
			var d = new Panel
			{
				Dock = DockStyle.Top,
				Height = 1,
				BackColor = Theme.P.Line,
				Margin = new Padding(0, Theme.S.Xs, 0, Theme.S.Lg)
			};
			Themed(d, c => c.BackColor = Theme.P.Line);
			return d;
		}

		public static FlowLayoutPanel ButtonRow(params Button[] buttons)
		{
			var row = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = true,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				BackColor = Color.Transparent,
				Margin = new Padding(0)
			};
			foreach (var b in buttons)
			{
				b.Margin = new Padding(0, 0, Theme.S.Md, Theme.S.Sm);
				row.Controls.Add(b);
			}
			return row;
		}

		// A nested stack: lets one card hold several groups of rows that are
		// shown or hidden together (see Segmented).
		public static TableLayoutPanel SubStack()
		{
			var sub = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				ColumnCount = 1,
				BackColor = Color.Transparent,
				Margin = new Padding(0)
			};
			sub.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			return sub;
		}

		// ── Segmented control ────────────────────────────────────────────
		// A recessed track with one raised, accented segment. Painted as a
		// whole so the rounded ends and the segment insets line up.
		public static Control Segmented(string[] options, Action<int> onChange, out Action<int> select)
		{
			int active = 0, hover = -1;
			var bar = new PaintedPanel
			{
				Dock = DockStyle.Top,
				Height = Theme.H.Default,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 0, 0, Theme.S.Md),
				Cursor = Cursors.Hand
			};

			Rectangle SegRect(int i)
			{
				int w = bar.Width / options.Length;
				int right = i == options.Length - 1 ? bar.Width : (i + 1) * w;
				return new Rectangle(i * w, 0, right - i * w, bar.Height);
			}

			int HitTest(Point p)
			{
				for (int i = 0; i < options.Length; i++) if (SegRect(i).Contains(p)) return i;
				return -1;
			}

			bar.MouseMove += (s, e) => { int h = HitTest(e.Location); if (h != hover) { hover = h; bar.Invalidate(); } };
			bar.MouseLeave += (s, e) => { hover = -1; bar.Invalidate(); };
			bar.MouseClick += (s, e) =>
			{
				int i = HitTest(e.Location);
				if (i < 0 || i == active) return;
				active = i; bar.Invalidate(); onChange(i);
			};
			bar.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
				g.Clear(EffectiveBack(bar));
				using (var track = Rounded(new Rectangle(0, 0, bar.Width - 1, bar.Height - 1), Theme.R.Button))
				{
					using var b = new SolidBrush(Theme.P.SurfaceSunken);
					g.FillPath(b, track);
					using var p = new Pen(Theme.P.LineStrong, 1);
					g.DrawPath(p, track);
				}
				for (int i = 0; i < options.Length; i++)
				{
					var r = SegRect(i);
					bool on = i == active;
					if (on || i == hover)
					{
						var fill = Rectangle.Inflate(r, -3, -3);
						if (fill.Width > 2 && fill.Height > 2)
						{
							using var path = Rounded(fill, Math.Max(1, Theme.R.Button - 2));
							using var b = new SolidBrush(on ? Theme.P.Accent : Theme.Mix(Theme.P.SurfaceSunken, Theme.P.Accent, 0.10));
							g.FillPath(b, path);
						}
					}
					TextRenderer.DrawText(g, options[i], on ? UiFonts.BodyStrong : UiFonts.Body, r,
						on ? (Theme.IsDark ? Theme.P.Canvas : Color.White) : Theme.P.InkMuted,
						TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
				}
			};
			Themed(bar, c => c.Invalidate());
			bar.Resize += (s, e) => bar.Invalidate();

			select = i => { active = Math.Clamp(i, 0, options.Length - 1); bar.Invalidate(); onChange(active); };
			return bar;
		}

		// ── Field blocks ─────────────────────────────────────────────────
		public static Label FieldLabel(string text)
		{
			var lbl = new Label
			{
				Text = text,
				AutoSize = true,
				Font = UiFonts.BodyStrong,
				ForeColor = Theme.P.Ink,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 0, 0, Theme.S.Xs + 2)
			};
			Themed(lbl, c => c.ForeColor = Theme.P.Ink);
			return lbl;
		}

		public static TextBox Field(string placeholder, int maxLength)
		{
			var tb = new TextBox
			{
				Font = UiFonts.Mono,
				BackColor = Theme.P.SurfaceRaised,
				ForeColor = Theme.P.Ink,
				BorderStyle = BorderStyle.None,
				PlaceholderText = placeholder,
				MaxLength = maxLength,
				Margin = new Padding(0)
			};
			Themed(tb, c => { c.BackColor = c.Enabled ? Theme.P.SurfaceRaised : Theme.P.SurfaceSunken; c.ForeColor = Theme.P.Ink; });
			return tb;
		}

		// Label, input and the helper line under it.
		public static Control FieldBlock(Label label, Control input, string hint)
		{
			var block = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				ColumnCount = 1,
				RowCount = 3,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 0, 0, 12)
			};
			block.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			for (int i = 0; i < 3; i++) block.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			block.Controls.Add(label, 0, 0);
			block.Controls.Add(input, 0, 1);

			if (!string.IsNullOrEmpty(hint))
			{
				var hintLabel = Hint(hint);
				// Wrap the helper text to the block width instead of clipping it.
				block.SizeChanged += (s, e) =>
					hintLabel.MaximumSize = new Size(Math.Max(60, block.Width - Theme.S.Xs), 0);
				block.Controls.Add(hintLabel, 0, 2);
			}
			return block;
		}

		// Two field blocks side by side, for short values.
		public static Control TwoColumns(Control left, Control right, float leftPercent = 50f)
		{
			var row = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				ColumnCount = 2,
				RowCount = 1,
				BackColor = Color.Transparent,
				Margin = new Padding(0)
			};
			row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, leftPercent));
			row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f - leftPercent));
			row.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			left.Margin  = new Padding(0, 0, Theme.S.Sm, left.Margin.Bottom);
			right.Margin = new Padding(Theme.S.Sm, 0, 0, right.Margin.Bottom);
			left.Dock = DockStyle.Fill;
			right.Dock = DockStyle.Fill;
			row.Controls.Add(left, 0, 0);
			row.Controls.Add(right, 1, 0);
			return row;
		}

		// Three short field blocks on one row.
		public static Control ThreeColumns(Control a, Control b, Control c)
		{
			var row = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				ColumnCount = 3,
				RowCount = 1,
				BackColor = Color.Transparent,
				Margin = new Padding(0)
			};
			for (int i = 0; i < 3; i++) row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3f));
			row.RowStyles.Add(new RowStyle(SizeType.AutoSize));

			a.Margin = new Padding(0, 0, Theme.S.Xs + 2, a.Margin.Bottom);
			b.Margin = new Padding(Theme.S.Xs + 2, 0, Theme.S.Xs + 2, b.Margin.Bottom);
			c.Margin = new Padding(Theme.S.Xs + 2, 0, 0, c.Margin.Bottom);
			foreach (var x in new[] { a, b, c }) x.Dock = DockStyle.Fill;
			row.Controls.Add(a, 0, 0);
			row.Controls.Add(b, 1, 0);
			row.Controls.Add(c, 2, 0);
			return row;
		}

		// ── Input shell ──────────────────────────────────────────────────
		// Rounded bordered shell around a borderless TextBox. Single-line boxes
		// are vertically centred; multi-line boxes fill the shell. Focus raises
		// a two pixel accent ring, an invalid field turns red, and the shell
		// dims when disabled.
		public static Panel InputShell(TextBox inner, int height = ControlHeight)
		{
			var shell = new Panel
			{
				Dock = DockStyle.Top,
				Height = height,
				BackColor = Theme.P.SurfaceRaised,
				Margin = new Padding(0),
				Cursor = Cursors.IBeam
			};

			void Place()
			{
				int pad = Theme.S.Md;
				if (inner.Multiline)
					inner.SetBounds(pad, Theme.S.Sm, Math.Max(10, shell.Width - pad * 2), Math.Max(10, shell.Height - Theme.S.Lg));
				else
				{
					int h = inner.PreferredHeight;
					inner.SetBounds(pad, Math.Max(1, (shell.Height - h) / 2), Math.Max(10, shell.Width - pad * 2), h);
				}
			}

			void ApplyEnabled()
			{
				Color bg = inner.Enabled ? Theme.P.SurfaceRaised : Theme.P.SurfaceSunken;
				shell.BackColor = bg;
				inner.BackColor = bg;
				inner.ForeColor = Theme.P.Ink;
				shell.Cursor = inner.Enabled ? Cursors.IBeam : Cursors.Default;
				shell.Invalidate();
			}

			inner.Dock = DockStyle.None;
			inner.Anchor = AnchorStyles.Left | AnchorStyles.Top;
			shell.Controls.Add(inner);
			shell.Resize += (s, e) => { Place(); shell.Invalidate(); };
			shell.HandleCreated += (s, e) => { Place(); ApplyEnabled(); };
			shell.Click += (s, e) => { if (inner.Enabled) inner.Focus(); };

			inner.Enter += (s, e) => shell.Invalidate();
			inner.Leave += (s, e) => shell.Invalidate();
			inner.EnabledChanged += (s, e) => ApplyEnabled();
			Themed(shell, c => ApplyEnabled());

			shell.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.SmoothingMode = SmoothingMode.AntiAlias;
				using var path = Rounded(new Rectangle(0, 0, shell.Width - 1, shell.Height - 1), Theme.R.Input);
				var saved = g.Save();
				g.SetClip(new Rectangle(0, 0, shell.Width, shell.Height));
				using (var region = new Region(path)) g.ExcludeClip(region);
				g.Clear(EffectiveBack(shell));
				g.Restore(saved);

				bool invalid = IsInvalid(shell);
				bool focused = inner.Focused && !inner.ReadOnly;
				var border = invalid ? Theme.P.FailBar : focused ? Theme.P.AccentRing : Theme.P.LineStrong;
				using var pen = new Pen(border, focused || invalid ? 2 : 1);
				g.DrawPath(pen, path);
			};
			return shell;
		}

		// Fields that fail validation outline in red instead of raising a dialog.
		private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> _invalid = new();
		private static bool IsInvalid(Control c) => _invalid.TryGetValue(c, out _);

		public static void SetInvalid(Control shell, bool invalid)
		{
			_invalid.Remove(shell);
			if (invalid) _invalid.Add(shell, new object());
			shell.Invalidate();
		}

		// ── File picker ──────────────────────────────────────────────────
		// Read-only path field. Long paths scroll to the end so the file name
		// stays visible; the full path is available as a tooltip.
		public static TextBox PathField(string placeholder, ToolTip tips)
		{
			var tb = Field(placeholder, maxLength: 32767);
			tb.ReadOnly = true;
			tb.Font = UiFonts.Body;
			tb.TabStop = false;
			tb.TextChanged += (s, e) =>
			{
				tips?.SetToolTip(tb, tb.Text);
				tb.SelectionStart = tb.TextLength;
				tb.ScrollToCaret();
			};
			return tb;
		}

		public static Button BrowseButton() => GhostButton("Browse…", 100);

		// Path box + Browse button on one baseline, same height.
		public static Control PickerRow(TextBox pathBox, Button browse)
		{
			var row = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				Height = ControlHeight,
				ColumnCount = 2,
				RowCount = 1,
				BackColor = Color.Transparent,
				Margin = new Padding(0)
			};
			row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, browse.Width + Theme.S.Sm));
			row.RowStyles.Add(new RowStyle(SizeType.Absolute, ControlHeight));

			var shell = InputShell(pathBox);
			shell.Dock = DockStyle.Fill;
			browse.Dock = DockStyle.Fill;
			browse.Margin = new Padding(Theme.S.Sm, 0, 0, 0);

			row.Controls.Add(shell, 0, 0);
			row.Controls.Add(browse, 1, 0);
			return row;
		}

		// Hides a status link while it is empty so it reserves no space.
		public static void CollapseWhenEmpty(Control c)
		{
			c.Visible = !string.IsNullOrEmpty(c.Text);
			c.TextChanged += (s, e) => c.Visible = !string.IsNullOrEmpty(c.Text);
		}

		// Saved-path link shown under the action buttons.
		public static LinkLabel SavedPathLink()
		{
			var link = new LinkLabel
			{
				Text = "",
				Dock = DockStyle.Top,
				Height = 26,
				Font = UiFonts.Body,
				LinkBehavior = LinkBehavior.HoverUnderline,
				TextAlign = ContentAlignment.MiddleLeft,
				AutoEllipsis = true,
				BackColor = Color.Transparent,
				Margin = new Padding(0, Theme.S.Sm, 0, 0)
			};
			Themed(link, c =>
			{
				var l = (LinkLabel)c;
				l.LinkColor = Theme.P.Accent;
				l.ActiveLinkColor = Theme.P.AccentPress;
				l.VisitedLinkColor = Theme.P.Accent;
			});
			CollapseWhenEmpty(link);
			return link;
		}

		// ── Legend ───────────────────────────────────────────────────────
		// A colour swatch with a plain caption. Deliberately not button-shaped:
		// it explains highlight colours and is not clickable.
		public static Control LegendItem(string text, Color swatch, Color swatchBorder)
		{
			var item = new FlowLayoutPanel
			{
				AutoSize = true,
				AutoSizeMode = AutoSizeMode.GrowAndShrink,
				FlowDirection = FlowDirection.LeftToRight,
				WrapContents = false,
				BackColor = Color.Transparent,
				Margin = new Padding(Theme.S.Lg, 0, 0, 0)
			};
			var box = new Panel
			{
				Width = 14,
				Height = 14,
				BackColor = swatch,
				Margin = new Padding(0, (ControlHeight - 14) / 2, Theme.S.Xs + 2, 0)
			};
			box.Paint += (s, e) =>
			{
				e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
				using var path = Rounded(new Rectangle(0, 0, box.Width - 1, box.Height - 1), 4);
				using var pen = new Pen(swatchBorder, 1);
				e.Graphics.DrawPath(pen, path);
			};
			var caption = new Label
			{
				Text = text,
				AutoSize = true,
				Font = UiFonts.Body,
				ForeColor = Theme.P.InkMuted,
				BackColor = Color.Transparent,
				Margin = new Padding(0, (ControlHeight - 17) / 2, 0, 0)
			};
			Themed(caption, c => c.ForeColor = Theme.P.InkMuted);
			item.Controls.Add(box);
			item.Controls.Add(caption);
			return item;
		}

		// ── Dropdown ─────────────────────────────────────────────────────
		// Owner-drawn so it is ControlHeight tall. Use with ComboShell.
		public static ComboBox Dropdown()
		{
			var combo = new ComboBox
			{
				DropDownStyle = ComboBoxStyle.DropDownList,
				DrawMode = DrawMode.OwnerDrawFixed,
				ItemHeight = ControlHeight - 6,   // combo height = ItemHeight + 6
				Font = UiFonts.Body,
				FlatStyle = FlatStyle.Flat,
				BackColor = Theme.P.SurfaceRaised,
				ForeColor = Theme.P.Ink,
				Margin = new Padding(0),
				IntegralHeight = false,
				MaxDropDownItems = 10
			};
			Themed(combo, c => { c.BackColor = Theme.P.SurfaceRaised; c.ForeColor = Theme.P.Ink; });
			combo.DrawItem += (sender, e) =>
			{
				bool selected = (e.State & DrawItemState.Selected) != 0
								&& (e.State & DrawItemState.ComboBoxEdit) == 0;
				using (var bg = new SolidBrush(selected ? Theme.P.AccentSubtle : Theme.P.SurfaceRaised))
					e.Graphics.FillRectangle(bg, e.Bounds);
				if (selected)
					using (var bar = new SolidBrush(Theme.P.Accent))
						e.Graphics.FillRectangle(bar, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
				if (e.Index < 0) return;

				string text = combo.Items[e.Index]?.ToString() ?? "";
				// A leading "-- Select --" entry reads as a prompt, not a value.
				bool isPlaceholder = e.Index == 0 && text.StartsWith("--");
				var bounds = new Rectangle(e.Bounds.X + Theme.S.Md, e.Bounds.Y, e.Bounds.Width - Theme.S.Md, e.Bounds.Height);
				TextRenderer.DrawText(e.Graphics, text, combo.Font, bounds,
					isPlaceholder ? Theme.P.InkFaint : Theme.P.Ink,
					TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
			};
			return combo;
		}

		// The flat ComboBox paints its own 1px border. Host it one pixel outside
		// a clipping panel so that border is cut off, and let the outer panel
		// supply the rounded border and the focus ring the inputs use.
		public static Control ComboShell(ComboBox combo)
		{
			var outer = new Panel
			{
				Dock = DockStyle.Top,
				Height = ControlHeight,
				BackColor = Theme.P.SurfaceRaised,
				Padding = new Padding(2),
				Margin = new Padding(0)
			};
			var clip = new Panel { Dock = DockStyle.Fill, BackColor = Theme.P.SurfaceRaised, Margin = new Padding(0) };
			bool focused = false;

			combo.Dock = DockStyle.None;
			combo.Anchor = AnchorStyles.Left | AnchorStyles.Top;
			void Fit() => combo.SetBounds(-1, -1, clip.Width + 2, combo.Height);
			clip.Resize += (s, e) => Fit();
			clip.HandleCreated += (s, e) => Fit();

			combo.Enter += (s, e) => { focused = true; outer.Invalidate(); };
			combo.Leave += (s, e) => { focused = false; outer.Invalidate(); };

			outer.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.SmoothingMode = SmoothingMode.AntiAlias;
				using var path = Rounded(new Rectangle(0, 0, outer.Width - 1, outer.Height - 1), Theme.R.Input);
				var saved = g.Save();
				g.SetClip(new Rectangle(0, 0, outer.Width, outer.Height));
				using (var region = new Region(path)) g.ExcludeClip(region);
				g.Clear(EffectiveBack(outer));
				g.Restore(saved);
				using var pen = new Pen(focused ? Theme.P.AccentRing : Theme.P.LineStrong, focused ? 2 : 1);
				g.DrawPath(pen, path);
			};
			Themed(outer, c => { c.BackColor = Theme.P.SurfaceRaised; clip.BackColor = Theme.P.SurfaceRaised; });

			clip.Controls.Add(combo);
			outer.Controls.Add(clip);
			return outer;
		}

		// ── Buttons ──────────────────────────────────────────────────────
		// Rounded-corner path, shared by buttons, pills, chips and cards.
		public static GraphicsPath Rounded(Rectangle r, int radius)
		{
			var path = new GraphicsPath();
			if (radius <= 0) { path.AddRectangle(r); return path; }
			int d = radius * 2;
			path.AddArc(r.X, r.Y, d, d, 180, 90);
			path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
			path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
			path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
			path.CloseFigure();
			return path;
		}

		// The colour that shows through behind a control, for corner wedges.
		public static Color EffectiveBack(Control c)
		{
			for (var p = c.Parent; p != null; p = p.Parent) if (p.BackColor.A == 255) return p.BackColor;
			return Theme.P.Surface;
		}

		public enum ButtonVariant { Primary, Secondary, Subtle, Danger }

		// Buttons paint themselves: rounded corners, hover and pressed shades,
		// a border for the secondary style, and a focus ring for keyboard use.
		// Colours resolve inside the handler so a theme switch repaints.
		private static void PaintButton(Button btn, ButtonVariant variant, Func<Color>? accent = null)
		{
			bool hover = false, down = false;
			btn.MouseEnter += (s, e) => { hover = true; btn.Invalidate(); };
			btn.MouseLeave += (s, e) => { hover = false; down = false; btn.Invalidate(); };
			btn.MouseDown += (s, e) => { down = true; btn.Invalidate(); };
			btn.MouseUp += (s, e) => { down = false; btn.Invalidate(); };
			btn.EnabledChanged += (s, e) => btn.Invalidate();
			btn.GotFocus += (s, e) => btn.Invalidate();
			btn.LostFocus += (s, e) => btn.Invalidate();
			Themed(btn, c => c.Invalidate());

			btn.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.Clear(EffectiveBack(btn));
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

				var tint = accent?.Invoke() ?? Theme.P.Accent;
				Color fill, text; Color? border = null;
				switch (variant)
				{
					case ButtonVariant.Primary:
						fill = down ? Theme.P.AccentPress : hover ? Theme.P.AccentHover : tint;
						text = Theme.IsDark ? Theme.P.Canvas : Color.White;
						break;
					case ButtonVariant.Danger:
						fill = down ? Theme.Mix(tint, Color.Black, 0.2) : hover ? Theme.Mix(tint, Color.White, 0.1) : tint;
						text = Theme.IsDark ? Theme.P.Canvas : Color.White;
						break;
					case ButtonVariant.Subtle:
						fill = down ? PressFill : hover ? HoverFill : EffectiveBack(btn);
						text = hover ? tint : Theme.P.InkMuted;
						break;
					default:
						fill = down ? PressFill : hover ? HoverFill : Theme.P.Surface;
						text = tint;
						border = hover ? tint : Theme.P.LineStrong;
						break;
				}

				var rect = new Rectangle(0, 0, btn.Width - 1, btn.Height - 1);
				if (!btn.Enabled)
				{
					fill = Theme.P.SurfaceSunken;
					text = Theme.P.InkFaint;
					if (border != null) border = Theme.P.Line;
				}
				using var path = Rounded(rect, Theme.R.Button);
				using (var b = new SolidBrush(fill)) g.FillPath(b, path);
				if (border != null) using (var p = new Pen(border.Value, 1)) g.DrawPath(p, path);

				if (btn.Focused && btn.Enabled)
				{
					using var rp = Rounded(Rectangle.Inflate(rect, -3, -3), Math.Max(1, Theme.R.Button - 2));
					using var pen = new Pen(Color.FromArgb(150, Theme.P.AccentRing), 2);
					g.DrawPath(pen, rp);
				}

				if (btn.Tag is ButtonIcon icon && UiFonts.HasIconFont)
				{
					var glyphFont = UiFonts.Icon(12f);
					var glyphSize = TextRenderer.MeasureText(g, icon.Glyph, glyphFont, Size.Empty, TextFormatFlags.NoPadding);
					var labelSize = TextRenderer.MeasureText(g, btn.Text, btn.Font, Size.Empty, TextFormatFlags.NoPadding);
					int gap = Theme.S.Sm;
					int total = glyphSize.Width + gap + labelSize.Width;
					int x = Math.Max(Theme.S.Sm, (btn.Width - total) / 2);
					TextRenderer.DrawText(g, icon.Glyph, glyphFont, new Rectangle(x, 0, glyphSize.Width, btn.Height), text,
						TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
					TextRenderer.DrawText(g, btn.Text, btn.Font, new Rectangle(x + glyphSize.Width + gap, 0, Math.Max(1, btn.Width - x - glyphSize.Width - gap - Theme.S.Sm), btn.Height), text,
						TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
				}
				else
				{
					TextRenderer.DrawText(g, btn.Text, btn.Font, btn.ClientRectangle, text,
						TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
				}
			};
		}

		private sealed record ButtonIcon(string Glyph);

		private static Button WithIcon(Button button, string glyph, string? tooltip = null, ToolTip? tips = null)
		{
			button.Tag = new ButtonIcon(glyph);
			if (!string.IsNullOrWhiteSpace(tooltip)) tips?.SetToolTip(button, tooltip);
			button.Invalidate();
			return button;
		}

		private static Button BaseButton(string text, int width, int height)
		{
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = height,
				FlatStyle = FlatStyle.Flat,
				Font = UiFonts.BodyStrong,
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, Theme.S.Md, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 0;
			return btn;
		}

		public static Button PrimaryButton(string text, int width)
		{
			var btn = BaseButton(text, width, ControlHeight);
			PaintButton(btn, ButtonVariant.Primary);
			return btn;
		}

		public static Button PrimaryButton(string text, int width, string glyph, string? tooltip = null, ToolTip? tips = null)
			=> WithIcon(PrimaryButton(text, width), glyph, tooltip, tips);

		// The accent argument keeps its old meaning: pass Danger for a
		// destructive outline button.
		public static Button GhostButton(string text, int width, Color? accent = null)
		{
			var btn = BaseButton(text, width, ControlHeight);
			bool danger = accent.HasValue && accent.Value.ToArgb() == Theme.P.FailBar.ToArgb();
			PaintButton(btn, ButtonVariant.Secondary, danger ? () => Theme.P.FailBar : () => Theme.P.Accent);
			return btn;
		}

		public static Button GhostButton(string text, int width, string glyph, string? tooltip = null, ToolTip? tips = null, Color? accent = null)
			=> WithIcon(GhostButton(text, width, accent), glyph, tooltip, tips);

		public static Button SubtleButton(string text, int width)
		{
			var btn = BaseButton(text, width, Theme.H.Compact);
			btn.Font = UiFonts.Body;
			PaintButton(btn, ButtonVariant.Subtle);
			return btn;
		}

		public static Button DangerButton(string text, int width)
		{
			var btn = BaseButton(text, width, ControlHeight);
			PaintButton(btn, ButtonVariant.Danger, () => Theme.P.FailBar);
			return btn;
		}

		public static Button DangerButton(string text, int width, string glyph, string? tooltip = null, ToolTip? tips = null)
			=> WithIcon(DangerButton(text, width), glyph, tooltip, tips);

		// Square icon-only button for card headers and toolbars. Falls back to
		// a labelled button when the Windows glyph font is missing.
		public static Button IconButton(string glyph, string tooltip, ToolTip? tips = null)
		{
			var btn = BaseButton(Glyph.Safe(glyph), 30, 30);
			btn.Font = UiFonts.Icon(12f);
			btn.Margin = new Padding(2, 0, 2, 0);
			if (string.IsNullOrEmpty(btn.Text)) { btn.Text = tooltip; btn.Width = 76; btn.Font = UiFonts.Micro; }
			PaintButton(btn, ButtonVariant.Subtle);
			tips?.SetToolTip(btn, tooltip);
			return btn;
		}

		// Buttons that share one row at fixed proportions, so they never wrap
		// onto a second line however narrow the pane gets.
		public static TableLayoutPanel ButtonGrid(params (Button Button, float Weight)[] items)
		{
			var grid = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				Height = ControlHeight,
				ColumnCount = items.Length,
				RowCount = 1,
				BackColor = Color.Transparent,
				Margin = new Padding(0)
			};
			grid.RowStyles.Add(new RowStyle(SizeType.Absolute, ControlHeight));
			for (int i = 0; i < items.Length; i++)
			{
				grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, items[i].Weight));
				var b = items[i].Button;
				b.Dock = DockStyle.Fill;
				b.Margin = new Padding(i == 0 ? 0 : Theme.S.Xs, 0, i == items.Length - 1 ? 0 : Theme.S.Xs, 0);
				grid.Controls.Add(b, i, 0);
			}
			return grid;
		}

		// ── Status pill ──────────────────────────────────────────────────
		// The small rounded state badge used in list rows and headers.
		public static void DrawPill(Graphics g, Rectangle bounds, string text, Theme.Status status, Font? font = null)
		{
			var f = font ?? UiFonts.MicroStrong;
			var size = TextRenderer.MeasureText(g, text, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
			int h = Math.Max(14, Math.Min(bounds.Height - 6, 20));
			int w = Math.Max(16, Math.Min(bounds.Width - 4, size.Width + Theme.S.Lg));
			var r = new Rectangle(bounds.X + 2, bounds.Y + (bounds.Height - h) / 2, w, h);

			g.SmoothingMode = SmoothingMode.AntiAlias;
			using (var path = Rounded(r, r.Height / 2))
			using (var b = new SolidBrush(Theme.Bg(status)))
				g.FillPath(b, path);
			TextRenderer.DrawText(g, text, f, r, Theme.Fg(status),
				TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
		}

		public static Label Pill(string text, Theme.Status status)
		{
			var lbl = new Label
			{
				Text = text,
				AutoSize = false,
				Height = 22,
				Width = 90,
				BackColor = Color.Transparent,
				Font = UiFonts.MicroStrong
			};
			lbl.Paint += (s, e) => DrawPill(e.Graphics, lbl.ClientRectangle, lbl.Text, status, lbl.Font);
			Themed(lbl, c => c.Invalidate());
			return lbl;
		}

		// ── Data table ───────────────────────────────────────────────────
		// One owner-draw renderer for every details ListView: a caption-styled
		// header with a bottom rule, zebra rows, hover tint, a 3px accent bar
		// on the selected row, and a pill in the status column.
		public static void StyleList(
			ListView lv,
			int statusColumn,
			Func<ListViewItem, Theme.Status> statusOf,
			Func<ListViewItem, Color?>? rowTint = null,
			Func<ListViewItem, int, Color?>? cellColor = null)
		{
			lv.OwnerDraw = true;
			lv.FullRowSelect = true;
			// Owner-drawn rows repaint on every hover; without a back buffer they flicker.
			typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(lv, true);
			lv.BorderStyle = BorderStyle.None;
			lv.Font = UiFonts.Body;
			lv.BackColor = Theme.P.SurfaceSunken;
			lv.ForeColor = Theme.P.Ink;
			Themed(lv, c => { c.BackColor = Theme.P.SurfaceSunken; c.ForeColor = Theme.P.Ink; c.Invalidate(); });

			int hover = -1;
			lv.MouseMove += (s, e) =>
			{
				int i = lv.GetItemAt(e.X, e.Y)?.Index ?? -1;
				if (i != hover) { hover = i; lv.Invalidate(); }
			};
			lv.MouseLeave += (s, e) => { hover = -1; lv.Invalidate(); };

			lv.DrawColumnHeader += (s, e) =>
			{
				using (var b = new SolidBrush(Theme.P.SurfaceRaised)) e.Graphics.FillRectangle(b, e.Bounds);
				using (var p = new Pen(Theme.P.Line))
					e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
				TextRenderer.DrawText(e.Graphics, Spaced((e.Header?.Text ?? "").ToUpperInvariant()), UiFonts.Caption,
					new Rectangle(e.Bounds.X + Theme.S.Sm, e.Bounds.Y, e.Bounds.Width - Theme.S.Sm, e.Bounds.Height),
					Theme.P.InkFaint, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
			};
			lv.DrawItem += (s, e) => { };
			lv.DrawSubItem += (s, e) =>
			{
				if (e.Item == null) { e.DrawDefault = true; return; }
				var status = statusOf(e.Item);
				bool selected = e.Item.Selected;
				bool hot = e.ItemIndex == hover && !selected;

				Color back = selected ? Theme.P.AccentSubtle
					: hot ? Theme.Mix(Theme.P.SurfaceSunken, Theme.P.Accent, 0.05)
					: rowTint?.Invoke(e.Item) is { } tint ? tint
					: e.ItemIndex % 2 == 1 ? Theme.P.SurfaceRaised : Theme.P.SurfaceSunken;
				using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
				if (selected && e.ColumnIndex == 0)
					using (var b = new SolidBrush(Theme.P.Accent))
						e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y + 2, 3, e.Bounds.Height - 4);

				if (e.ColumnIndex == statusColumn)
				{
					DrawPill(e.Graphics, e.Bounds, e.SubItem?.Text ?? "", status);
					return;
				}
				var font = e.ColumnIndex == 0 ? UiFonts.BodyStrong : lv.Font;
				var color = cellColor?.Invoke(e.Item, e.ColumnIndex) ?? Theme.P.Ink;
				TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", font,
					new Rectangle(e.Bounds.X + Theme.S.Sm, e.Bounds.Y, e.Bounds.Width - Theme.S.Md, e.Bounds.Height),
					color, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			};
		}

		// ── Metric tile ──────────────────────────────────────────────────
		// Caption, a large tabular number and a sub-line, with a semantic bar
		// down the left edge.
		public static Panel MetricTile(string caption, Theme.Status status, out Label value, out Label sub)
		{
			var tile = new Panel { Dock = DockStyle.Fill, BackColor = Theme.P.Surface, Margin = new Padding(Theme.S.Xs) };
			var captionLbl = new Label
			{
				Text = Spaced(caption.ToUpperInvariant()),
				Dock = DockStyle.Top,
				Height = 20,
				Font = UiFonts.Caption,
				ForeColor = Theme.P.InkFaint,
				BackColor = Color.Transparent,
				TextAlign = ContentAlignment.MiddleLeft
			};
			value = new Label
			{
				Text = "0",
				Dock = DockStyle.Top,
				Height = 38,
				Font = UiFonts.Numeric,
				ForeColor = Theme.P.Ink,
				BackColor = Color.Transparent,
				TextAlign = ContentAlignment.MiddleLeft
			};
			sub = new Label
			{
				Text = "",
				Dock = DockStyle.Top,
				Height = 18,
				Font = UiFonts.Micro,
				ForeColor = Theme.P.InkMuted,
				BackColor = Color.Transparent,
				TextAlign = ContentAlignment.MiddleLeft
			};
			var inner = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Sm, Theme.S.Sm) };
			inner.Controls.Add(sub);
			inner.Controls.Add(value);
			inner.Controls.Add(captionLbl);
			tile.Controls.Add(inner);

			var v = value; var sb = sub; var cl = captionLbl;
			Themed(tile, c =>
			{
				c.BackColor = Theme.P.Surface;
				v.ForeColor = Theme.P.Ink;
				sb.ForeColor = Theme.P.InkMuted;
				cl.ForeColor = Theme.P.InkFaint;
			});
			tile.Paint += (s, e) =>
			{
				using var bar = new SolidBrush(Theme.Bar(status));
				e.Graphics.FillRectangle(bar, 1, Theme.S.Sm, 3, Math.Max(1, tile.Height - Theme.S.Lg));
			};
			RoundCorners(tile, Theme.R.Tile, () => EffectiveBack(tile), () => Theme.P.Line);
			return tile;
		}

		// ── Verdict banner ───────────────────────────────────────────────
		// The headline outcome: semantic wash, a bar and glyph on the left, a
		// strong verdict line and a quieter detail line.
		public sealed class Banner : PaintedPanel
		{
			private Theme.Status _status = Theme.Status.Idle;
			private string _headline = "", _detail = "";

			public Banner()
			{
				Dock = DockStyle.Top;
				Height = 54;
				BackColor = Color.Transparent;
				Margin = new Padding(0, 0, 0, Theme.S.Md);
				Themed(this, c => c.Invalidate());
			}

			public void Set(Theme.Status status, string headline, string detail = "")
			{
				_status = status; _headline = headline; _detail = detail;
				Invalidate();
			}

			protected override void OnPaint(PaintEventArgs e)
			{
				var g = e.Graphics;
				g.Clear(EffectiveBack(this));
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
				using (var path = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Theme.R.Card))
				{
					using var b = new SolidBrush(Theme.Bg(_status));
					g.FillPath(b, path);
					// The bar is clipped to the rounded shape so it follows the corner.
					g.SetClip(path);
					using var bar = new SolidBrush(Theme.Bar(_status));
					g.FillRectangle(bar, 0, 0, 4, Height);
					g.ResetClip();
				}

				int x = Theme.S.Lg;
				string glyph = _status switch
				{
					Theme.Status.Pass => Glyph.Pass, Theme.Status.Fail => Glyph.Fail,
					Theme.Status.Warn => Glyph.Warn, Theme.Status.Info => Glyph.Info, _ => Glyph.Idle
				};
				if (UiFonts.HasIconFont)
				{
					TextRenderer.DrawText(g, glyph, UiFonts.Icon(17f), new Rectangle(x, 0, 24, Height),
						Theme.Bar(_status), TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
					x += 24 + Theme.S.Md;
				}

				int width = Math.Max(10, Width - x - Theme.S.Lg);
				if (string.IsNullOrEmpty(_detail))
					TextRenderer.DrawText(g, _headline, UiFonts.Title, new Rectangle(x, 0, width, Height), Theme.Fg(_status),
						TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
				else
				{
					TextRenderer.DrawText(g, _headline, UiFonts.Subtitle, new Rectangle(x, 8, width, 20), Theme.Fg(_status),
						TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
					TextRenderer.DrawText(g, _detail, UiFonts.Micro, new Rectangle(x, 29, width, 18),
						Theme.Mix(Theme.Fg(_status), Theme.Bg(_status), 0.25),
						TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
				}
			}
		}

		// ── Chip ─────────────────────────────────────────────────────────
		// Filter pill with a count; toggles between accent-filled and outlined.
		public static Button Chip(string text, int count, Action<bool> onToggle)
		{
			bool on = false, hover = false;
			var btn = new Button
			{
				Text = count >= 0 ? $"{text}  {count}" : text,
				AutoSize = false,
				Height = 28,
				FlatStyle = FlatStyle.Flat,
				Font = UiFonts.MicroStrong,
				Cursor = Cursors.Hand,
				Margin = new Padding(0, 0, Theme.S.Sm, Theme.S.Sm),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 0;
			btn.Width = TextRenderer.MeasureText(btn.Text, btn.Font).Width + Theme.S.Xl;

			btn.MouseEnter += (s, e) => { hover = true; btn.Invalidate(); };
			btn.MouseLeave += (s, e) => { hover = false; btn.Invalidate(); };
			btn.Click += (s, e) => { on = !on; btn.Invalidate(); onToggle(on); };
			Themed(btn, c => c.Invalidate());
			btn.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.Clear(EffectiveBack(btn));
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
				var rect = new Rectangle(0, 0, btn.Width - 1, btn.Height - 1);
				using var path = Rounded(rect, rect.Height / 2);
				using (var b = new SolidBrush(on ? Theme.P.Accent : hover ? HoverFill : Theme.P.Surface)) g.FillPath(b, path);
				if (!on) using (var p = new Pen(hover ? Theme.P.Accent : Theme.P.LineStrong, 1)) g.DrawPath(p, path);
				TextRenderer.DrawText(g, btn.Text, btn.Font, btn.ClientRectangle,
					on ? (Theme.IsDark ? Theme.P.Canvas : Color.White) : Theme.P.InkMuted,
					TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
			};
			return btn;
		}

		// ── Empty state ──────────────────────────────────────────────────
		// Shown in an output pane before anything has run, instead of a blank box.
		public static Panel EmptyState(string glyph, string title, string hint)
		{
			var panel = new PaintedPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
			panel.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.Clear(EffectiveBack(panel));
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
				int cy = panel.Height / 2 - 34;
				if (UiFonts.HasIconFont)
					TextRenderer.DrawText(g, glyph, UiFonts.Icon(30f), new Rectangle(0, cy, panel.Width, 40),
						Theme.Mix(Theme.P.InkFaint, Theme.P.Canvas, 0.3), TextFormatFlags.HorizontalCenter);
				TextRenderer.DrawText(g, title, UiFonts.Subtitle, new Rectangle(0, cy + 44, panel.Width, 22),
					Theme.P.InkMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
				TextRenderer.DrawText(g, hint, UiFonts.Micro, new Rectangle(Theme.S.Xl, cy + 68, Math.Max(10, panel.Width - Theme.S.Xxl), 40),
					Theme.P.InkFaint, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
			};
			Themed(panel, c => c.Invalidate());
			return panel;
		}

		// ── Theme plumbing ───────────────────────────────────────────────
		// Runs apply now and again after every palette change, and detaches on
		// dispose so swapped-out screens do not leak handlers.
		public static void Themed(Control c, Action<Control> apply)
		{
			apply(c);
			EventHandler h = (s, e) => { if (!c.IsDisposed) apply(c); };
			Theme.Changed += h;
			c.Disposed += (s, e) => Theme.Changed -= h;
		}

		// The splitter strip is the container's own BackColor; without this it keeps the palette it was built with.
		public static void ThemedSplit(SplitContainer split) => Themed(split, c =>
		{
			var s = (SplitContainer)c;
			s.BackColor = s.Panel1.BackColor = s.Panel2.BackColor = Theme.P.Canvas;
		});

		[System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
		private static extern int SetWindowTheme(IntPtr hWnd, string? appName, string? idList);

		public static void ThemedTree(TreeView tree)
		{
			void Native() { if (tree.IsHandleCreated) SetWindowTheme(tree.Handle, Theme.IsDark ? "DarkMode_Explorer" : "Explorer", null); }
			tree.HandleCreated += (s, e) => Native();
			Themed(tree, c =>
			{
				tree.BackColor = Theme.P.SurfaceSunken;
				tree.ForeColor = Theme.P.Ink;
				tree.LineColor = Theme.P.InkFaint;
				Native();
			});
		}
	}

	// Panel that paints itself without flicker. Used by every control that
	// draws its whole surface rather than relying on a BackColor.
	public class PaintedPanel : Panel
	{
		public PaintedPanel()
		{
			SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
		}
	}
}
