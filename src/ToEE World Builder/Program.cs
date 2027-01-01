using System;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Forms;

namespace WorldBuilder
{
	internal static class Program
	{
		public static Form Splash;
		public static string StartupDirectory = "";

		[STAThread]
		static void Main()
		{
			try
			{
				StartupDirectory = Directory.GetCurrentDirectory();
			}
			catch (Exception)
			{
			}

			try
			{
				string appDir = Path.GetDirectoryName(Application.ExecutablePath);
				if (!string.IsNullOrEmpty(appDir) && Directory.Exists(appDir))
					Directory.SetCurrentDirectory(appDir);
			}
			catch (Exception)
			{
			}

			Application.EnableVisualStyles();
			Splash = new Splash();
			Splash.Show();
			Splash.Refresh();
			Application.Run(new Worlded());
		}
	}
}