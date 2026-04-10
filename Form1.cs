using System.Text;

namespace TLV_Parser
{
	public partial class Form1 : Form
	{
		private TextBox txtInput;
		//private TextBox txtOutput;
		private Button btnParse;
		private Button btnClear;
		private Button btnSave;
		private Label lblStatus;
		private RichTextBox txtOutput;
		public Form1()
		{
			InitializeComponent();
			this.Resize += Form_Resize;
		}
		private void Form_Resize(object sender, EventArgs e)
		{
			if (txtOutput != null)// && lblOutput != null
			{
				txtOutput.Height = this.ClientSize.Height - txtOutput.Top - 12;
			}
		}

		private void BtnCopy_Click(object sender, EventArgs e)
		{
			if (!string.IsNullOrWhiteSpace(txtOutput.Text))
			{
				Clipboard.SetText(txtOutput.Text);
				lblStatus.Text = "Output copied to clipboard!";
				lblStatus.ForeColor = System.Drawing.Color.DarkGreen;

				// Optional: Reset status after 3 seconds
				Task.Delay(3000).ContinueWith(t =>
				{
					if (lblStatus.InvokeRequired)
						lblStatus.Invoke(new Action(() => { lblStatus.Text = "Ready"; }));
				});
			}
		}

		private void BtnOpenDecoder_Click(object sender, EventArgs e)
		{
			try
			{
				CompareForm compareForm = new CompareForm();
				compareForm.Show();
			}
			catch (Exception ex)
			{
				MessageBox.Show(ex.Message,"Exception");
			}
			
		}

