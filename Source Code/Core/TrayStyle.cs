using System.Drawing;
using System.Windows.Forms;

namespace DesktopWidgetApp
{
    // Method: gives the tray icon's right-click menu (a Windows Forms menu) the same dark, flat look as the rest of the app instead of
    //         the old grey Windows look. Inputs: a ContextMenuStrip. Outputs: the same menu, restyled (dark card, soft highlight, thin separators).
    internal static class TrayStyle
    {
        private static readonly Color Back = Color.FromArgb(0x25, 0x2A, 0x3A), Hover = Color.FromArgb(0x3A, 0x40, 0x55), Text = Color.FromArgb(0xE8, 0xEA, 0xF0), Edge = Color.FromArgb(0x48, 0x4E, 0x62);

        public static void Apply(ContextMenuStrip menu)
        {
            menu.Renderer = new Renderer();
            menu.BackColor = Back; menu.ForeColor = Text;
            menu.Font = new Font("Segoe UI", 9.5f);
            menu.ShowImageMargin = false; menu.ShowCheckMargin = true;
            menu.Padding = new Padding(4);
            foreach (ToolStripItem i in menu.Items) { i.ForeColor = Text; i.Padding = new Padding(4, 5, 4, 5); }
        }

        private sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Back;
            public override Color MenuItemSelected => Hover;
            public override Color MenuItemBorder => Hover;
            public override Color MenuBorder => Edge;
            public override Color ImageMarginGradientBegin => Back;
            public override Color ImageMarginGradientMiddle => Back;
            public override Color ImageMarginGradientEnd => Back;
            public override Color SeparatorDark => Edge;
            public override Color SeparatorLight => Back;
            public override Color CheckBackground => Hover;
            public override Color CheckSelectedBackground => Hover;
            public override Color CheckPressedBackground => Hover;
        }

        private sealed class Renderer : ToolStripProfessionalRenderer
        {
            public Renderer() : base(new Colors()) { RoundedEdges = false; }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                using (var pen = new Pen(Edge)) e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = Text; base.OnRenderItemText(e); }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                // a small check mark in the app's accent colour
                var r = e.ImageRectangle;
                using (var pen = new Pen(Color.FromArgb(0x4D, 0x9E, 0xFF), 2f))
                {
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    e.Graphics.DrawLines(pen, new[] { new Point(r.Left + 3, r.Top + r.Height / 2), new Point(r.Left + r.Width / 2 - 1, r.Bottom - 5), new Point(r.Right - 3, r.Top + 5) });
                }
            }
        }
    }
}
