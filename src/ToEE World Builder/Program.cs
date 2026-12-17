using System;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Forms;

namespace WorldBuilder
{
	internal static class Program
	{
		public static Form Splash;

		[STAThread]
		static void Main()
		{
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