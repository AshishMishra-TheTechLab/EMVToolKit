using System.Security.Cryptography;

namespace TLV_Parser
{
	// Size check for the issuer master key fields (IMK-AC, IMK-SMI, IMK-SMC):
	// a double-length (32 hex) or triple-length (48 hex) DES key. The field's
	// label shows the problem in red while typing, or the key length and KCV
	// when the key is good; the key itself is never shown.
	public static class KeyFieldCheck
	{
		public static string Clean(string? text) => new string((text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

		// Null when the value is a usable key (or empty and optional).
		public static string? Problem(string? text, bool optional = true)
		{
			string v = Clean(text);
			if (v.Length == 0) return optional ? null : "required: 32 or 48 hex characters";
			if (!HexUtil.IsHex(v)) return "only hex characters 0-9 and A-F";
			if (v.Length is not (32 or 48))
				return $"{v.Length} hex characters; must be 32 (double-length) or 48 (triple-length)";
			if (v.Substring(0, 16) == v.Substring(16, 16) && (v.Length == 32 || v.Substring(32, 16) == v.Substring(0, 16)))
				return "weak key: all key parts are equal, so it works as single DES";
			try { EmvCrypto.Kcv(v); }
			catch (CryptographicException) { return "weak key: the 3DES engine refuses it"; }
			return null;
		}

		// Names and problems of the typed keys that cannot be used.
		public static List<string> Problems(params (string Name, string? Text)[] keys)
			=> keys.Select(k => (k.Name, P: Problem(k.Text))).Where(k => k.P != null).Select(k => $"{k.Name}: {k.P}").ToList();

		private static readonly Dictionary<Label, (string Text, Color Color)> Base = new();

		// The label is the one passed, else the label above the field in its UiKit.FieldBlock.
		public static void Attach(TextBox box, Label? label = null, bool optional = true)
		{
			label ??= LabelOf(box);
			if (label == null) return;
			if (!Base.ContainsKey(label)) Base[label] = (label.Text, label.ForeColor);
			void Update()
			{
				var (text, color) = Base[label];
				string v = Clean(box.Text);
				string? p = Problem(box.Text, optional);
				if (p != null) { label.Text = $"{text}  ✘ {p}"; label.ForeColor = Theme.Fg(Theme.Status.Fail); }
				else if (v.Length > 0) { label.Text = $"{text}  ✔ {v.Length / 2} bytes, KCV {EmvCrypto.Kcv(v)}"; label.ForeColor = Theme.Fg(Theme.Status.Pass); }
				else { label.Text = text; label.ForeColor = color; }
			}
			box.TextChanged += (s, e) => Update();
			label.Disposed += (s, e) => Base.Remove(label);
			Update();
		}

		public static bool IsValid(TextBox box, bool optional = true) => Problem(box.Text, optional) == null;

		private static Label? LabelOf(TextBox box)
		{
			for (Control? c = box.Parent; c != null; c = c.Parent)
				if (c is TableLayoutPanel t && t.GetControlFromPosition(0, 0) is Label l) return l;
			return null;
		}
	}
}
