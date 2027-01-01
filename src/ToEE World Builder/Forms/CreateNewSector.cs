using System;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Helpers;

namespace WorldBuilder.Forms
{
	public partial class CreateNewSector : Form
	{
		private static readonly string SectorsPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Sectors");
		public string FileToOpen = "";
		public int maxX = -1;
		public int maxY = -1;
		public int minX = -1;
		public int minY = -1;

		public CreateNewSector()
		{
			InitializeComponent();
			btnOK.DialogResult = DialogResult.None;
		}

		private void btnOK_Click(object sender, EventArgs e)
		{
			int CX, CY;
			if (rbObjCoords.Checked)
			{
				if (!int.TryParse(ObjX.Text.Trim(), out CX) || !int.TryParse(ObjY.Text.Trim(), out CY) ||
					CX < 0 || CX > 0x3FFF || CY < 0 || CY > 0x0FFF)
				{
					MessageBox.Show("Illegal object coordinates entered! X must be in range [0..16383] and Y in range [0..4095].",
									"Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
					FileToOpen = "";
					this.DialogResult = DialogResult.None;
					return;
				}

				FileToOpen = SecHelper.GetSectorCorrespondence(CX, CY).ToString();
				SecHelper.GetMinMax(FileToOpen, out minY, out maxY, out minX, out maxX);
			}
			else
			{
				if (!int.TryParse(SecX.Text.Trim(), out CX) || !int.TryParse(SecY.Text.Trim(), out CY) ||
					CX < 0 || CY < 0 || CX > 31 || CY > 31)
				{
					MessageBox.Show("Illegal value entered for sector coordinates! (Note: in ToEE the sector coordinates usually don't go past 15)",
									"Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
					FileToOpen = "";
					this.DialogResult = DialogResult.None;
					return;
				}

				FileToOpen = SecHelper.GetSecNameFromXY(CX, CY).ToString();
				SecHelper.GetMinMax(FileToOpen, out minY, out maxY, out minX, out maxX);
			}

			if (File.Exists(Path.Combine(SectorsPath, FileToOpen + ".sec")))
			{
				if (MessageBox.Show("Warning: the sector file you specified already exists. It will be overwritten. Are you sure you want to continue?",
									"Please confirm operation", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.No)
				{
					FileToOpen = "";
					this.DialogResult = DialogResult.None;
					return;
				}
			}

			this.DialogResult = DialogResult.OK;
		}
	}
}