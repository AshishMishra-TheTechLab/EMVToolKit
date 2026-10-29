using System.Text;

namespace TLV_Parser
{
	// A MULTOS Application Load Unit: an 8-byte MCD number, then six records,
	// each a 2-byte big-endian length and its bytes: code, data, DIR, FCI,
	// application signature, KTU. An unprotected ALU (no signature, no KTU)
	// carries the personalisation data, keys included, in clear.
	public sealed class AluFile
	{
		public string Mcd = "";
		public byte[] Code = Array.Empty<byte>(), Data = Array.Empty<byte>(), Dir = Array.Empty<byte>(), Fci = Array.Empty<byte>(), Signature = Array.Empty<byte>(), Ktu = Array.Empty<byte>();
		public int DataOffset;                      // where the data record's bytes start in the file
		public readonly List<AluRecord> Records = new();
		public readonly List<AluKey> Keys = new();
		public readonly List<string> FciEntries = new();   // each SELECT response held in the FCI record (hex)
		public string Aid = "", Pan = "", Psn = "", KeyProfileName = "";

		public bool Protected => Signature.Length > 0 || Ktu.Length > 0;
		public bool McdBound => Mcd.Trim('0').Length > 0;
		public string DirHex => HexUtil.Hex(Dir);

		public static bool LooksLikeAlu(byte[] b) => TryParse(b, out _, out _);

		// The six length-prefixed records must fill the file exactly.
		public static bool TryParse(byte[] b, out AluFile alu, out string error)
		{
			alu = new AluFile();
			error = "";
			if (b.Length < 8 + 12) { error = "The file is too short to be an ALU."; return false; }
			alu.Mcd = HexUtil.Hex(b, 0, 8);
			int o = 8;
			var parts = new byte[6][];
			for (int i = 0; i < 6; i++)
			{
				if (o + 2 > b.Length) { error = "The file ends inside the ALU record lengths."; return false; }
				int len = (b[o] << 8) | b[o + 1];
				if (o + 2 + len > b.Length) { error = $"Record {i + 1} claims {len} bytes but the file ends first."; return false; }
				if (i == 1) alu.DataOffset = o + 2;
				parts[i] = b.Skip(o + 2).Take(len).ToArray();
				o += 2 + len;
			}
			if (o != b.Length) { error = $"The ALU records end at byte {o} but the file has {b.Length} bytes."; return false; }
			(alu.Code, alu.Data, alu.Dir, alu.Fci, alu.Signature, alu.Ktu) = (parts[0], parts[1], parts[2], parts[3], parts[4], parts[5]);
			alu.SplitFci();
			alu.FindRecords();
			alu.Aid = Ber.Find(Ber.Find(alu.DirHex, "61") ?? "", "4F") ?? alu.FciEntries.Select(f => Ber.Find(Ber.Inner6F(f), "84")).FirstOrDefault(x => x != null) ?? "";
			foreach (var r in alu.Records)
			{
				// PAN and PSN from the same, personalised record (blank templates hold zeros).
				if (alu.Pan.Length == 0 && Ber.Find(r.Body, "5A") is { } pan && pan.Trim('0').Length > 0)
				{
					alu.Pan = pan.TrimEnd('F', 'f');
					alu.Psn = Ber.Find(r.Body, "5F34") ?? "";
				}
			}
			return true;
		}

		// The FCI record holds one or more SELECT responses, each preceded by a
		// 1-byte length (contact, then contactless); zero bytes pad the rest.
		private void SplitFci()
		{
			int i = 0;
			while (i < Fci.Length && Fci[i] != 0)
			{
				int len = Fci[i];
				if (i + 1 + len > Fci.Length) break;
				FciEntries.Add(HexUtil.Hex(Fci, i + 1, len));
				i += 1 + len;
			}
			if (FciEntries.Count == 0 && Fci.Length > 0 && Fci[0] == 0x6F) FciEntries.Add(HexUtil.Hex(Fci).TrimEnd('0'));
		}

