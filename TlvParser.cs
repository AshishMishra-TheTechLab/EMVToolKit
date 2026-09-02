namespace TLV_Parser
{
	public class TlvParser
	{
		public static List<Tlv> Parse(string hexString)
		{
			byte[] data = HexStringToByteArray(hexString);
			return Parse(data, 0, data.Length);
		}

		private static List<Tlv> Parse(byte[] data, int offset, int length)
		{
			var tlvs = new List<Tlv>();
			int index = offset;

			while (index < offset + length)
			{
				// Parse Tag
				string tag = data[index++].ToString("X2");
				if ((Convert.ToByte(tag, 16) & 0x1F) == 0x1F)
				{
					// Multi-byte tag
					while ((data[index] & 0x80) == 0x80)
					{
						tag += data[index++].ToString("X2");
					}
					tag += data[index++].ToString("X2");
				}

				// Parse Length
				int lenByte = data[index++];
				int len;
				if ((lenByte & 0x80) == 0x80)
				{
					int numOfLenBytes = lenByte & 0x7F;
					len = 0;
					for (int i = 0; i < numOfLenBytes; i++)
					{
						len = (len << 8) + data[index++];
					}
				}
				else
				{
					len = lenByte;
				}

				// Parse Value
				byte[] valueBytes = new byte[len];
				Array.Copy(data, index, valueBytes, 0, len);
				index += len;

				var tlv = new Tlv
				{
					Tag = tag,
					Length = len,
					Value = BitConverter.ToString(valueBytes).Replace("-", "")
				};

				// Check for constructed tag (bit 6 of the first byte)
				if ((Convert.ToByte(tag.Substring(0, 2), 16) & 0x20) == 0x20)
				{
					tlv.Children = Parse(valueBytes, 0, valueBytes.Length);
				}

				tlvs.Add(tlv);
			}

			return tlvs;
		}

		private static byte[] HexStringToByteArray(string hex)
		{
			int len = hex.Length;
			byte[] result = new byte[len / 2];
			for (int i = 0; i < len; i += 2)
			{
				result[i / 2] = Convert.ToByte(hex.Substring(i, 2), 16);
			}
			return result;
		}
	}
}
