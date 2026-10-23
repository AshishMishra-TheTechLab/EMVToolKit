using System.Drawing;
using System.Windows.Forms;

namespace TLV_Parser
{
	public sealed class ApplicationSelectionForm : Form
	{
		private readonly ListView _applications;
		private readonly Button _continue;

		public string? SelectedAid => _applications.SelectedItems.Count == 1
			? (_applications.SelectedItems[0].Tag as CardApplication)?.Aid
			: null;

		public ApplicationSelectionForm(IReadOnlyList<CardApplication> applications)
		{
			Text = "Select card application";
			FormBorderStyle = FormBorderStyle.FixedDialog;
			StartPosition = FormStartPosition.CenterParent;
			ShowInTaskbar = false;
			MinimizeBox = MaximizeBox = false;
			ClientSize = new Size(650, 420);
			BackColor = Theme.P.Canvas;
			Font = UiFonts.Body;
			Theme.ApplyChrome(this);
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);

			var card = UiKit.SectionCard("Choose an application", out var body);
			body.Padding = new Padding(Theme.S.Lg, Theme.S.Md, Theme.S.Lg, Theme.S.Lg);

			var layout = new TableLayoutPanel
			{
				Dock = DockStyle.Fill,
				ColumnCount = 1,
				RowCount = 3,
				BackColor = Color.Transparent
			};
			layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
			layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
			layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));

			var hint = UiKit.Hint("The card offers more than one payment application. Select the AID and application name to use for this operation.");
			hint.MaximumSize = new Size(590, 0);
			hint.Margin = new Padding(0, 0, 0, Theme.S.Md);

			_applications = new ListView
			{
				Dock = DockStyle.Fill,
				View = View.Details,
				MultiSelect = false,
				HideSelection = false,
				HeaderStyle = ColumnHeaderStyle.Nonclickable
			};
			_applications.Columns.Add("Application name", 250);
			_applications.Columns.Add("Application identifier (AID)", 330);
			UiKit.StyleList(_applications, -1, _ => Theme.Status.Idle);

			foreach (var application in applications)
			{
				string name = string.IsNullOrWhiteSpace(application.Name) ? "Unnamed application" : application.Name;
				_applications.Items.Add(new ListViewItem(new[] { name, application.Aid }) { Tag = application });
			}

			_continue = UiKit.PrimaryButton("Continue", 128, Glyph.ChevronRight, "Continue with the selected application");
			_continue.Enabled = false;
			_continue.Click += (s, e) => AcceptSelection();
			var cancel = UiKit.GhostButton("Cancel", 108, Glyph.Close, "Cancel the card operation");
			cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
			var buttons = new FlowLayoutPanel
			{
				Dock = DockStyle.Fill,
				FlowDirection = FlowDirection.RightToLeft,
				WrapContents = false,
				BackColor = Color.Transparent,
				Padding = new Padding(0, Theme.S.Lg, 0, Theme.S.Sm)
			};
			_continue.Margin = new Padding(Theme.S.Sm, 0, 0, 0);
			cancel.Margin = new Padding(Theme.S.Sm, 0, 0, 0);
			buttons.Controls.Add(_continue);
			buttons.Controls.Add(cancel);

			_applications.SelectedIndexChanged += (s, e) => _continue.Enabled = _applications.SelectedItems.Count == 1;
			_applications.DoubleClick += (s, e) => AcceptSelection();

			layout.Controls.Add(hint, 0, 0);
			layout.Controls.Add(UiKit.Sunken(_applications, 1), 0, 1);
			layout.Controls.Add(buttons, 0, 2);
			body.Controls.Add(layout);

			var outer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S.Md), BackColor = Theme.P.Canvas };
			UiKit.Themed(outer, c => c.BackColor = Theme.P.Canvas);
			outer.Controls.Add(card);
			Controls.Add(outer);

			AcceptButton = _continue;
			CancelButton = cancel;
			Shown += (s, e) =>
			{
				if (_applications.Items.Count > 0)
				{
					_applications.Items[0].Selected = true;
					_applications.Items[0].Focused = true;
					_applications.Focus();
				}
			};
		}

		private void AcceptSelection()
		{
			if (SelectedAid == null) return;
			DialogResult = DialogResult.OK;
			Close();
		}
	}
}
