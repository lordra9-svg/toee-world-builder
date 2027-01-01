using System;
using System.Collections;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Helpers;

namespace WorldBuilder.Forms
{
	public partial class OpenMOB : Form
	{
		public string FileToOpen = "";
		public ArrayList mobListMemory = new ArrayList();

		public OpenMOB()
		{
			InitializeComponent();
			btnOpen.DialogResult = DialogResult.None;
		}

		private void OpenMOB_Load(object sender, EventArgs e)
		{
			string mobilesPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Mobiles");
			if (!Directory.Exists(mobilesPath))
			{
				MessageBox.Show("Critical Error 003: installation of ToEE World Editor may be corrupt. Please reinstall.",
								"Critical Error",
								MessageBoxButtons.OK,
								MessageBoxIcon.Error);
				Close();
				return;
			}

			string[] mobs = Directory.GetFiles(mobilesPath, "*.mob");

			foreach (string mob in mobs)
			{
				try
				{
					string protoName;
					using (var br = new BinaryReader(new FileStream(mob, FileMode.Open, FileAccess.Read, FileShare.Read)))
					{
						br.BaseStream.Seek(0x06, SeekOrigin.Begin);
						uint compat = br.ReadUInt32();
						br.BaseStream.Seek(0x0C, SeekOrigin.Begin);
						short proto_id = br.ReadInt16();
						br.BaseStream.Seek(0x34, SeekOrigin.Begin);
						uint type = br.ReadUInt32();
						br.BaseStream.Seek(0x3A, SeekOrigin.Begin);
						long BlocksToSkip = MobHelper.GetNumberofBitmapBlocks((MobType) type);
						br.BaseStream.Seek(BlocksToSkip * 4 + 1, SeekOrigin.Current);
						uint x_coord = br.ReadUInt32();
						uint y_coord = br.ReadUInt32();

						if (!MobHelper.ProtoById.TryGetValue(proto_id, out protoName))
							protoName = "(UNKNOWN)";

						string COMPATIBLE = "(MOB OBJECT)";
						var value = string.Format("{0}\t{1}\t" + "(X={2}; Y={3})\t\t{4}\t({5})", Path.GetFileNameWithoutExtension(mob), COMPATIBLE, x_coord, y_coord, protoName, proto_id);
						MOB_LIST.Items.Add(value);
						mobListMemory.Add(value);
					}
				}
				catch (Exception)
				{
					MessageBox.Show("For some reason, the following file is corrupt and is beyond recovery:\n" + Path.GetFileNameWithoutExtension(mob) + ".mob\n\nIt'd be better if you deleted this file.", "Error Pre-Parsing Mobile Object", MessageBoxButtons.OK,
									MessageBoxIcon.Warning);
				}
			}

			// Restore last opened MOB position
			try
			{
				if (MobHelper.LastOpenedMob != "")
					MOB_LIST.SelectedItem = MobHelper.LastOpenedMob;
			}
			catch (Exception)
			{
				MobHelper.LastOpenedMob = "";
			}
		}

		private bool IsSelectedMobKnown(out string[] fields)
		{
			fields = null;
			if (MOB_LIST.SelectedIndex == -1)
				return false;
			fields = MOB_LIST.Items[MOB_LIST.SelectedIndex].ToString().Split('\t');
			if (fields.Length < 5 || !Helper.IsSafeFileName(fields[0]))
				return false;
			if (fields.Length > 5)
			{
				short protoId;
				if (short.TryParse(fields[5].Trim('(', ')'), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out protoId))
					return MobHelper.ProtoById.ContainsKey(protoId);
			}
			return fields[4] != "(UNKNOWN)";
		}

		private void MOB_LIST_SelectedIndexChanged(object sender, EventArgs e)
		{
			string[] fields;
			if (MOB_LIST.SelectedIndex == -1)
			{
				btnOpen.Enabled = false;
				btnDeleteMOB.Enabled = false;
			}
			else
			{
				btnOpen.Enabled = IsSelectedMobKnown(out fields);
				btnDeleteMOB.Enabled = true;
			}
		}

		private void btnOpen_Click(object sender, EventArgs e)
		{
			string[] fields;
			if (MOB_LIST.SelectedIndex == -1 || !IsSelectedMobKnown(out fields))
			{
				this.DialogResult = DialogResult.None;
				return;
			}

			MobHelper.LastOpenedMob = MOB_LIST.Items[MOB_LIST.SelectedIndex].ToString();
			FileToOpen = fields[0];
			this.DialogResult = DialogResult.OK;
		}

		private void chkForce_CheckedChanged(object sender, EventArgs e)
		{
			string[] fields;
			btnOpen.Enabled = IsSelectedMobKnown(out fields);
		}

		private void btnDeleteMOB_Click(object sender, EventArgs e)
		{
			if (MOB_LIST.SelectedIndex == -1)
				return;

			if (
				MessageBox.Show("Are you sure you want to delete this mobile object?\n\nNOTE: This does not remove linked mobile objects (e.g. inventory). Please clean the inventories by hand first.", "Please confirm operation", MessageBoxButtons.YesNo,
								MessageBoxIcon.Question) == DialogResult.No)
				return;

			string selectedEntry = MOB_LIST.Items[MOB_LIST.SelectedIndex].ToString();
			string mobName = selectedEntry.Split('\t')[0];
			if (!Helper.IsSafeFileName(mobName))
				return;

			string FileToDel = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Mobiles", mobName + ".mob");
			try
			{
				File.Delete(FileToDel);
			}
			catch (Exception ex)
			{
				MessageBox.Show("Could not delete " + mobName + ".mob.\n\n" + ex.Message, "Delete failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
				return;
			}
			MOB_LIST.Items.RemoveAt(MOB_LIST.SelectedIndex);
			mobListMemory.Remove(selectedEntry);
		}

		private bool MatchesSearch(string mob_entry)
		{
			string[] fields = mob_entry.Split('\t');
			string mobGUIDField = fields.Length > 0 ? fields[0] : "";
			string mobDescriptionField = fields.Length > 4 ? fields[4] : "";
			string mobProtoField = fields.Length > 5 ? fields[5] : "";
			return mobGUIDField.ToLower().Contains(mobGUIDSearch.Text.ToLower()) &&
				   mobProtoField.ToLower().Contains(mobProtoSearch.Text.ToLower()) &&
				   mobDescriptionField.ToLower().Contains(mobDescriptionSearch.Text.ToLower());
		}

		private void mobProtoSearch_TextChanged(object sender, EventArgs e)
		{
			MOB_LIST.Items.Clear();
			for (int i = 0; i < mobListMemory.Count; i++)
			{
				string mob_entry = mobListMemory[i].ToString();
				if (MatchesSearch(mob_entry))
					MOB_LIST.Items.Add(mob_entry);
			}
		}

		private void mobDescriptionSearch_TextChanged(object sender, EventArgs e)
		{
			MOB_LIST.Items.Clear();
			for (int i = 0; i < mobListMemory.Count; i++)
			{
				string mob_entry = mobListMemory[i].ToString();
				if (MatchesSearch(mob_entry))
					MOB_LIST.Items.Add(mob_entry);
			}
		}

		private void mobGUIDSearch_TextChanged(object sender, EventArgs e)
		{
			MOB_LIST.Items.Clear();
			for (int i = 0; i < mobListMemory.Count; i++)
			{
				string mob_entry = mobListMemory[i].ToString();
				if (MatchesSearch(mob_entry))
					MOB_LIST.Items.Add(mob_entry);
			}
		}
	}
}