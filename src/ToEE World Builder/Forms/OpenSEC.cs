using System;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Helpers;

namespace WorldBuilder.Forms
{
	public partial class OpenSEC : Form
	{
		public string FileToOpen = "";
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
			if (SEC_LIST.SelectedIndex == -1)
				return;

			string[] parts = SEC_LIST.Items[SEC_LIST.SelectedIndex].ToString().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
			if (parts.Length == 0)
				return;
			FileToOpen = parts[0];
		}
	}
}