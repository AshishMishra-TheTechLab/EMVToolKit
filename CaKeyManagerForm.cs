using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TLV_Parser
{
	// ── CA KEY MANAGER ───────────────────────────────────────────────────
	// Lists the CA dictionary and lets the user add a key (stored in their own
	// file) or remove one they added. Shipped scheme keys cannot be removed.
	public sealed class CaKeyManagerForm : Form
	{
		private readonly CaKeyStore _store;
		private readonly ListView _list;
		private readonly ComboBox _scheme;
		private readonly TextBox _rid, _index, _exponent, _label, _modulus, _expiry;
		private readonly Button _add, _remove;
		private readonly Label _status;

		public CaKeyEntry? Selected =>
			_list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as CaKeyEntry : null;

		public CaKeyManagerForm(CaKeyStore store, string? preselectRid = null, string? preselectIndex = null)
		{
			_store = store;
			Text = "CA public keys";
			StartPosition = FormStartPosition.CenterParent;
			ClientSize = new Size(900, 620);
			MinimumSize = new Size(760, 520);
			BackColor = UiKit.Canvas;
			Font = UiFonts.Body;
			UiKit.Themed(this, c => c.BackColor = Theme.P.Canvas);

			var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(Theme.S.Lg), BackColor = UiKit.Canvas };
			UiKit.Themed(root, c => c.BackColor = Theme.P.Canvas);
			root.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
			root.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
			root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

			// List
			_list = new ListView
			{
				Dock = DockStyle.Fill, View = View.Details, HideSelection = false, MultiSelect = false,
				HeaderStyle = ColumnHeaderStyle.Nonclickable
			};
			foreach (var (name, w) in new[] { ("Scheme", 100), ("RID", 110), ("Index", 60), ("Bits", 60), ("Exp", 60), ("Type", 70), ("Expiry", 70), ("Label", 260), ("SHA-1", 200) })
				_list.Columns.Add(name, w);
			// Keys you added are marked Info in the Type column; shipped ones Idle.
			UiKit.StyleList(_list, 5, item => item.Tag is CaKeyEntry { IsUser: true } ? Theme.Status.Info : Theme.Status.Idle);
			_list.SelectedIndexChanged += (s, e) => OnSelect();
			var listCard = UiKit.SectionCard("CA public keys", out var listBody);
			listBody.Padding = new Padding(Theme.S.Md, Theme.S.Sm, Theme.S.Md, Theme.S.Md);
			listBody.Controls.Add(UiKit.Sunken(_list, 1));
			root.Controls.Add(listCard, 0, 0);

			// Editor
			var card = UiKit.Card();
			card.Margin = new Padding(0, Theme.S.Md, 0, 0);
			var stack = UiKit.FormStack(card);
			UiKit.AddHeader(stack, "Add a CA public key", "Scheme sets the RID. Test keys only; your additions are kept in your profile folder.");

			_scheme = UiKit.Dropdown();
			foreach (var sch in TagCatalog.Current.Schemes) _scheme.Items.Add(sch.Name);
			_scheme.SelectedIndexChanged += (s, e) =>
			{
				var sch = TagCatalog.Current.Schemes.FirstOrDefault(x => x.Name == _scheme.SelectedItem?.ToString());
				if (sch != null) _rid.Text = sch.Rid;
			};
			_rid = UiKit.Field("A + 9 hex", 10);
			_index = UiKit.Field("e.g. 92", 2);
			_exponent = UiKit.Field("03", 6); _exponent.Text = "03";
			_label = UiKit.Field("optional note", 80);
			_expiry = UiKit.Field("MM/YY", 7);
			_expiry.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && e.KeyChar != '/') e.Handled = true; };
			_modulus = UiKit.Field("CA public modulus, hex", 1024);
			_modulus.Multiline = true; _modulus.WordWrap = true;
			foreach (var tb in new[] { _rid, _index, _exponent, _modulus })
				tb.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !Uri.IsHexDigit(e.KeyChar)) e.Handled = true; };

			UiKit.AddRow(stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("Scheme"), UiKit.ComboShell(_scheme), null),
				UiKit.FieldBlock(UiKit.FieldLabel("RID"), UiKit.InputShell(_rid), null),
				UiKit.FieldBlock(UiKit.FieldLabel("CA index"), UiKit.InputShell(_index), null)));
			UiKit.AddRow(stack, UiKit.ThreeColumns(
				UiKit.FieldBlock(UiKit.FieldLabel("Exponent"), UiKit.InputShell(_exponent), null),
				UiKit.FieldBlock(UiKit.FieldLabel("Expiry (MM/YY, as the scheme publishes it)"), UiKit.InputShell(_expiry), null),
				UiKit.FieldBlock(UiKit.FieldLabel("Label"), UiKit.InputShell(_label), null)));
			UiKit.AddRow(stack, UiKit.FieldBlock(UiKit.FieldLabel("Modulus"), UiKit.InputShell(_modulus, height: 64), null));

			_add = UiKit.PrimaryButton("Add to dictionary", 178, Glyph.Add, "Add this CA public key");
			_remove = UiKit.GhostButton("Remove selected", 160, Glyph.Remove, "Remove the selected user key", accent: UiKit.Danger);
			var close = UiKit.GhostButton("Close", 96, Glyph.Close, "Close CA key management");
			_add.Click += (s, e) => Add();
			_remove.Click += (s, e) => Remove();
			close.Click += (s, e) => Close();
			UiKit.AddRow(stack, UiKit.ButtonRow(_add, _remove, close));
			root.Controls.Add(card, 0, 1);

			_status = new Label { Dock = DockStyle.Fill, ForeColor = UiKit.TextSecondary, TextAlign = ContentAlignment.MiddleLeft, Font = UiFonts.Micro };
			root.Controls.Add(_status, 0, 2);
			Controls.Add(root);

			Fill();
			if (preselectRid != null)
			{
				var sch = TagCatalog.Current.FindByAid(preselectRid);
				if (sch != null) _scheme.SelectedItem = sch.Name; else _rid.Text = preselectRid.Substring(0, Math.Min(10, preselectRid.Length));
				_index.Text = preselectIndex ?? "";
			}
		}

		private void Fill()
		{
			_list.BeginUpdate();
			_list.Items.Clear();
			foreach (var e in _store.All.OrderBy(e => e.Scheme).ThenBy(e => e.Index))
			{
				// The shared renderer draws the Type column as a pill from the Tag.
				_list.Items.Add(new ListViewItem(new[] { e.Scheme, e.Rid, e.Index, e.Bits.ToString(), e.Exponent, e.Type, e.ExpiryText, e.Label, e.Sha1 }) { Tag = e });
			}
			_list.EndUpdate();
			_status.Text = $"{_store.All.Count} keys: {_store.Shipped.Count} shipped, {_store.User.Count} added by you (stored in {CaKeyStore.UserPath})";
			_remove.Enabled = false;
		}

		private void OnSelect()
		{
			var e = Selected;
			_remove.Enabled = e is { IsUser: true };
			if (e == null) return;
			_scheme.SelectedItem = e.Scheme;
			_rid.Text = e.Rid; _index.Text = e.Index; _exponent.Text = e.Exponent; _label.Text = e.Label; _modulus.Text = e.Modulus; _expiry.Text = e.Expiry.Length == 4 ? e.ExpiryText : "";
		}

		private void Add()
		{
			try
			{
				var e = _store.Add(_scheme.SelectedItem?.ToString() ?? "", _rid.Text, _index.Text, _modulus.Text, _exponent.Text, _label.Text, _expiry.Text);
				Fill();
				foreach (ListViewItem it in _list.Items) if (ReferenceEquals(it.Tag, e)) { it.Selected = true; it.EnsureVisible(); }
				_status.Text = $"Added {e}. SHA-1 {e.Sha1}";
			}
			catch (Exception ex)
			{
				Msg.Show(ex.Message, "CA key", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		private void Remove()
		{
			var e = Selected;
			if (e is not { IsUser: true }) return;
			if (Msg.Show($"Remove {e} from your dictionary?", "CA key", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
			_store.Remove(e.Rid, e.Index);
			Fill();
		}
	}
}
