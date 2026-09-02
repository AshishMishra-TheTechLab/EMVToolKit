namespace TLV_Parser
{
	partial class EMVParserForm
	{
		/// <summary>
		/// Required designer variable.
		/// </summary>
		private System.ComponentModel.IContainer components = null;

		/// <summary>
		/// Clean up any resources being used.
		/// </summary>
		/// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
		protected override void Dispose(bool disposing)
		{
			if (disposing && (components != null))
			{
				components.Dispose();
			}
			base.Dispose(disposing);
		}

		#region Windows Form Designer generated code

		/// <summary>
		/// Required method for Designer support - do not modify
		/// the contents of this method with the code editor.
		/// </summary>
		private void InitializeComponent()
		{
			this.Size = new System.Drawing.Size(800, 600);
			this.Text = "EMV TLV Parser";

			// Input TextBox
			txtInput = new TextBox
			{
				Multiline = true,
				ScrollBars = ScrollBars.Vertical,
				Location = new System.Drawing.Point(20, 20),
				Size = new System.Drawing.Size(740, 200),
				AcceptsTab = true,
				AcceptsReturn = true
			};

			// Parse Button
			btnParse = new Button
			{
				Text = "Parse EMV Data",
				Location = new System.Drawing.Point(20, 230),
				Size = new System.Drawing.Size(100, 30)
			};
			btnParse.Click += BtnParse_Click;

			// Output TextBox
			txtOutput = new TextBox
			{
				Multiline = true,
				ScrollBars = ScrollBars.Vertical,
				Location = new System.Drawing.Point(20, 270),
				Size = new System.Drawing.Size(740, 270),
				ReadOnly = true
			};

			this.Controls.Add(txtInput);
			this.Controls.Add(btnParse);
			this.Controls.Add(txtOutput);
		}

		#endregion
	}
}