		// The READ RECORD templates (70) are kept intact in the data record. A
		// candidate counts only when its body parses exactly into known EMV tags,
		// so key material that happens to start with 70 is not taken for one.
		private void FindRecords()
		{
			int i = 0;
			while (i < Data.Length)
			{
				if (Data[i] == 0x70 && TryTemplate(Data, i, out int end, out string body))
				{
					Records.Add(new AluRecord { Number = Records.Count + 1, Offset = i, Length = end - i, Body = body, Raw = HexUtil.Hex(Data, i, end - i) });
					i = end;
				}
				else i++;
			}
		}

		private static bool TryTemplate(byte[] d, int i, out int end, out string body)
		{
			end = 0; body = "";
			if (i + 2 > d.Length) return false;
			int len, hdr;
			if (d[i + 1] < 0x80) { len = d[i + 1]; hdr = 2; }
			else if (d[i + 1] == 0x81 && i + 3 <= d.Length) { len = d[i + 2]; hdr = 3; if (len < 0x80) return false; }
			else return false;
			if (len < 3 || i + hdr + len > d.Length) return false;
			body = HexUtil.Hex(d, i + hdr, len);
			var items = StrictTlv(body);
			// Every tag must be a known EMV / scheme tag or a private-class one (DFxx,
			// scheme proprietary), and at least one must be known.
			if (items == null || items.Count == 0 || !items.Any(t => IsKnownTag(t.Tag)) || !items.All(t => IsKnownTag(t.Tag) || IsPrivate(t.Tag))) return false;
			end = i + hdr + len;
			return true;
		}

		// TLV parsed without skipping padding; null unless the input is consumed exactly.
		public static List<(string Tag, string Value)>? StrictTlv(string hex)
		{
			var list = new List<(string, string)>();
			int i = 0;
			while (i < hex.Length)
			{
				if (i + 4 > hex.Length) return null;
				string tag = hex.Substring(i, 2); i += 2;
				if ((Convert.ToInt32(tag, 16) & 0x1F) == 0x1F)
				{
					do { if (i + 2 > hex.Length) return null; tag += hex.Substring(i, 2); i += 2; }
					while ((Convert.ToInt32(tag.Substring(tag.Length - 2), 16) & 0x80) != 0 && tag.Length < 6);
				}
				if (i + 2 > hex.Length) return null;
				int len = Convert.ToInt32(hex.Substring(i, 2), 16); i += 2;
				if (len == 0x81) { if (i + 2 > hex.Length) return null; len = Convert.ToInt32(hex.Substring(i, 2), 16); i += 2; }
				else if (len == 0x82) { if (i + 4 > hex.Length) return null; len = Convert.ToInt32(hex.Substring(i, 4), 16); i += 4; }
				else if (len > 0x80) return null;
				if (i + len * 2 > hex.Length) return null;
				list.Add((tag.ToUpperInvariant(), hex.Substring(i, len * 2)));
				i += len * 2;
			}
			return list;
		}

		private static bool IsKnownTag(string tag)
		{
			if (EmvRecordTags.Contains(tag)) return true;
			var cat = TagCatalog.Current;
			return cat.Resolve(tag, null) != null || cat.Schemes.Any(sc => cat.Resolve(tag, sc) != null);
		}

		// EMV Book 3 Annex A tags a record can hold, plus the common scheme ones:
		// enough to recognise a record without the catalogue files.
		private static readonly HashSet<string> EmvRecordTags = new(StringComparer.OrdinalIgnoreCase)
		{
			"42", "4F", "50", "56", "57", "5A", "5F20", "5F24", "5F25", "5F28", "5F2D", "5F30", "5F34", "61", "6F", "70", "73", "77", "80",
			"82", "84", "87", "88", "8C", "8D", "8E", "8F", "90", "92", "93", "94", "9F05", "9F07", "9F08", "9F0B", "9F0D", "9F0E", "9F0F",
			"9F10", "9F11", "9F12", "9F13", "9F14", "9F17", "9F1F", "9F20", "9F23", "9F2D", "9F2E", "9F2F", "9F32", "9F36", "9F38", "9F3B",
			"9F42", "9F43", "9F44", "9F45", "9F46", "9F47", "9F48", "9F49", "9F4A", "9F4B", "9F4C", "9F4D", "9F4F", "9F51", "9F52", "9F53",
			"9F54", "9F56", "9F57", "9F58", "9F59", "9F5A", "9F5B", "9F5C", "9F5D", "9F5E", "9F63", "9F64", "9F65", "9F66", "9F67", "9F68",
			"9F69", "9F6B", "9F6C", "9F6E", "9F70", "9F71", "9F72", "9F73", "9F74", "9F75", "9F76", "9F77", "9F78", "9F79", "9F7C", "9F7D",
			"9F7E", "9F7F", "BF0C", "DF60", "DF61", "DF62"
		};

