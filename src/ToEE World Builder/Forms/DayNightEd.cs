using System;
using System.Collections;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Helpers;

namespace WorldBuilder.Forms
{
	public partial class DayNightEd : Form
	{
		//private string MOB_GUID = "";
		private readonly ArrayList nxd_nodes = new ArrayList();
		private byte[] MOB_GUID_BYTES = new byte[24];
		private string nxd_file = "";
		private bool nxdIncomplete = false;

		public DayNightEd()
		{
			InitializeComponent();
		}

		private NXD LoadNode(BinaryReader br)
		{
			var node = new NXD();
			node.G_GUID = br.ReadBytes(24);
			node.cur_map_id = br.ReadUInt32();
			node.day_map_id = br.ReadUInt32();
			node.day_x = br.ReadUInt32();
			node.day_y = br.ReadUInt32();
			node.day_ofsx = br.ReadSingle();
			node.day_ofsy = br.ReadSingle();
			node.night_map_id = br.ReadUInt32();
			node.night_x = br.ReadUInt32();
			node.night_y = br.ReadUInt32();
			node.night_ofsx = br.ReadSingle();
			node.night_ofsy = br.ReadSingle();

			return node;
		}

		private void SaveNode(BinaryWriter bw, NXD node)
		{
			bw.Write(node.G_GUID, 0, 24);
			bw.Write(node.cur_map_id);
			bw.Write(node.day_map_id);
			bw.Write(node.day_x);
			bw.Write(node.day_y);
			bw.Write(node.day_ofsx);
			bw.Write(node.day_ofsy);
			bw.Write(node.night_map_id);
			bw.Write(node.night_x);
			bw.Write(node.night_y);
			bw.Write(node.night_ofsx);
			bw.Write(node.night_ofsy);
		}

		private void SaveAllNodes(BinaryWriter bw)
		{
			for (int i = 0; i < lstMOBs.Items.Count; i++)
				SaveNode(bw, (NXD) nxd_nodes[i]);
		}


		private void btnQuit_Click(object sender, EventArgs e)
		{
			Close();
		}

		private const int NXD_SIZE = 68;

		private void SetEditorEnabled(bool enabled)
		{
			btnAddNXD.Enabled = enabled;
			btnDeleteNXD.Enabled = enabled;
			btnUpdateNXD.Enabled = enabled;
			btnSaveNXD.Enabled = enabled;
			DefMap.Enabled = enabled;
			DayX.Enabled = enabled;
			DayY.Enabled = enabled;
			DayOfsX.Enabled = enabled;
			DayOfsY.Enabled = enabled;
			DayMap.Enabled = enabled;
			NightX.Enabled = enabled;
			NightY.Enabled = enabled;
			NightOfsX.Enabled = enabled;
			NightOfsY.Enabled = enabled;
			NightMap.Enabled = enabled;
		}

