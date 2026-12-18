using System;
using System.Collections;
using System.IO;
using System.Windows.Forms;
using WorldBuilder.Helpers;

namespace WorldBuilder.Forms
{
	public partial class ListInvenSource : Form
	{
		public ArrayList ITEMS = new ArrayList();
		private readonly ArrayList sourceItems = new ArrayList();

		public ListInvenSource()
		{
			InitializeComponent();
		}

		private static bool TryResolveAmount(Random r, string param2, out string amount)
		{
			amount = "";
			if (param2.IndexOf('-') == -1)
			{
				amount = param2;
				return true;
			}

			string[] range = param2.Split('-');
			int low, high;
			if (range.Length != 2 || !int.TryParse(range[0], out low) || !int.TryParse(range[1], out high) || low > high)
				return false;

			if (low == high)
			{
				amount = low.ToString();
				return true;
			}

			long span = (long)high - low + 1;
			if (span <= 0)
				return false;
			long pick = low + (long)(r.NextDouble() * span);
			if (pick > high)
				pick = high;
			amount = pick.ToString();
			return true;
		}

		private void btnOK_Click(object sender, EventArgs e)
		{
			var r = Helper.NewRandom();

			// process ITEMS here
			// format: ITEM_PROTO_ID,MONEY_AMOUNT
			if (lstInvSrc.SelectedIndex == -1)
				return;

			if (lstInvSrc.SelectedIndex < 0 || lstInvSrc.SelectedIndex >= sourceItems.Count)
				return;
			string inven = sourceItems[lstInvSrc.SelectedIndex].ToString();
			string[] i_Items = inven.Split(' ');

			foreach (string item in i_Items)
			{
				string item0 = item.Replace(" ", "");
				string PROTO_ID = "";
				string AMOUNT = "-1";

				if (item0.IndexOf('(') == -1)
				{
					// not a set
					string[] parts = item0.Split(',');
					if (parts.Length < 2)
						continue;
					string param1 = parts[0];
					string param2 = parts[1];

					if (param1 == "buy_list_num")
						continue;
					else if (param1 == "jewelry")
						continue;
					else if (param1 == "gems")
						continue;
					else if (param1 == "platinum")
					{
						PROTO_ID = "7003";

						if (!TryResolveAmount(r, param2, out AMOUNT))
							continue;
					}
					else if (param1 == "gold")
					{
						PROTO_ID = "7002";

						if (!TryResolveAmount(r, param2, out AMOUNT))
							continue;
					}
					else if (param1 == "silver")
					{
						PROTO_ID = "7001";

						if (!TryResolveAmount(r, param2, out AMOUNT))
							continue;
					}
					else if (param1 == "copper")
					{
						PROTO_ID = "7000";

						if (!TryResolveAmount(r, param2, out AMOUNT))
							continue;
					}
					else
					{
						// standard item, param1 = chance
						int chance;
						if (!int.TryParse(param1, out chance))
							continue;
						int ChanceValue = r.Next(0, 100);

						if (ChanceValue < chance)
							PROTO_ID = param2;
						else
							continue;
					}
				}
				else
				{
					string set = item0.Split('(', ')')[1].Trim();
					string[] i_set = set.Split(',');
					if (i_set.Length == 0)
						continue;
					int i_item_to_choose = r.Next(0, i_set.Length);
					PROTO_ID = i_set[i_item_to_choose];
				}
				ITEMS.Add(PROTO_ID + "," + AMOUNT);
			}
		}

		private void ListInvenSource_Load(object sender, EventArgs e)
		{
			string path = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "InvenSource.mes");
			if (!File.Exists(path))
				return;

			lstInvSrc.Items.Clear();
			sourceItems.Clear();
			using (var sr = new StreamReader(path))
			{
				string str = "";

				while ((str = sr.ReadLine()) != null)
				{
					string line = str.Trim();
					if (line.Length <= 1 || line[0] != '{' || line[line.Length - 1] != '}')
						continue;

					string[] recordParts = line.Split('{', '}');
					if (recordParts.Length < 4)
						continue;
					string[] fieldParts = recordParts[3].Split(':');
					if (fieldParts.Length < 2)
						continue;
					string itemField = fieldParts[1].Trim();
					if (itemField.Length == 0)
						continue;

					sourceItems.Add(itemField);
					lstInvSrc.Items.Add(line);
				}
			}
		}
	}
}