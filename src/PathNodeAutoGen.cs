// ToEE World Builder .NET2 version 2.0.0 Open-Source Edition
// Copyright (C) 2005-2006    Michael Kamensky, all rights reserved.
//
// This program is free software; you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation; either version 2 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program; if not, write to the Free Software
// Foundation, Inc., 51 Franklin St, Fifth Floor, Boston, MA  02110-1301  USA

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace ToEE_World_Builder
{
    public partial class PathNodeAutoGen : Form
    {
        public PathNodeAutoGen()
        {
            InitializeComponent();
        }

        public int r_FX = -1;
        public int r_FY = -1;
        public int r_TX = -1;
        public int r_TY = -1;
        public int r_Step = -1;

        private void btnOK_Click(object sender, EventArgs e)
        {
            int fx, fy, tx, ty, step;
            if (!int.TryParse(FX.Text.Trim(), out fx) || !int.TryParse(FY.Text.Trim(), out fy) ||
                !int.TryParse(TX.Text.Trim(), out tx) || !int.TryParse(TY.Text.Trim(), out ty))
            {
                MessageBox.Show("An invalid coordinate box was specified!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                this.DialogResult = DialogResult.None;
                return;
            }

            if ((tx < fx) || (ty < fy) || fx < 0 || fy < 0)
            {
                MessageBox.Show("An invalid coordinate box was specified!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                this.DialogResult = DialogResult.None;
                return;
            }

            if (!int.TryParse(txtStepping.Text.Trim(), out step) || step <= 0)
            {
                MessageBox.Show("The stepping and starting coordinates must be valid non-negative values!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                r_Step = -1;
                this.DialogResult = DialogResult.None;
                return;
            }

            r_FX = fx;
            r_FY = fy;
            r_TX = tx;
            r_TY = ty;
            r_Step = step;
        }
    }
}