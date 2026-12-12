// Message window with buttons in the chosen language. The standard Windows message box shows buttons in the language of Windows.
using System.Drawing;
using System.Windows.Forms;

namespace SidebarSync
{
    public sealed class Dlg : Form
    {
        int _answer = -1;
        public readonly Button[] Buttons;

        Dlg(string text, int safe, string[] buttons)
        {
            Text = Product.Name; L.Apply(this); Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var l = new Label { Text = text, UseMnemonic = false, AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(18, 18, 18, 10) };
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(14, 4, 14, 14) };
            Buttons = new Button[buttons.Length];
            for (int i = 0; i < buttons.Length; i++)
            {
                int n = i;
                var b = Buttons[i] = new Button { Text = buttons[i], AutoSize = true, MinimumSize = new Size(86, 0), Padding = new Padding(6, 2, 6, 2) };
                b.Click += (s, e) => { _answer = n; Close(); };
                row.Controls.Add(b);
            }
            var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2 };
            t.Controls.Add(l, 0, 0); t.Controls.Add(row, 0, 1); Controls.Add(t);
            CancelButton = Buttons[safe]; AcceptButton = Buttons[safe];
            Shown += (s, e) => { Buttons[safe].Focus(); Activate(); };
        }

        // Returns the number of the pressed button; closing the window counts as the safe one.
        public static int Choose(IWin32Window owner, string text, int safe, params string[] buttons)
        {
            using (var d = new Dlg(text, safe, buttons))
            {
                var f = owner as Form;
                if (f != null && f.Visible) d.ShowDialog(f); else d.ShowDialog();
                return d._answer < 0 ? safe : d._answer;
            }
        }
        public static bool Ask(IWin32Window owner, string text) { return Choose(owner, text, 1, L.T("بله", "Yes"), L.T("خیر", "No")) == 0; }
        public static void Say(IWin32Window owner, string text) { Choose(owner, text, 0, L.T("باشه", "OK")); }
    }
}
