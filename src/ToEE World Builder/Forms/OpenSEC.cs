using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Helpers;

namespace WorldBuilder.Forms
{
	public partial class OpenSEC : Form
	{
		public string FileToOpen = "";
		private readonly List<string> sectorNames = new List<string>();
		private static readonly string sectorsPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Sectors");

		public OpenSEC()
		{
			InitializeComponent();
		}

		private void OpenSEC_Load(object sender, EventArgs e)
		{
			if (!Directory.Exists(sectorsPath))
			{
				MessageBox.Show("Critical Error 003: installation of ToEE World Editor may be corrupt. Please reinstall.",
								"Critical Error",
								MessageBoxButtons.OK,
								MessageBoxIcon.Error);
				Close();
				return;
			}

			string[] secs = Directory.GetFiles(sectorsPath, "*.sec");
			sectorNames.Clear();
			SEC_LIST.Items.Clear();

			byte X, Y;
			int mX, mY, MX, MY;
			foreach (string sec in secs)
			{
				string sectorName = Path.GetFileNameWithoutExtension(sec);
				uint sectorId;
				if (!uint.TryParse(sectorName, out sectorId))
					continue;

				SecHelper.GetXY(sectorName, out X, out Y);
				SecHelper.GetMinMax(sectorName, out mY, out MY, out mX, out MX);
				sectorNames.Add(sectorName);
				SEC_LIST.Items.Add(string.Format("{0,-20}\t(SX = {1}; SY = {2})\t\tCoordinates from ({3}; {4}) to ({5}; {6})", sectorName, X, Y, mX, mY, MX, MY));
			}
		}

		private void SEC_LIST_SelectedIndexChanged(object sender, EventArgs e)
		{
			if (SEC_LIST.SelectedIndex != -1)
				btnOpen.Enabled = true;
			else
				btnOpen.Enabled = false;
		}

		private void btnOpen_Click(object sender, EventArgs e)
		{
			int index = SEC_LIST.SelectedIndex;
			if (index < 0 || index >= sectorNames.Count)
				return;
			FileToOpen = sectorNames[index];
		}
	}
}