		private void BtnBrowse_Click(object sender, EventArgs e)
		{
			using (OpenFileDialog openFileDialog = new OpenFileDialog())
			{
				openFileDialog.Title = "Select EMV Data File";
				openFileDialog.Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*";
				openFileDialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

				if (openFileDialog.ShowDialog() == DialogResult.OK)
				{
					try
					{
						string fileContent = File.ReadAllText(openFileDialog.FileName);
						txtInput.Text = fileContent.Trim();
						lblStatus.Text = $"Loaded: {Path.GetFileName(openFileDialog.FileName)}";
						lblStatus.ForeColor = Color.DarkGreen;
					}
					catch (Exception ex)
					{
						MessageBox.Show($"Error loading file:\n{ex.Message}", "Error",
							MessageBoxButtons.OK, MessageBoxIcon.Error);
						lblStatus.Text = "Failed to load file";
						lblStatus.ForeColor = Color.Red;
					}
				}
			}
		}
		private void DisplayColoredOutput(string rawText)
		{
			txtOutput.Clear();
			if (string.IsNullOrWhiteSpace(rawText)) return;

			var lines = rawText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

			foreach (var line in lines)
			{
				if (string.IsNullOrWhiteSpace(line))
				{
					txtOutput.AppendText("\n");
					continue;
				}

				ColorizeDetailedLine(line);
				txtOutput.AppendText("\n");
			}
		}
		private void ColorizeDetailedLine(string line)
		{
			// Reset selection
			txtOutput.SelectionStart = txtOutput.TextLength;
			txtOutput.SelectionLength = 0;
			txtOutput.SelectionColor = Color.Black;

			// Keep the original leading spaces (indentation) first
			int leadingSpaces = line.Length - line.TrimStart().Length;
			if (leadingSpaces > 0)
			{
				txtOutput.SelectionColor = Color.Black;
				txtOutput.AppendText(line.Substring(0, leadingSpaces));
			}

			string content = line.Trim();

			// Split the content by comma
			string[] parts = content.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

			bool isFirstPart = true;

			foreach (string part in parts)
			{
				string p = part.Trim();
				if (string.IsNullOrEmpty(p)) continue;

				if (!isFirstPart)
				{
					txtOutput.SelectionColor = Color.Black;
					txtOutput.AppendText(", ");
				}

				// Color each field
				if (p.StartsWith("DGI:"))
				{
					txtOutput.SelectionColor = Color.DarkBlue;
					txtOutput.AppendText(p);
				}
				else if (p.StartsWith("Tag:"))
				{
					txtOutput.SelectionColor = Color.DarkRed;
					txtOutput.AppendText(p);
				}
				else if (p.StartsWith("Tag Name:"))
				{
					txtOutput.SelectionColor = Color.Black;
					txtOutput.AppendText("Tag Name:");
					txtOutput.SelectionColor = Color.Teal;
					txtOutput.AppendText(p.Substring("Tag Name:".Length));
				}
				else if (p.StartsWith("Length:"))
				{
					txtOutput.SelectionColor = Color.Black;
					txtOutput.AppendText("Length:");
					txtOutput.SelectionColor = Color.OrangeRed;
					txtOutput.AppendText(p.Substring("Length:".Length));
				}
				else if (p.StartsWith("Value:"))
				{
					txtOutput.SelectionColor = Color.Black;
					txtOutput.AppendText("Value:");
					txtOutput.SelectionColor = Color.DarkViolet;
					txtOutput.AppendText(p.Substring("Value:".Length));
				}
				else
				{
					txtOutput.SelectionColor = Color.DarkGreen;
					txtOutput.AppendText(p);
				}

				isFirstPart = false;
			}
		}
		private void BtnParse_Click(object sender, EventArgs e)
		{
			try
			{
				lblStatus.Text = "?  Parsing...";
				lblStatus.ForeColor = Color.FromArgb(195, 120, 20);

				var parser = new EmvTlvParser();
				var parsed = parser.ParseEmvData(txtInput.Text.Trim());

				parser.FormatOutputColored(txtOutput, parsed);

				lblStatus.Text = $"?  Done — {CountAll(parsed)} tags";
				lblStatus.ForeColor = Color.FromArgb(34, 163, 105);
			}
			catch (Exception ex)
			{
				lblStatus.Text = "?  Error";
				lblStatus.ForeColor = Color.FromArgb(190, 45, 45);
				MessageBox.Show(ex.Message, "Parse Error",
					MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		private int CountAll(List<EmvTlvParser.TlvData> items)
		{
			int count = items.Count;
			foreach (var item in items)
				count += CountAll(item.Children);
			return count;
		}
		//private void BtnParse_Click(object sender, EventArgs e)
		//{
		//	try
		//	{
		//		lblStatus.Text = "Parsing...";
		//		lblStatus.ForeColor = System.Drawing.Color.DarkBlue;
		//		Application.DoEvents();

		//		if (string.IsNullOrWhiteSpace(txtInput.Text))
		//		{
		//			throw new Exception("Input EMV data is empty.");
		//		}

		//		var parser = new EmvTlvParser();
		//		var parsedData = parser.ParseEmvData(txtInput.Text.Trim());
		//		var output = new StringBuilder();

		//		foreach (var tlv in parsedData)
		//		{
		//			output.AppendLine(tlv.ToString());
		//		}
		//		string yourParsedString = output.ToString();
		//		//DisplayColoredOutput(output.ToString());
		//		DisplayColoredOutput(yourParsedString);
		//		//txtOutput.Text = output.ToString();
		//		lblStatus.Text = $"Success: Parsed {parsedData.Count} TLV entries.";
		//		lblStatus.ForeColor = System.Drawing.Color.DarkGreen;
		//		//txtOutput.ForeColor = System.Drawing.Color.DarkBlue;
		//	}
		//	catch (Exception ex)
		//	{
		//		txtOutput.Text = $"Error: {ex.Message}\nStack Trace:\n{ex.StackTrace}";
		//		lblStatus.Text = "Error: Parsing failed.";
		//		lblStatus.ForeColor = System.Drawing.Color.Red;
		//		MessageBox.Show($"Error parsing EMV data: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
		//	}
		//}

		private void BtnClear_Click(object sender, EventArgs e)
		{
			txtInput.Text = string.Empty;
			txtOutput.Text = string.Empty;
			lblStatus.Text = "Ready";
			lblStatus.ForeColor = System.Drawing.Color.DarkGreen;
		}
		private void BtnSave_Click(object sender, EventArgs e)
		{
			if (string.IsNullOrWhiteSpace(txtOutput.Text))
			{
				MessageBox.Show("No parsed output to save.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}

			using (var saveDialog = new SaveFileDialog())
			{
				saveDialog.Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*";
				saveDialog.Title = "Save Parsed Output";
				saveDialog.DefaultExt = "txt";
				saveDialog.FileName = $"EMV_Output_{DateTime.Now:yyyyMMdd_HHmmss}.txt";

				if (saveDialog.ShowDialog() == DialogResult.OK)
				{
					try
					{
						File.WriteAllText(saveDialog.FileName, txtOutput.Text);
						lblStatus.Text = $"Output saved to {saveDialog.FileName}";
						lblStatus.ForeColor = System.Drawing.Color.DarkGreen;
					}
					catch (Exception ex)
					{
						lblStatus.Text = "Error: Failed to save output.";
						lblStatus.ForeColor = System.Drawing.Color.Red;
						MessageBox.Show($"Error saving output: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
					}
				}
			}
		}
	}
}