		private void btnOpenNXD_Click(object sender, EventArgs e)
		{
			if (openFileDialog1.ShowDialog() == DialogResult.OK)
			{
				nxd_nodes.Clear();
				lstMOBs.Items.Clear();
				nxdIncomplete = false;

				try
				{
					using (var br = new BinaryReader(new FileStream(openFileDialog1.FileName, FileMode.Open, FileAccess.Read, FileShare.Read)))
					{
						long nodeCount = br.BaseStream.Length / NXD_SIZE;
						for (long i = 0; i < nodeCount; i++)
						{
							NXD node = LoadNode(br);
							nxd_nodes.Add(node);
							lstMOBs.Items.Add(GenHelper.ConvertBytesToStringGuid(node.G_GUID));
						}

						if (br.BaseStream.Length % NXD_SIZE != 0)
						{
							nxdIncomplete = true;
							MessageBox.Show("Warning: the transition file has an incomplete trailing entry which was ignored.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
						}
					}

					nxd_file = openFileDialog1.FileName;
					SetEditorEnabled(true);
				}
				catch (Exception)
				{
					nxd_nodes.Clear();
					lstMOBs.Items.Clear();
					nxd_file = "";
					nxdIncomplete = false;
					SetEditorEnabled(false);
					MessageBox.Show("Failed to read the transition file. The file may be corrupt or inaccessible.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
				}
			}
		}

		private void lstMOBs_SelectedIndexChanged(object sender, EventArgs e)
		{
			if (lstMOBs.SelectedIndex == -1)
				return;

			var node = (NXD) nxd_nodes[lstMOBs.SelectedIndex];
			DefMap.Text = node.cur_map_id.ToString();
			DayMap.Text = node.day_map_id.ToString();
			DayX.Text = node.day_x.ToString();
			DayY.Text = node.day_y.ToString();
			DayOfsX.Text = node.day_ofsx.ToString();
			DayOfsY.Text = node.day_ofsy.ToString();

			NightMap.Text = node.night_map_id.ToString();
			NightX.Text = node.night_x.ToString();
			NightY.Text = node.night_y.ToString();
			NightOfsX.Text = node.night_ofsx.ToString();
			NightOfsY.Text = node.night_ofsy.ToString();
		}

		private void btnSaveNXD_Click(object sender, EventArgs e)
		{
			if (string.IsNullOrEmpty(nxd_file))
				return;

			if (MessageBox.Show("Are you sure you want to save the transitions file?", "Please confirm operation", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.No)
				return;

			if (nxdIncomplete)
			{
				if (MessageBox.Show("The transition file has an incomplete trailing entry that was ignored when it was opened.\n\nSaving will permanently discard the remaining bytes of that entry. Save anyway?", "Incomplete transition file", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
					return;
			}

			bool targetExisted = File.Exists(nxd_file);
			string temp_file = null;
			string backup_file = null;
			bool replaceAttempted = false;
			try
			{
				temp_file = Helper.GetSiblingTempPath(nxd_file, ".tmp");
				using (var bw = new BinaryWriter(new FileStream(temp_file, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
				{
					SaveAllNodes(bw);
					bw.Flush();
				}

				if (targetExisted)
				{
					// Use a backup name so the original can be restored if ReplaceFile
					// fails after moving the destination (e.g. ERROR_UNABLE_TO_MOVE_REPLACEMENT).
					backup_file = Helper.GetSiblingTempPath(nxd_file, ".bak");
					replaceAttempted = true;
					File.Replace(temp_file, nxd_file, backup_file);
					try
					{
						// Keep the backup when the original contained an incomplete trailing entry.
						if (!nxdIncomplete && File.Exists(backup_file))
							File.Delete(backup_file);
					}
					catch (Exception)
					{
					}
				}
				else
				{
					replaceAttempted = true;
					File.Move(temp_file, nxd_file);
				}
			}
			catch (Exception)
			{
				if (targetExisted)
				{
					try
					{
						if (!File.Exists(nxd_file))
						{
							if (backup_file != null && File.Exists(backup_file))
								File.Move(backup_file, nxd_file);
						}
						else if (!nxdIncomplete && backup_file != null && File.Exists(backup_file))
						{
							// The replacement is complete; the backup only holds the old copy.
							File.Delete(backup_file);
						}
					}
					catch (Exception)
					{
					}
				}
				try
				{
					// Keep the staged copy when a failed replace left the destination
					// missing and no backup could be restored, so the file is recoverable.
					if (temp_file != null && File.Exists(temp_file) && (!replaceAttempted || File.Exists(nxd_file)))
						File.Delete(temp_file);
				}
				catch (Exception)
				{
				}
				MessageBox.Show("Failed to save the transitions file.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
				return;
			}

			if (nxdIncomplete && backup_file != null && File.Exists(backup_file))
				MessageBox.Show("Saved.\n\nThe original file with the incomplete trailing entry was kept as:\n\n" + backup_file, "Done", MessageBoxButtons.OK, MessageBoxIcon.Information);
			else
				MessageBox.Show("Saved.", "Done", MessageBoxButtons.OK, MessageBoxIcon.Information);
			nxdIncomplete = false;
		}

		private void btnUpdateNXD_Click(object sender, EventArgs e)
		{
			if (lstMOBs.SelectedIndex == -1)
				return;

			var node = (NXD) nxd_nodes[lstMOBs.SelectedIndex];
			if (!TryReadNodeFields(ref node))
				return;

			nxd_nodes[lstMOBs.SelectedIndex] = node;

			MessageBox.Show("Transition Entry Updated.", "Done", MessageBoxButtons.OK, MessageBoxIcon.Information);
		}

		private void btnDeleteNXD_Click(object sender, EventArgs e)
		{
			if (lstMOBs.SelectedIndex == -1)
				return;
			if (MessageBox.Show("Are you sure you want to delete the current transition entry?", "Please confirm operation", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.No)
				return;

			nxd_nodes.RemoveAt(lstMOBs.SelectedIndex);
			lstMOBs.Items.RemoveAt(lstMOBs.SelectedIndex);

			MessageBox.Show("Transition Entry Deleted.", "Done", MessageBoxButtons.OK, MessageBoxIcon.Information);
		}

		private void btnAddNXD_Click(object sender, EventArgs e)
		{
			var lm = new LinkMOB();
			if (lm.ShowDialog() == DialogResult.OK)
			{
				var node = new NXD();
				node.G_GUID = lm.LinkGUID;
				if (!TryReadNodeFields(ref node))
					return;

				nxd_nodes.Add(node);
				lstMOBs.Items.Add(lm.GUID);
				lstMOBs.SelectedIndex = lstMOBs.Items.Count - 1;

				MessageBox.Show("Transition Entry Added.", "Done", MessageBoxButtons.OK, MessageBoxIcon.Information);
			}
		}

		private bool TryReadNodeFields(ref NXD node)
		{
			uint curMap, dayMap, dayX, dayY, nightMap, nightX, nightY;
			float dayOfsX, dayOfsY, nightOfsX, nightOfsY;
			if (!uint.TryParse(DefMap.Text.Trim(), out curMap) ||
				!uint.TryParse(DayMap.Text.Trim(), out dayMap) ||
				!uint.TryParse(DayX.Text.Trim(), out dayX) ||
				!uint.TryParse(DayY.Text.Trim(), out dayY) ||
				!float.TryParse(DayOfsX.Text.Trim(), out dayOfsX) ||
				!float.TryParse(DayOfsY.Text.Trim(), out dayOfsY) ||
				!uint.TryParse(NightMap.Text.Trim(), out nightMap) ||
				!uint.TryParse(NightX.Text.Trim(), out nightX) ||
				!uint.TryParse(NightY.Text.Trim(), out nightY) ||
				!float.TryParse(NightOfsX.Text.Trim(), out nightOfsX) ||
				!float.TryParse(NightOfsY.Text.Trim(), out nightOfsY))
			{
				MessageBox.Show("One or more fields contain invalid numeric values.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return false;
			}

			node.cur_map_id = curMap;
			node.day_map_id = dayMap;
			node.day_x = dayX;
			node.day_y = dayY;
			node.day_ofsx = dayOfsX;
			node.day_ofsy = dayOfsY;
			node.night_map_id = nightMap;
			node.night_x = nightX;
			node.night_y = nightY;
			node.night_ofsx = nightOfsX;
			node.night_ofsy = nightOfsY;
			return true;
		}

		private void ConsumeBridgeMessage(string rawMessage, DateTime lastWriteTimeUtc)
		{
			MobHelper.CompleteInteropMessage(rawMessage, lastWriteTimeUtc);
		}

		private void tmrDNE_Tick(object sender, EventArgs e)
		{
			if (!MobHelper.TryEnterInteropTick())
				return;
			try
			{
				// v2.0.0: Interoperability with ToEE console support
				if (!MobHelper.InteropPollingEnabled)
					return;
				if (!File.Exists(MobHelper.InteropPath))
				{
					MobHelper.InteropStaleMessage = null;
					return;
				}

				string wbl_data = "";
				DateTime interopWriteUtc = DateTime.MinValue;
				try
				{
					interopWriteUtc = File.GetLastWriteTimeUtc(MobHelper.InteropPath);
					using (var sr = new StreamReader(MobHelper.InteropPath))
						wbl_data = sr.ReadLine();
				}
				catch (Exception)
				{
				}
				if (string.IsNullOrEmpty(wbl_data))
					return;
				if (MobHelper.IsStaleInteropMessage(wbl_data, interopWriteUtc))
					return;

				string rawMessage = wbl_data;
				string[] wbl_data_arr = rawMessage.Split(' ');
				bool DATA_PASS_ON = false;
				switch (wbl_data_arr[0])
				{
					case "DAYLOC": // location -> day node
						if (wbl_data_arr.Length >= 4)
						{
							if (DayX.Enabled)
							{
								ConsumeBridgeMessage(rawMessage, interopWriteUtc);
								DayX.Text = wbl_data_arr[1];
								DayY.Text = wbl_data_arr[2];
								DayMap.Text = wbl_data_arr[3];
								return;
							}
							else
							{
								ConsumeBridgeMessage(rawMessage, interopWriteUtc);
								MessageBox.Show("Please open a transition file first!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
								return;
							}
						}
						DATA_PASS_ON = true;
						break;
					case "NGTLOC": // location -> night node
						if (wbl_data_arr.Length >= 4)
						{
							if (NightX.Enabled)
							{
								ConsumeBridgeMessage(rawMessage, interopWriteUtc);
								NightX.Text = wbl_data_arr[1];
								NightY.Text = wbl_data_arr[2];
								NightMap.Text = wbl_data_arr[3];
								return;
							}
							else
							{
								ConsumeBridgeMessage(rawMessage, interopWriteUtc);
								MessageBox.Show("Please open a transition file first!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
								return;
							}
						}
						DATA_PASS_ON = true;
						break;
					default:
						DATA_PASS_ON = true;
						break;
				}

				if (!DATA_PASS_ON)
					ConsumeBridgeMessage(rawMessage, interopWriteUtc);
			}
			finally
			{
				MobHelper.ExitInteropTick();
			}
		}

		private void DayNightEd_Load(object sender, EventArgs e)
		{
			tmrDNE.Enabled = true;
		}

		private struct NXD // a transition node
		{
			public byte[] G_GUID; // must be 24 bytes long, 128-bit 0x02 + GUID
			public uint cur_map_id;
			public uint day_map_id;
			public float day_ofsx;
			public float day_ofsy;
			public uint day_x;
			public uint day_y;
			public uint night_map_id;
			public float night_ofsx;
			public float night_ofsy;
			public uint night_x;
			public uint night_y;
		}
	}
}