		private static bool IsPrivate(string tag) => (Convert.ToInt32(tag.Substring(0, 2), 16) & 0xC0) == 0xC0;

		// The card's master keys, located by deriving them from the IMKs of the
		// key profile that matches the PAN and searching the data record.
		public void FindKeys(KeyProfile? profile)
		{
			Keys.Clear();
			KeyProfileName = profile?.Name ?? "";
			if (profile == null || Pan.Length == 0) return;
			string psn = Psn.Length > 0 ? Psn : "00";
			string data = HexUtil.Hex(Data);
			foreach (var (name, imk) in new[] { ("MK-AC (application cryptograms)", profile.ImkAc), ("MK-SMI (script MAC)", profile.ImkSmi), ("MK-SMC (script encryption)", profile.ImkSmc) })
			{
				if (imk.Length is not (32 or 48)) continue;
				string mk;
				try { mk = EmvCrypto.DeriveMasterKey(Pan, psn, imk); } catch { continue; }
				int at = IndexOfHex(data, mk);
				if (at < 0) at = IndexOfHex(data, mk.Substring(0, 16) + mk.Substring(16, 16));
				Keys.Add(new AluKey { Name = name, Offset = at, Length = mk.Length / 2, Kcv = EmvCrypto.Kcv(mk), Found = at >= 0 });
			}
		}

		private static int IndexOfHex(string data, string needle)
		{
			for (int i = data.IndexOf(needle, StringComparison.OrdinalIgnoreCase); i >= 0; i = data.IndexOf(needle, i + 1, StringComparison.OrdinalIgnoreCase))
				if (i % 2 == 0) return i / 2;
			return -1;
		}

		// The parts of the data record that are not card records: the
		// application's internal area (limits, counters, keys).
		// Gaps of a few bytes between records are the application's record
		// flags, not an area of its own.
		public IEnumerable<(int Start, int Length)> InternalAreas()
		{
			int pos = 0;
			foreach (var r in Records.OrderBy(r => r.Offset))
			{
				if (r.Offset - pos >= 4) yield return (pos, r.Offset - pos);
				pos = Math.Max(pos, r.Offset + r.Length);
			}
			if (Data.Length - pos >= 4) yield return (pos, Data.Length - pos);
		}

		// The applet's version string from the DIR record (73 / DF14, e.g.
		// "vsdc_6.1.2"); the AID when there is none. Layouts are kept per applet.
		public string AppletId
		{
			get
			{
				string? df14 = Ber.Find(Ber.Find(Ber.Find(DirHex, "61") ?? "", "73") ?? "", "DF14");
				string text = df14 != null ? Sensitive.Ascii(df14).Trim() : "";
				return text.Length > 0 ? text : Aid;
			}
		}

		public string CodeKind => Code.Length <= 16 ? "reference to an application built into the chip (ROM)" : "application code (MEL)";
	}

	public sealed class AluRecord
	{
		public int Number, Offset, Length;
		public string Body = "", Raw = "";
		// Not personalised: every value zero, or a PAN of zeros (a spare template).
		public bool Blank => Body.Length > 0 && (StrictValuesZero(Body) || Ber.Find(Body, "5A") is { } pan && pan.Trim('0').Length == 0);
		private static bool StrictValuesZero(string body) => (AluFile.StrictTlv(body) ?? new()).All(t => t.Value.Trim('0').Length == 0);
	}

