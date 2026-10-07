using System;
using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	// ── SHARED DESIGN KIT ────────────────────────────────────────────────
	// One source for the look every tab uses: colour tokens, a single control
	// height, stacked field blocks (label / input / hint), bordered input and
	// dropdown shells with a focus accent, and the two button styles.
	internal static class UiKit
	{
		// ── Tokens ───────────────────────────────────────────────────────
		public static readonly Color Canvas        = Color.FromArgb(244, 246, 250);
		public static readonly Color CardBg        = Color.White;
		public static readonly Color BorderSubtle  = Color.FromArgb(226, 231, 238);
		public static readonly Color BorderInput   = Color.FromArgb(205, 213, 224);
		public static readonly Color Primary       = Color.FromArgb(14, 76, 146);
		public static readonly Color PrimaryHover  = Color.FromArgb(18, 92, 172);
		public static readonly Color PrimaryPress  = Color.FromArgb(10, 58, 112);
		public static readonly Color Danger        = Color.FromArgb(183, 69, 69);
		public static readonly Color TextPrimary   = Color.FromArgb(33, 41, 62);
		public static readonly Color TextSecondary = Color.FromArgb(107, 117, 132);
		public static readonly Color LabelCaption  = Color.FromArgb(140, 149, 165);
		public static readonly Color InputBg       = Color.FromArgb(250, 251, 253);
		public static readonly Color DisabledBg    = Color.FromArgb(240, 242, 246);
		public static readonly Color SelectionBg   = Color.FromArgb(232, 240, 250);

		// Inputs, dropdowns and buttons all share this height so rows align.
		public const int ControlHeight = 40;

		// ── Cards ────────────────────────────────────────────────────────
		public static Panel Card()
		{
			var card = new Panel { Dock = DockStyle.Fill, BackColor = CardBg, Margin = new Padding(0) };
			card.Paint += (s, e) =>
			{
				// Border, a soft shadow line along the bottom and right, and a
				// primary accent along the top so every card reads as one surface.
				using var pen = new Pen(BorderSubtle, 1);
				e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
				using var shadow = new Pen(Color.FromArgb(214, 220, 229), 1);
				e.Graphics.DrawLine(shadow, 1, card.Height - 1, card.Width - 1, card.Height - 1);
				e.Graphics.DrawLine(shadow, card.Width - 1, 1, card.Width - 1, card.Height - 1);
				using var accent = new SolidBrush(Primary);
				e.Graphics.FillRectangle(accent, 1, 1, card.Width - 2, 3);
			};
			return card;
		}

		// Tabs drawn by us: text centred, the selected tab filled with the
		// primary colour in white text, the others white with a light border
		// and a hover tint, and a primary underline beneath the strip.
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
				var fill = selected ? Primary : hot ? Color.FromArgb(232, 240, 250) : Color.White;
				var text = selected ? Color.White : Primary;
				using (var b = new SolidBrush(fill)) g.FillRectangle(b, rect);
				using (var p = new Pen(selected ? Primary : BorderSubtle, 1)) g.DrawRectangle(p, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
				if (selected)
					using (var b = new SolidBrush(PrimaryPress)) g.FillRectangle(b, rect.X, rect.Bottom - 3, rect.Width, 3);
				TextRenderer.DrawText(g, tabs.TabPages[e.Index].Text.Trim(), tabs.Font, rect, text,
					TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
			};
			// Paint over the control's own grey background around the strip.
			tabs.Paint += (s, e) => { };
			tabs.SelectedIndexChanged += (s, e) => tabs.Invalidate();
		}

		// Read-only output area: caption above a bordered monospace box.
		public static Panel OutputCard(string caption, out RichTextBox output)
		{
			var card = Card();
			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 2,
				BackColor = Color.Transparent,
				Padding = new Padding(22, 14, 22, 14)
			};
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

			output = new RichTextBox
			{
				Dock = DockStyle.Fill,
				ReadOnly = true,
				Font = new Font("Consolas", 10.25f),
				BackColor = InputBg,
				ForeColor = TextPrimary,
				BorderStyle = BorderStyle.None,
				DetectUrls = false,
				WordWrap = false,
				ScrollBars = RichTextBoxScrollBars.Both
			};
			var wrap = new Panel { Dock = DockStyle.Fill, BackColor = InputBg, Padding = new Padding(12), Margin = new Padding(0) };
			wrap.Paint += (s, e) =>
			{
				using var pen = new Pen(BorderSubtle, 1);
				e.Graphics.DrawRectangle(pen, 0, 0, wrap.Width - 1, wrap.Height - 1);
			};
			wrap.Controls.Add(output);

			layout.Controls.Add(new Label
			{
				Text = caption,
				Dock = DockStyle.Fill,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = LabelCaption,
				TextAlign = ContentAlignment.MiddleLeft,
				BackColor = Color.Transparent
			}, 0, 0);
			layout.Controls.Add(wrap, 0, 1);
			card.Controls.Add(layout);
			return card;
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
				Padding = new Padding(24, 16, 24, 14)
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

		// Caption + one-line description at the top of a form card.
		public static void AddHeader(TableLayoutPanel stack, string caption, string description)
		{
			AddRow(stack, new Label
			{
				Text = caption,
				AutoSize = true,
				Font = new Font("Segoe UI", 8.75f, FontStyle.Bold),
				ForeColor = LabelCaption,
				Margin = new Padding(0, 0, 0, 12)
			});

			// The description is kept as an argument for callers but no longer shown:
			// the tabs carry no helper text under captions or fields.
			_ = description;
		}

		public static Panel Divider() => new Panel
		{
			Dock = DockStyle.Top,
			Height = 1,
			BackColor = BorderSubtle,
			Margin = new Padding(0, 4, 0, 14)
		};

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
				b.Margin = new Padding(0, 0, 10, 6);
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

		// Mode switch: equal-width options where the active one is filled.
		// onChange receives the selected index; call select(i) to set it in code.
		public static Control Segmented(string[] options, Action<int> onChange, out Action<int> select)
		{
			var bar = new TableLayoutPanel
			{
				Dock = DockStyle.Top,
				Height = ControlHeight - 4,
				ColumnCount = options.Length,
				RowCount = 1,
				BackColor = BorderInput,          // shows through as the outline
				Padding = new Padding(1),
				Margin = new Padding(0, 0, 0, 14)
			};
			bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

			var buttons = new Button[options.Length];
			void Paint(int active)
			{
				for (int i = 0; i < buttons.Length; i++)
				{
					bool on = i == active;
					buttons[i].BackColor = on ? Primary : Color.White;
					buttons[i].ForeColor = on ? Color.White : Primary;
					buttons[i].FlatAppearance.MouseOverBackColor = on ? Primary : Color.FromArgb(245, 248, 252);
					buttons[i].FlatAppearance.MouseDownBackColor = on ? PrimaryPress : Color.FromArgb(232, 238, 246);
				}
			}

			for (int i = 0; i < options.Length; i++)
			{
				bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / options.Length));
				int index = i;
				var b = new Button
				{
					Text = options[i],
					Dock = DockStyle.Fill,
					FlatStyle = FlatStyle.Flat,
					Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
					Cursor = Cursors.Hand,
					Margin = new Padding(i == 0 ? 0 : 1, 0, 0, 0),
					UseVisualStyleBackColor = false
				};
				b.FlatAppearance.BorderSize = 0;
				b.Click += (s, e) => { Paint(index); onChange(index); };
				buttons[i] = b;
				bar.Controls.Add(b, i, 0);
			}

			Paint(0);
			select = i => { Paint(i); onChange(i); };
			return bar;
		}

		// ── Field blocks ─────────────────────────────────────────────────
		public static Label FieldLabel(string text) => new Label
		{
			Text = text,
			AutoSize = true,
			Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
			ForeColor = TextPrimary,
			BackColor = Color.Transparent,
			Margin = new Padding(0, 0, 0, 6)
		};

		public static TextBox Field(string placeholder, int maxLength) => new TextBox
		{
			Font = new Font("Consolas", 10.25f),
			BackColor = InputBg,
			ForeColor = TextPrimary,
			BorderStyle = BorderStyle.None,
			PlaceholderText = placeholder,
			MaxLength = maxLength,
			Margin = new Padding(0)
		};

		// Label, input, helper text: one self-contained block per field.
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

			var hintLabel = new Label
			{
				Text = hint,
				AutoSize = true,
				Font = new Font("Segoe UI", 8.5f),
				ForeColor = TextSecondary,
				Margin = new Padding(1, 5, 0, 0)
			};
			// Wrap the helper text to the block width instead of clipping it.
			block.SizeChanged += (s, e) =>
				hintLabel.MaximumSize = new Size(Math.Max(60, block.Width - 4), 0);

			block.Controls.Add(label, 0, 0);
			block.Controls.Add(input, 0, 1);
			// Helper text under fields was removed from every tab; the hint argument
			// stays so callers need not change, but it is never shown.
			_ = hint; _ = hintLabel;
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

			left.Margin  = new Padding(0, 0, 8, left.Margin.Bottom);
			right.Margin = new Padding(8, 0, 0, right.Margin.Bottom);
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

			a.Margin = new Padding(0, 0, 6, a.Margin.Bottom);
			b.Margin = new Padding(6, 0, 6, b.Margin.Bottom);
			c.Margin = new Padding(6, 0, 0, c.Margin.Bottom);
			foreach (var x in new[] { a, b, c }) x.Dock = DockStyle.Fill;
			row.Controls.Add(a, 0, 0);
			row.Controls.Add(b, 1, 0);
			row.Controls.Add(c, 2, 0);
			return row;
		}

		// ── Input shell ──────────────────────────────────────────────────
		// Fixed-height bordered shell around a borderless TextBox. Single-line
		// boxes are vertically centred; multi-line boxes fill the shell. The
		// border turns Primary on focus and the shell dims when disabled.
		public static Panel InputShell(TextBox inner, int height = ControlHeight)
		{
			var shell = new Panel
			{
				Dock = DockStyle.Top,
				Height = height,
				BackColor = InputBg,
				Margin = new Padding(0),
				Cursor = Cursors.IBeam
			};

			void Place()
			{
				if (inner.Multiline)
				{
					inner.SetBounds(12, 9, Math.Max(10, shell.Width - 24), Math.Max(10, shell.Height - 18));
				}
				else
				{
					int h = inner.PreferredHeight;
					inner.SetBounds(12, Math.Max(1, (shell.Height - h) / 2),
						Math.Max(10, shell.Width - 24), h);
				}
			}

			void ApplyEnabled()
			{
				Color bg = inner.Enabled ? InputBg : DisabledBg;
				shell.BackColor = bg;
				inner.BackColor = bg;
				shell.Cursor = inner.Enabled ? Cursors.IBeam : Cursors.Default;
				shell.Invalidate();
			}

			inner.Dock = DockStyle.None;
			inner.Anchor = AnchorStyles.Left | AnchorStyles.Top;
			shell.Controls.Add(inner);
			shell.Resize += (s, e) => Place();
			shell.HandleCreated += (s, e) => { Place(); ApplyEnabled(); };
			shell.Click += (s, e) => { if (inner.Enabled) inner.Focus(); };

			inner.Enter += (s, e) => shell.Invalidate();
			inner.Leave += (s, e) => shell.Invalidate();
			inner.EnabledChanged += (s, e) => ApplyEnabled();
			shell.Paint += (s, e) =>
			{
				bool focused = inner.Focused && !inner.ReadOnly;
				using var pen = new Pen(focused ? Primary : BorderInput, 1);
				e.Graphics.DrawRectangle(pen, 0, 0, shell.Width - 1, shell.Height - 1);
			};
			return shell;
		}

		// ── File picker ──────────────────────────────────────────────────
		// Read-only path field. Long paths scroll to the end so the file name
		// stays visible; the full path is available as a tooltip.
		public static TextBox PathField(string placeholder, ToolTip tips)
		{
			var tb = Field(placeholder, maxLength: 32767);
			tb.ReadOnly = true;
			tb.Font = new Font("Segoe UI", 9.75f);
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
			row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, browse.Width + 8));
			row.RowStyles.Add(new RowStyle(SizeType.Absolute, ControlHeight));

			var shell = InputShell(pathBox);
			shell.Dock = DockStyle.Fill;
			browse.Dock = DockStyle.Fill;
			browse.Margin = new Padding(8, 0, 0, 0);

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
				Font = new Font("Segoe UI", 9f),
				LinkColor = Primary,
				ActiveLinkColor = PrimaryPress,
				VisitedLinkColor = Primary,
				LinkBehavior = LinkBehavior.HoverUnderline,
				TextAlign = ContentAlignment.MiddleLeft,
				AutoEllipsis = true,
				BackColor = Color.Transparent,
				Margin = new Padding(0, 8, 0, 0)
			};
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
				Margin = new Padding(14, 0, 0, 0)
			};
			var box = new Panel
			{
				Width = 14,
				Height = 14,
				BackColor = swatch,
				Margin = new Padding(0, (ControlHeight - 14) / 2, 6, 0)
			};
			box.Paint += (s, e) =>
			{
				using var pen = new Pen(swatchBorder, 1);
				e.Graphics.DrawRectangle(pen, 0, 0, box.Width - 1, box.Height - 1);
			};
			var caption = new Label
			{
				Text = text,
				AutoSize = true,
				Font = new Font("Segoe UI", 9f),
				ForeColor = TextSecondary,
				Margin = new Padding(0, (ControlHeight - 17) / 2, 0, 0)
			};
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
				Font = new Font("Segoe UI", 10f),
				FlatStyle = FlatStyle.Flat,
				BackColor = InputBg,
				ForeColor = TextPrimary,
				Margin = new Padding(0),
				IntegralHeight = false,
				MaxDropDownItems = 10
			};
			combo.DrawItem += (sender, e) =>
			{
				bool selected = (e.State & DrawItemState.Selected) != 0
								&& (e.State & DrawItemState.ComboBoxEdit) == 0;
				using (var bg = new SolidBrush(selected ? SelectionBg : InputBg))
					e.Graphics.FillRectangle(bg, e.Bounds);
				if (e.Index < 0) return;

				string text = combo.Items[e.Index]?.ToString() ?? "";
				// A leading "-- Select --" entry reads as a prompt, not a value.
				bool isPlaceholder = e.Index == 0 && text.StartsWith("--");
				var bounds = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
				TextRenderer.DrawText(e.Graphics, text, combo.Font, bounds,
					isPlaceholder ? LabelCaption : TextPrimary,
					TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
			};
			return combo;
		}

		// The flat ComboBox paints its own dark 1px border. Host it one pixel
		// outside a clipping panel so that border is cut off, and let the outer
		// panel supply the same border colour (and focus accent) as the inputs.
		public static Control ComboShell(ComboBox combo)
		{
			var outer = new Panel
			{
				Dock = DockStyle.Top,
				Height = ControlHeight,
				BackColor = BorderInput,
				Padding = new Padding(1),
				Margin = new Padding(0)
			};
			var clip = new Panel { Dock = DockStyle.Fill, BackColor = InputBg, Margin = new Padding(0) };

			combo.Dock = DockStyle.None;
			combo.Anchor = AnchorStyles.Left | AnchorStyles.Top;
			void Fit() => combo.SetBounds(-1, -1, clip.Width + 2, combo.Height);
			clip.Resize += (s, e) => Fit();
			clip.HandleCreated += (s, e) => Fit();

			combo.Enter += (s, e) => outer.BackColor = Primary;
			combo.Leave += (s, e) => outer.BackColor = BorderInput;

			clip.Controls.Add(combo);
			outer.Controls.Add(clip);
			return outer;
		}

		// ── Buttons ──────────────────────────────────────────────────────
		// Rounded-corner path and region, shared by buttons, pills and cards.
		public static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle r, int radius)
		{
			var path = new System.Drawing.Drawing2D.GraphicsPath();
			int d = radius * 2;
			path.AddArc(r.X, r.Y, d, d, 180, 90);
			path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
			path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
			path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
			path.CloseFigure();
			return path;
		}

		// A flat button painted by us: anti-aliased rounded corners, hover and
		// pressed shades, a border for ghost buttons. Region clipping is not used:
		// it left jagged edges.
		private static Color EffectiveBack(Control c)
		{
			for (var p = c.Parent; p != null; p = p.Parent) if (p.BackColor.A == 255) return p.BackColor;
			return CardBg;
		}

		private static void PaintRounded(Button btn, Color fill, Color hoverFill, Color pressFill, Color text, Color? border, Color? hoverBorder)
		{
			bool hover = false, down = false;
			btn.MouseEnter += (s, e) => { hover = true; btn.Invalidate(); };
			btn.MouseLeave += (s, e) => { hover = false; down = false; btn.Invalidate(); };
			btn.MouseDown += (s, e) => { down = true; btn.Invalidate(); };
			btn.MouseUp += (s, e) => { down = false; btn.Invalidate(); };
			btn.EnabledChanged += (s, e) => btn.Invalidate();
			btn.Paint += (s, e) =>
			{
				var g = e.Graphics;
				g.Clear(EffectiveBack(btn));
				g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
				g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
				var rect = new Rectangle(0, 0, btn.Width - 1, btn.Height - 1);
				using var path = Rounded(rect, 7);
				Color f = !btn.Enabled ? DisabledBg : down ? pressFill : hover ? hoverFill : fill;
				using (var b = new SolidBrush(f)) g.FillPath(b, path);
				if (border != null) using (var p = new Pen(!btn.Enabled ? BorderSubtle : hover && hoverBorder != null ? hoverBorder.Value : border.Value, 1)) g.DrawPath(p, path);
				TextRenderer.DrawText(g, btn.Text, btn.Font, btn.ClientRectangle, btn.Enabled ? text : TextSecondary,
					TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
			};
		}

		public static Button PrimaryButton(string text, int width)
		{
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = ControlHeight,
				FlatStyle = FlatStyle.Flat,
				BackColor = Primary,
				ForeColor = Color.White,
				Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 10, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 0;
			btn.FlatAppearance.MouseOverBackColor = PrimaryHover;
			btn.FlatAppearance.MouseDownBackColor = PrimaryPress;
			PaintRounded(btn, Primary, PrimaryHover, PrimaryPress, Color.White, null, null);
			return btn;
		}

		public static Button GhostButton(string text, int width, Color? accent = null)
		{
			var c = accent ?? Primary;
			var btn = new Button
			{
				Text = text,
				Width = width,
				Height = ControlHeight,
				FlatStyle = FlatStyle.Flat,
				BackColor = Color.White,
				ForeColor = c,
				Font = new Font("Segoe UI Semibold", 9.75f, FontStyle.Bold),
				Cursor = Cursors.Hand,
				TextAlign = ContentAlignment.MiddleCenter,
				Margin = new Padding(0, 0, 10, 0),
				UseVisualStyleBackColor = false
			};
			btn.FlatAppearance.BorderSize = 1;
			btn.FlatAppearance.BorderColor = BorderInput;
			btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(245, 248, 252);
			btn.FlatAppearance.MouseDownBackColor = Color.FromArgb(232, 238, 246);
			btn.MouseEnter += (s, e) => btn.FlatAppearance.BorderColor = c;
			btn.MouseLeave += (s, e) => btn.FlatAppearance.BorderColor = BorderInput;
			PaintRounded(btn, Color.White, Color.FromArgb(245, 248, 252), Color.FromArgb(232, 238, 246), c, BorderInput, c);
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
				b.Margin = new Padding(i == 0 ? 0 : 4, 0, i == items.Length - 1 ? 0 : 4, 0);
				grid.Controls.Add(b, i, 0);
			}
			return grid;
		}
	}
}
