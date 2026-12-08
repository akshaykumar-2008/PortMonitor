using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace PortMonitor
{
    internal static class DashboardTheme
    {
        private static readonly Color Background = Color.FromArgb(24, 28, 34);
        private static readonly Color Surface = Color.FromArgb(32, 39, 48);
        private static readonly Color Border = Color.FromArgb(73, 84, 98);
        private static readonly Color Text = Color.FromArgb(236, 242, 249);
        private static readonly Color Selection = Color.FromArgb(48, 79, 113);

        private static string PreferencePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortMonitor", "theme.txt");

        internal static bool Load()
        {
            try
            {
                return File.ReadAllText(PreferencePath).Trim() == "dark";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        internal static void Save(bool dark)
        {
            string path = PreferencePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, dark ? "dark" : "light");
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        internal static void Apply(Control control, bool dark)
        {
            control.BackColor = dark ? Background : SystemColors.Control;
            control.ForeColor = dark ? Text : SystemColors.ControlText;

            switch (control)
            {
                case DataGridView grid:
                    grid.BackgroundColor = dark ? Background : SystemColors.Window;
                    grid.GridColor = dark ? Border : SystemColors.ControlDark;
                    grid.EnableHeadersVisualStyles = !dark;
                    grid.ColumnHeadersDefaultCellStyle.BackColor = dark ? Surface : SystemColors.Control;
                    grid.ColumnHeadersDefaultCellStyle.ForeColor = control.ForeColor;
                    grid.DefaultCellStyle.BackColor = dark ? Surface : SystemColors.Window;
                    grid.DefaultCellStyle.ForeColor = dark ? Text : SystemColors.WindowText;
                    grid.DefaultCellStyle.SelectionBackColor = dark ? Selection : SystemColors.Highlight;
                    grid.DefaultCellStyle.SelectionForeColor = dark ? Text : SystemColors.HighlightText;
                    return;
                case Button button:
                    button.FlatStyle = dark ? FlatStyle.Flat : FlatStyle.Standard;
                    button.UseVisualStyleBackColor = !dark;
                    button.BackColor = dark ? Surface : SystemColors.Control;
                    button.FlatAppearance.BorderColor = Border;
                    button.FlatAppearance.MouseOverBackColor = Selection;
                    break;
                case ComboBox combo:
                    combo.FlatStyle = dark ? FlatStyle.Flat : FlatStyle.Standard;
                    combo.BackColor = dark ? Surface : SystemColors.Window;
                    combo.ForeColor = dark ? Text : SystemColors.WindowText;
                    break;
                case ListBox list:
                    list.BackColor = dark ? Surface : SystemColors.Window;
                    list.ForeColor = dark ? Text : SystemColors.WindowText;
                    break;
            }

            foreach (Control child in control.Controls)
                Apply(child, dark);
        }

        internal static void ApplyMenu(ContextMenuStrip menu, bool dark)
        {
            menu.BackColor = dark ? Surface : SystemColors.Menu;
            menu.ForeColor = dark ? Text : SystemColors.MenuText;
            if (dark)
                menu.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors());
            else
                menu.RenderMode = ToolStripRenderMode.System;

            foreach (ToolStripItem item in menu.Items)
                item.ForeColor = menu.ForeColor;
        }

        private sealed class DarkMenuColors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Surface;
            public override Color MenuBorder => Border;
            public override Color MenuItemBorder => Selection;
            public override Color MenuItemSelected => Selection;
        }
    }
}
