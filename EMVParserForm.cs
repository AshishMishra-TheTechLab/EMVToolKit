using System.Text;

namespace TLV_Parser
{
	public partial class EMVParserForm : Form
	{
		private TextBox txtInput;
		private TextBox txtOutput;
		private Button btnParse;
		public EMVParserForm()
		{
			InitializeComponent();
			
		}

		private void BtnParse_Click(object sender, EventArgs e)
		{
			try
			{
				string input = txtInput.Text.Trim();
				if (string.IsNullOrEmpty(input))
				{
					MessageBox.Show("Please enter EMV data to parse.", "Input Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
					return;
				}

				string result = ParseEMVData(input);
				txtOutput.Text = result;
			}
			catch (Exception ex)
			{
				MessageBox.Show($"Error parsing EMV data: {ex.Message}", "Parsing Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
			}
		}

		private string ParseEMVData(string input)
		{
			StringBuilder output = new StringBuilder();
			// Remove XEMV, PPSE, XPSE
			input = input.Replace("XEMV", "").Replace("PPSE", "").Replace("XPSE", "");

			// Split by separators (~ and -)
			string[] segments = input.Split(new[] { '~', '-' }, StringSplitOptions.RemoveEmptyEntries);

			foreach (string segment in segments)
			{
				try
				{
					string cleanedSegment = segment.Trim();
					if (cleanedSegment.Length < 4)
					{
						output.AppendLine($"Invalid segment: {cleanedSegment} (too short)");
						continue;
					}

					// Extract DGI (first 4 characters)
					string dgi = cleanedSegment.Substring(0, 4);
					string data = cleanedSegment.Substring(4);

					// Check if DGI requires special handling
					string[] specialDGIs = { "8000", "8201", "8202", "8203", "8204", "8205", "A006", "A016" };
					bool isSpecialDGI = Array.Exists(specialDGIs, s => s == dgi);

					output.AppendLine($"DGI: {dgi}");

					if (isSpecialDGI)
					{
						// Handle special DGIs with length
						if (data.StartsWith("81"))
						{
							string lengthHex = data.Substring(2, 2);
							int length = Convert.ToInt32(lengthHex, 16);
							string value = data.Substring(4, length * 2);
							output.AppendLine($"  Length: {length}");
							output.AppendLine($"  Value: {value}");
							ParseTLV(value, output, 1);
						}
						else if (data.StartsWith("82"))
						{
							string lengthHex = data.Substring(4, 2);
							int length = Convert.ToInt32(lengthHex, 16);
							string value = data.Substring(6, length * 2);
							output.AppendLine($"  Length: {length}");
							output.AppendLine($"  Value: {value}");
							ParseTLV(value, output, 1);
						}
						else
						{
							output.AppendLine($"  Value: {data}");
							ParseTLV(data.Substring(2), output, 1);
						}
					}
					else
					{
						// Normal TLV parsing
						ParseTLV(data.Substring(2), output, 1);
					}
					output.AppendLine();
				}
				catch (Exception ex)
				{
					output.AppendLine($"Error processing segment '{segment}': {ex.Message}");
				}
			}

			return output.ToString();
		}

		private void ParseTLV(string data, StringBuilder output, int indentLevel)
		{
			string indent = new string(' ', indentLevel * 2);
			int index = 0;

			while (index < data.Length)
			{
				try
				{
					if (index + 2 > data.Length)
					{
						output.AppendLine($"{indent}Invalid TLV: Incomplete tag at position {index}");
						break;
					}

					// Read tag
					string tag = data.Substring(index, 2);
					index += 2;

					// Check for 2-byte tag
					if (data.Length > index && (data[index - 2] == '9' || data[index - 2] == '5') && data[index - 1] == 'F')
					{
						if (index + 2 > data.Length)
						{
							output.AppendLine($"{indent}Invalid TLV: Incomplete 2-byte tag at position {index}");
							break;
						}
						tag += data.Substring(index, 2);
						index += 2;
					}

					// Tags without length (9F26, 9F48)
					string[] noLengthTag = { "9F26" };
					if (Array.Exists(noLengthTag, t => t == tag))
					{
						if (index + 14 > data.Length) // Assuming 8 bytes (16 hex chars) for these tags
						{
							output.AppendLine($"{indent}Invalid TLV: Incomplete value for tag {tag}");
							break;
						}
						string value = data.Substring(index, 14);
						output.AppendLine($"{indent}Tag: {tag}, Value: {value}");
						index += 14;
						continue;
					}
					string[] noLengthTags = { "9F48" };
					if (Array.Exists(noLengthTags, t => t == tag))
					{
						if (index + 4 > data.Length) // Assuming 8 bytes (16 hex chars) for these tags
						{
							output.AppendLine($"{indent}Invalid TLV: Incomplete value for tag {tag}");
							break;
						}
						string value = data.Substring(index, 4);
						output.AppendLine($"{indent}Tag: {tag}, Value: {value}");
						index += 4;
						continue;
					}
					// Read length
					if (index >= data.Length)
					{
						output.AppendLine($"{indent}Invalid TLV: Missing length for tag {tag}");
						break;
					}

					int length;
					if (data[index] == '8' && index + 1 < data.Length && data[index + 1] == '1')
					{
						if (index + 3 > data.Length)
						{
							output.AppendLine($"{indent}Invalid TLV: Incomplete length for tag {tag}");
							break;
						}
						string lengthHex = data.Substring(index + 2, 2);
						length = Convert.ToInt32(lengthHex, 16);
						index += 4;
					}
					else
					{
						string lengthHex = data.Substring(index, 2);
						length = Convert.ToInt32(lengthHex, 16);
						index += 2;
					}

					// Read value
					if (index + length * 2 > data.Length)
					{
						output.AppendLine($"{indent}Invalid TLV: Incomplete value for tag {tag}");
						break;
					}

					string valueData = data.Substring(index, length * 2);
					output.AppendLine($"{indent}Tag: {tag}, Length: {length.ToString("X2")}, Value: {valueData}");
					index += length * 2;

					// Recursively parse constructed tags
					if (IsConstructedTag(tag))
					{
						ParseTLV(valueData, output, indentLevel + 1);
					}
				}
				catch (FormatException ex)
				{
					output.AppendLine($"{indent}Error parsing TLV at position {index}: Invalid hex format ({ex.Message})");
					break;
				}
				catch (Exception ex)
				{
					output.AppendLine($"{indent}Error parsing TLV at position {index}: {ex.Message}");
					break;
				}
			}
		}

		private bool IsConstructedTag(string tag)
		{
			// Check if tag is constructed (bit 6 of first byte is 1)
			if (tag.Length < 2)
				return false;
			int firstByte = Convert.ToInt32(tag.Substring(0, 2), 16);
			return (firstByte & 0x20) == 0x20;
		}
	}
}
