namespace TLV_Parser
{
	internal static class Program
	{
		/// <summary>
		///  The main entry point for the application.
		/// </summary>
		[STAThread]
		static void Main()
		{
			// To customize application configuration such as set high DPI settings or default font,        EMVParserForm
			// see https://aka.ms/applicationconfiguration.
			VersionUpdater.UpdateVersion();
			ApplicationConfiguration.Initialize();
			Application.Run(new Form1());//Form1
		}
	}
}