	public sealed class AluKey
	{
		public string Name = "", Kcv = "";
		public int Offset = -1, Length;
		public bool Found;
	}

	// ── Masking of sensitive values for display and export ───────────────
	// PAN: first 8 and last 4 digits, the middle as X, no spaces
	// (52904272XXXX3856). Track 2: the PAN masked, the rest (expiry, service
	// code, discretionary data) as on the card. Track 1 (56): the PAN digits
	// masked. The cardholder name is shown. Keys: never shown, only the KCV.
	public static class Sensitive
	{
		public static readonly HashSet<string> PanTags = new(StringComparer.OrdinalIgnoreCase) { "5A" };
		public static readonly HashSet<string> TrackTags = new(StringComparer.OrdinalIgnoreCase) { "57", "9F6B" };
		public static readonly HashSet<string> Track1Tags = new(StringComparer.OrdinalIgnoreCase) { "56" };

		public static bool IsSensitive(string tag) => PanTags.Contains(tag) || TrackTags.Contains(tag) || Track1Tags.Contains(tag);

		public static string Pan(string pan)
		{
			string p = pan.TrimEnd('F', 'f');
			return TransactionReport.MaskPan(p) ?? p;
		}

		// The PAN a sensitive value carries (5A, track 2, track 1), or null.
		public static string? PanOf(string tag, string valueHex)
		{
			if (PanTags.Contains(tag)) return valueHex.TrimEnd('F', 'f');
			if (TrackTags.Contains(tag)) { int d = valueHex.IndexOfAny(new[] { 'D', 'd' }); return d > 0 ? valueHex.Substring(0, d) : null; }
			if (Track1Tags.Contains(tag)) { var m = System.Text.RegularExpressions.Regex.Match(Ascii(valueHex), @"^%?B(\d{12,19})\^"); return m.Success ? m.Groups[1].Value : null; }
			return null;
		}

		// The value as it may be shown: masked for sensitive tags, unchanged otherwise.
		public static string Value(string tag, string valueHex)
		{
			if (PanTags.Contains(tag)) return Pan(valueHex);
			if (TrackTags.Contains(tag))
			{
				int d = valueHex.IndexOfAny(new[] { 'D', 'd' });
				if (d < 0) return new string('X', valueHex.TrimEnd('F', 'f').Length);
				return Pan(valueHex.Substring(0, d)) + "D" + valueHex.Substring(d + 1).TrimEnd('F', 'f');
			}
			if (Track1Tags.Contains(tag))
			{
				string t = Ascii(valueHex);
				return PanOf(tag, valueHex) is { } pan ? t.Replace(pan, Pan(pan)) : t;
			}
			return valueHex;
		}

		public static string Key(int bytes, string kcv) => $"•••• •••• ({bytes} bytes)  KCV {kcv}";

		// A TLV hex string with the PAN digits of every sensitive value replaced
		// by X, same lengths, for raw views and exports.
		public static string MaskTlvHex(string hex)
		{
			var items = AluFile.StrictTlv(hex);
			if (items == null) return hex;
			var sb = new StringBuilder();
			foreach (var (tag, value) in items)
			{
				string v = value;
				if (PanOf(tag, value) is { Length: > 0 } pan)
					v = Track1Tags.Contains(tag)
						? HexUtil.Hex(Encoding.ASCII.GetBytes(Ascii(value).Replace(pan, Pan(pan))))
						: value.Substring(0, 0) + Pan(pan) + value.Substring(pan.Length);
				else if ((Convert.ToInt32(tag.Substring(0, 2), 16) & 0x20) != 0) v = MaskTlvHex(value);
				sb.Append(tag).Append(HexUtil.BerLength(v.Length / 2)).Append(v);
			}
			return sb.ToString();
		}

		public static string Ascii(string hex)
		{
			try { return new string(HexUtil.Bytes(hex).Select(b => b is >= 0x20 and < 0x7F ? (char)b : '.').ToArray()); }
			catch { return ""; }
		}
	}
}
