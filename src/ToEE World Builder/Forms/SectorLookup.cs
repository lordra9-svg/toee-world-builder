using System;
using System.Collections.Generic;
using System.Windows.Forms;
using WorldBuilder.Helpers;

namespace WorldBuilder.Forms
{
	public partial class SectorLookup : Form
	{
		public SectorLookup()
		{
			InitializeComponent();
		}

		private void btnLookup1_Click(object sender, EventArgs e)
		{
			try
			{
				int x, y;
				if (!int.TryParse(ObjX.Text.Trim(), out x) || !int.TryParse(ObjY.Text.Trim(), out y))
					throw new FormatException();
				Sec1.Text = SecHelper.GetSectorCorrespondence(x, y).ToString() + ".sec";
			}
			catch (Exception)
			{
				Sec1.Text = "UNDECIDED";
				MessageBox.Show("Error: illegal parameters passed as X and Y coordinates!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}

		private void btnLookup2_Click(object sender, EventArgs e)
		{
			try
			{
				lstSecs.Items.Clear();
				int _fromX, _fromY, _toX, _toY;
				if (!int.TryParse(fromX.Text.Trim(), out _fromX) || !int.TryParse(fromY.Text.Trim(), out _fromY) ||
					!int.TryParse(toX.Text.Trim(), out _toX) || !int.TryParse(toY.Text.Trim(), out _toY))
					throw new FormatException();

				if (_fromX > _toX || _fromY > _toY || _fromX < 0 || _fromY < 0 ||
					_toX > 0x3FFF || _toY > 0x0FFF)
					throw new ArgumentOutOfRangeException();

				byte SX, SY;
				HashSet<string> seen = new HashSet<string>();
				int fromBlockX = _fromX / 64;
				int toBlockX = _toX / 64;
				int fromBlockY = _fromY / 64;
				int toBlockY = _toY / 64;
				for (int blockX = fromBlockX; blockX <= toBlockX; blockX++)
				{
					for (int blockY = fromBlockY; blockY <= toBlockY; blockY++)
					{
						string secname = SecHelper.GetSectorCorrespondence(blockX * 64, blockY * 64).ToString();
						SecHelper.GetXY(secname, out SX, out SY);
						var sectorId = string.Format("{0}.sec (Sector coords: X={1}, Y={2})", secname, SX, SY);
						if (seen.Add(sectorId))
							lstSecs.Items.Add(sectorId);
					}
				}
			}
			catch (Exception)
			{
				lstSecs.Items.Clear();
				lstSecs.Items.Add("UNDECIDED");
				MessageBox.Show("Can't parse the X, Y parameters! Please check their validity!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		}
	}
}