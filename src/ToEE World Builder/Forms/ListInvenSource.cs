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

		public ListInvenSource()
		{
			InitializeComponent();
		}

		private void btnOK_Click(object sender, EventArgs e)
		{
			var r = Helper.NewRandom();

			// process ITEMS here
			// format: ITEM_PROTO_ID,MONEY_AMOUNT
			if (lstInvSrc.SelectedIndex == -1)
				return;

			string inven = lstInvSrc.Items[lstInvSrc.SelectedIndex].ToString().Split('{', '}')[3].Split(':')[1].Trim();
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

						if (param2.IndexOf("-") == -1)
							AMOUNT = param2;
						else
						{
							// Random amount
							int low, high;
							string[] range = param2.Split('-');
							if (range.Length < 2 || !int.TryParse(range[0], out low) || !int.TryParse(range[1], out high) || low > high)
								continue;
							AMOUNT = r.Next(low, high + 1).ToString();
						}
					}
					else if (param1 == "gold")
					{
						PROTO_ID = "7002";

						if (param2.IndexOf("-") == -1)
							AMOUNT = param2;
						else
						{
							// Random amount
							int low, high;
							string[] range = param2.Split('-');
							if (range.Length < 2 || !int.TryParse(range[0], out low) || !int.TryParse(range[1], out high) || low > high)
								continue;
							AMOUNT = r.Next(low, high + 1).ToString();
						}
					}
					else if (param1 == "silver")
					{
						PROTO_ID = "7001";

						if (param2.IndexOf("-") == -1)
							AMOUNT = param2;
						else
						{
							// Random amount
							int low, high;
							string[] range = param2.Split('-');
							if (range.Length < 2 || !int.TryParse(range[0], out low) || !int.TryParse(range[1], out high) || low > high)
								continue;
							AMOUNT = r.Next(low, high + 1).ToString();
						}
					}
					else if (param1 == "copper")
					{
						PROTO_ID = "7000";

						if (param2.IndexOf("-") == -1)
							AMOUNT = param2;
						else
						{
							// Random amount
							int low, high;
							string[] range = param2.Split('-');
							if (range.Length < 2 || !int.TryParse(range[0], out low) || !int.TryParse(range[1], out high) || low > high)
								continue;
							AMOUNT = r.Next(low, high + 1).ToString();
						}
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

			using (var sr = new StreamReader(path))
			{
				string str = "";

				while ((str = sr.ReadLine()) != null)
				{
					if (str.Trim().Length > 1)
						if ((str[0] == '{') && (str[str.Length - 1] == '}'))
							lstInvSrc.Items.Add(str);
				}
			}
		}
	}
}