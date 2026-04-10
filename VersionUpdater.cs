using System.Text.RegularExpressions;

namespace TLV_Parser
{
	public static class VersionUpdater
	{
		public static void UpdateVersion()
		{
			try
			{
				string assemblyInfoPath = "D:\\Code\\TLV_Parser\\AssemblyInfo.cs";

				if (!File.Exists(assemblyInfoPath))
				{
					throw new FileNotFoundException("AssemblyInfo.cs not found", assemblyInfoPath);
				}

				string content = File.ReadAllText(assemblyInfoPath);

				// Get current date and time for versioning
				DateTime now = DateTime.Now;
				// Build number: YYMMDD (e.g., 250612 for 2025-06-12)
				int buildNumber = (now.Year % 100) * 10000 + now.Month * 100 + now.Day;
				// Revision: HHMM (e.g., 1749 for 5:49 PM)
				int revision = now.Hour * 100 + now.Minute;

				// Update AssemblyVersion and AssemblyFileVersion to reflect current build
				string versionPattern = @"\[assembly: AssemblyVersion\(""(\d+\.\d+\.)\*\.?\*?""\)\]";
				string fileVersionPattern = @"\[assembly: AssemblyFileVersionAttribute\(""(\d+\.\d+\.)\*\.?\*?""\)\]";

				// Set version to 1.0.Build.Revision (e.g., 1.0.250612.1749)
				string newVersion = $"[assembly: AssemblyVersion(\"1.0.{buildNumber}.{revision}\")]";
				string newFileVersion = $"[assembly: AssemblyFileVersionAttribute(\"1.0.{buildNumber}.{revision}\")]";

				content = Regex.Replace(content, versionPattern, newVersion);
				content = Regex.Replace(content, fileVersionPattern, newFileVersion);

				File.WriteAllText(assemblyInfoPath, content);
				Console.WriteLine($"Updated version to 1.0.{buildNumber}.{revision}");
			}
			catch (Exception ex)
			{
				Console.WriteLine($"Error updating version: {ex.Message}");
			}
		}
	}
}
