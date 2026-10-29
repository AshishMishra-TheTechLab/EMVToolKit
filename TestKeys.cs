using System;
using System.Collections.Generic;
using System.IO;

namespace TLV_Parser
{
	// ── TEST KEY MATERIAL ────────────────────────────────────────────────
	// Loaded from a small key = value text file (same style as the key-pair
	// files the CA tab writes). Synthetic test keys only; never production.
	//
	//   IMK_AC  = 0123456789ABCDEFFEDCBA9876543210   (required, 16 or 24 bytes)
	//   IMK_SMI = …                                  (optional, defaults to IMK_AC)
	//   IMK_SMC = …                                  (optional, defaults to IMK_AC)
	//   CVK     = B3D338CE5BB3DA89B3A27664E9EA9494   (optional, for the iCVV check)
	//   CVN     = 18                                 (10 | 18 | CSK | MCHIP; default CSK)
	//   SCRIPT_MAC = EMV                             (EMV | LEGACY; issuer script MAC input order, default EMV)
	//   ATC     = 0001   UN = 12345678               (optional reference-transaction values)
	public sealed class TestKeys
	{
		public string ImkAc = "", ImkSmi = "", ImkSmc = "", Cvk = "";
		public EmvCrypto.AcMethod Method = EmvCrypto.AcMethod.EmvCsk;
		public string Atc = "0001", Un = "12345678";
		public EmvCrypto.ScriptMacOrder ScriptMacOrder = EmvCrypto.ScriptMacOrder.Emv;
		public int? CvcOffset;                 // 0-based position (0 = first digit) of the CVC / iCVV in the track 2 discretionary data; null = search
		public string Label = "";

		public bool HasImk => ImkAc.Length > 0;
		public bool HasCvk => Cvk.Length > 0;

		public static TestKeys Load(string path)
		{
			var k = Parse(File.ReadAllText(path));
			k.Label = Path.GetFileName(path);
			return k;
		}

		public static TestKeys Parse(string text)
		{
			var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var raw in text.Split('\n'))
			{
				string line = raw.Trim();
				if (line.Length == 0 || line.StartsWith("#") || !line.Contains('=')) continue;
				int eq = line.IndexOf('=');
				values[line[..eq].Trim()] = line[(eq + 1)..].Trim().Split(' ', '\t')[0].Trim().ToUpperInvariant();
			}

			var k = new TestKeys();
			k.ImkAc = Key(values, "IMK_AC", "IMK", "MDK_AC", "MDK");
			k.ImkSmi = Key(values, "IMK_SMI", "IMK_MAC", "MDK_SMI") is { Length: > 0 } smi ? smi : k.ImkAc;
			k.ImkSmc = Key(values, "IMK_SMC", "IMK_ENC", "MDK_SMC") is { Length: > 0 } smc ? smc : k.ImkAc;
			k.Cvk = Key(values, "CVK");
			if (values.TryGetValue("CVN", out var cvn)) k.Method = EmvCrypto.ParseMethod(cvn);
			if (values.TryGetValue("SCRIPT_MAC", out var order))
				k.ScriptMacOrder = order switch
				{
					"EMV" => EmvCrypto.ScriptMacOrder.Emv,
					"LEGACY" => EmvCrypto.ScriptMacOrder.Legacy,
					_ => throw new InvalidDataException("SCRIPT_MAC must be EMV or LEGACY.")
				};
			if (values.TryGetValue("ATC", out var atc) && HexUtil.IsHex(atc) && atc.Length == 4) k.Atc = atc;
			if (values.TryGetValue("UN", out var un) && HexUtil.IsHex(un) && un.Length == 8) k.Un = un;
			if ((values.TryGetValue("CVC_OFFSET", out var off) || values.TryGetValue("CVV_OFFSET", out off)) && int.TryParse(off, out int o) && o > 0) k.CvcOffset = o;

			if (!k.HasImk && !k.HasCvk)
				throw new InvalidDataException("No IMK_AC or CVK found. Expected lines like IMK_AC = <32 or 48 hex chars>.");
			return k;
		}

		private static string Key(Dictionary<string, string> values, params string[] names)
		{
			foreach (var n in names)
			{
				if (!values.TryGetValue(n, out var v) || v.Length == 0) continue;
				if (!HexUtil.IsHex(v) || (v.Length != 32 && v.Length != 48))
					throw new InvalidDataException($"{n} must be 32 or 48 hex characters.");
				return v;
			}
			return "";
		}

		public override string ToString() =>
			$"{Label} · IMK-AC kcv {(HasImk ? EmvCrypto.Kcv(ImkAc) : "—")} · {EmvCrypto.MethodName(Method)}{(HasCvk ? " · CVK" : "")}";
	}
}
