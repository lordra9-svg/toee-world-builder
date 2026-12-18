using System;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Helpers;

namespace WorldBuilder.Forms
{
	public partial class LinkMOB : Form
	{
		public string FullString = "";
		public string GUID = "";
		public byte[] LinkGUID = new byte[24];
		private bool pendingLinkValid = false;

		public LinkMOB()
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
					string protoName = "(UNKNOWN)";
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

						string proto;
						if (MobHelper.ProtoById.TryGetValue(proto_id, out proto))
							protoName = proto;

						string COMPATIBLE = "(MOB OBJECT)";
						MOB_LIST.Items.Add(string.Format("{0}\t{1}\t" + "(X={2}; Y={3})\t\t{4}", Path.GetFileNameWithoutExtension(mob), COMPATIBLE, x_coord, y_coord, protoName));
					}
				}
				catch (Exception)
				{
					MessageBox.Show("For some reason, the following file is corrupt and is beyond recovery:\n" + Path.GetFileNameWithoutExtension(mob) + ".mob\n\nIt'd be better if you deleted this file.", "Error Pre-Parsing Mobile Object", MessageBoxButtons.OK,
									MessageBoxIcon.Warning);
				}
			}
		}

		private void MOB_LIST_SelectedIndexChanged(object sender, EventArgs e)
		{
			pendingLinkValid = false;
			LinkGUID = new byte[24];
			GUID = "";
			FullString = "";
			btnOpen.Enabled = false;

			if (MOB_LIST.SelectedIndex == -1)
				return;

			// Load up the GUID (important for linking)
			try
			{
				string[] fields = MOB_LIST.Items[MOB_LIST.SelectedIndex].ToString().Split('\t');
				if (fields.Length < 1)
					return;
				string mobName = fields[0];
				if (!Helper.IsSafeFileName(mobName))
					return;

				string mobPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Mobiles", mobName + ".mob");
				using (var br = new BinaryReader(new FileStream(mobPath, FileMode.Open, FileAccess.Read, FileShare.Read)))
				{
					if (br.BaseStream.Length < 0x1C + 24)
						return;
					br.BaseStream.Seek(0x1C, SeekOrigin.Begin);
					byte[] guidBytes = br.ReadBytes(24);
					if (guidBytes.Length != 24)
						return;
					LinkGUID = guidBytes;
					pendingLinkValid = true;
					btnOpen.Enabled = true;
				}
			}
			catch (Exception)
			{
				pendingLinkValid = false;
				LinkGUID = new byte[24];
				btnOpen.Enabled = false;
			}
		}

		private void btnOpen_Click(object sender, EventArgs e)
		{
			if (MOB_LIST.SelectedIndex == -1 || !pendingLinkValid)
			{
				this.DialogResult = DialogResult.None;
				return;
			}

			string[] fields = MOB_LIST.Items[MOB_LIST.SelectedIndex].ToString().Split('\t');
			if (fields.Length < 1 || !Helper.IsSafeFileName(fields[0]))
			{
				this.DialogResult = DialogResult.None;
				return;
			}

			GUID = fields[0];
			FullString = MOB_LIST.Items[MOB_LIST.SelectedIndex].ToString();
			this.DialogResult = DialogResult.OK;
		}
	}
}