using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StreamForge
{
    internal sealed class EnglishFolderDialog : Form
    {
        private static readonly Color Canvas = Color.FromArgb(13, 21, 35);
        private static readonly Color Field = Color.FromArgb(32, 46, 65);
        private static readonly Color Ink = Color.FromArgb(235, 243, 249);
        private readonly TextBox address = new TextBox();
        private readonly TextBox newName = new TextBox();
        private readonly ListBox folders = new ListBox();
        private readonly Label status = new Label();
        private readonly Button up = new Button();
        private string currentFolder;

        public string SelectedPath { get; private set; }

        public EnglishFolderDialog(string initialPath)
        {
            Text = "Choose download folder";
            AccessibleName = "Choose download folder";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(740, 540);
            MinimumSize = new Size(680, 440);
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            BackColor = Canvas;
            ForeColor = Ink;
            Font = new Font("Segoe UI", 10F);
            AutoScaleMode = AutoScaleMode.Dpi;
            TableLayoutPanel root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 6 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (float height in new[] { 38F, 42F, 0F, 44F, 46F, 40F })
                root.RowStyles.Add(new RowStyle(height == 0 ? SizeType.Percent : SizeType.Absolute, height == 0 ? 100 : height));
            Controls.Add(root);
            TableLayoutPanel location = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
            location.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            location.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
            StyleInput(address, "Folder address");
            address.TextChanged += delegate { folders.ClearSelected(); };
            address.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Navigate(address.Text); } };
            location.Controls.Add(address, 0, 0);
            location.Controls.Add(MakeButton("Go", delegate { Navigate(address.Text); }), 1, 0);
            root.Controls.Add(location, 0, 0);
            FlowLayoutPanel navigation = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0), WrapContents = false };
            StyleButton(up, "Up");
            up.Click += delegate { DirectoryInfo parent = Directory.GetParent(currentFolder); if (parent != null) Navigate(parent.FullName); };
            navigation.Controls.Add(up);
            AddShortcut(navigation, "Home", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            AddShortcut(navigation, "Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            AddShortcut(navigation, "Downloads", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
            AddShortcut(navigation, "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            ComboBox drives = new ComboBox { Width = 90, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Field, ForeColor = Ink, FlatStyle = FlatStyle.Flat, AccessibleName = "Drive" };
            drives.Items.AddRange(Directory.GetLogicalDrives());
            drives.SelectedIndexChanged += delegate { if (drives.SelectedItem != null) Navigate((string)drives.SelectedItem); };
            navigation.Controls.Add(drives);
            root.Controls.Add(navigation, 0, 1);
            folders.Dock = DockStyle.Fill;
            folders.Margin = new Padding(0);
            folders.BackColor = Field;
            folders.ForeColor = Ink;
            folders.BorderStyle = BorderStyle.FixedSingle;
            folders.IntegralHeight = false;
            folders.HorizontalScrollbar = true;
            folders.DisplayMember = "Name";
            folders.AccessibleName = "Subfolders; double-click a folder to open it";
            folders.DoubleClick += delegate { OpenHighlightedFolder(); };
            folders.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenHighlightedFolder(); } };
            root.Controls.Add(folders, 0, 2);
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.AccessibleName = "Folder selection details";
            root.Controls.Add(status, 0, 3);
            TableLayoutPanel creation = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = new Padding(0) };
            creation.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
            creation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            creation.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 124));
            creation.Controls.Add(new Label { Text = "New folder name", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            StyleInput(newName, "New folder name");
            newName.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CreateFolder(); } };
            creation.Controls.Add(newName, 1, 0);
            creation.Controls.Add(MakeButton("Create folder", delegate { CreateFolder(); }), 2, 0);
            root.Controls.Add(creation, 0, 4);
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0), WrapContents = false };
            Button cancel = MakeButton("Cancel", delegate { DialogResult = DialogResult.Cancel; });
            Button select = MakeButton("Select folder", delegate { SelectFolder(); });
            select.BackColor = Color.FromArgb(63, 219, 188);
            select.ForeColor = Canvas;
            select.Width = 132;
            actions.Controls.Add(cancel);
            actions.Controls.Add(select);
            root.Controls.Add(actions, 0, 5);
            CancelButton = cancel;
            AcceptButton = select;
            string start = initialPath;
            try { while (!String.IsNullOrEmpty(start) && !Directory.Exists(start)) start = Path.GetDirectoryName(Path.GetFullPath(start)); }
            catch { start = null; }
            if (!Navigate(String.IsNullOrEmpty(start) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : start)) up.Enabled = false;
        }

        private bool Navigate(string path)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(path)) { status.Text = "Enter a folder address."; return false; }
                string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim()));
                if (!Directory.Exists(full)) { status.Text = "This folder does not exist or is unavailable."; return false; }
                DirectoryInfo[] children = Directory.GetDirectories(full).Select(p => new DirectoryInfo(p)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                currentFolder = full;
                address.Text = full;
                folders.Items.Clear();
                folders.Items.AddRange(children);
                up.Enabled = Directory.GetParent(full) != null;
                status.Text = children.Length == 0 ? "No subfolders. Select this folder or create a new folder." : "Select a subfolder, or select the current folder without highlighting one.";
                return true;
            }
            catch (Exception ex) { status.Text = "Unable to open this folder. " + AppLanguage.ErrorMessage(ex); return false; }
        }

        private void OpenHighlightedFolder()
        {
            DirectoryInfo folder = folders.SelectedItem as DirectoryInfo;
            if (folder != null) Navigate(folder.FullName);
        }

        private void SelectFolder()
        {
            DirectoryInfo folder = folders.SelectedItem as DirectoryInfo;
            if (!Navigate(folder == null ? address.Text : folder.FullName)) return;
            SelectedPath = currentFolder;
            DialogResult = DialogResult.OK;
        }

        private void CreateFolder()
        {
            string name = newName.Text;
            if (String.IsNullOrWhiteSpace(name) || name == "." || name == ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith(".") || name.EndsWith(" "))
            { status.Text = "Enter a valid folder name without a trailing period or space."; newName.Focus(); return; }
            try
            {
                if (String.IsNullOrEmpty(currentFolder)) { status.Text = "Open an existing folder first."; return; }
                string path = Path.Combine(currentFolder, name);
                if (Directory.Exists(path) || File.Exists(path)) { status.Text = "A file or folder with that name already exists."; return; }
                Directory.CreateDirectory(path);
                if (Navigate(path)) newName.Clear();
            }
            catch (Exception ex) { status.Text = "Unable to create the folder. " + AppLanguage.ErrorMessage(ex); }
        }

        private void AddShortcut(FlowLayoutPanel panel, string text, string path)
        {
            panel.Controls.Add(MakeButton(text, delegate { Navigate(path); }));
        }

        private static Button MakeButton(string text, EventHandler click)
        {
            Button button = new Button(); StyleButton(button, text); button.Click += click; return button;
        }

        private static void StyleButton(Button button, string text)
        {
            button.Text = text; button.AccessibleName = text; button.Size = new Size(text.Length > 7 ? 110 : 72, 32);
            button.Margin = new Padding(0, 0, 6, 0); button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(64, 86, 107); button.BackColor = Field; button.ForeColor = Ink;
            button.UseVisualStyleBackColor = false; button.Cursor = Cursors.Hand;
        }

        private static void StyleInput(TextBox box, string name)
        {
            box.Dock = DockStyle.Fill; box.Margin = new Padding(0, 2, 8, 0); box.BorderStyle = BorderStyle.FixedSingle;
            box.BackColor = Field; box.ForeColor = Ink; box.AccessibleName = name;
            EnglishTextMenu.Attach(box);
        }
    }

    internal static class EnglishTextMenu
    {
        public static void Attach(TextBox box)
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            ToolStripMenuItem cut = new ToolStripMenuItem("Cut", null, delegate { box.Cut(); });
            ToolStripMenuItem copy = new ToolStripMenuItem("Copy", null, delegate { box.Copy(); });
            ToolStripMenuItem paste = new ToolStripMenuItem("Paste", null, delegate { box.Paste(); });
            ToolStripMenuItem all = new ToolStripMenuItem("Select all", null, delegate { box.SelectAll(); });
            menu.Items.AddRange(new ToolStripItem[] { cut, copy, paste, new ToolStripSeparator(), all });
            menu.Opening += delegate
            {
                cut.Enabled = !box.ReadOnly && box.SelectionLength > 0;
                copy.Enabled = box.SelectionLength > 0;
                bool hasText = false;
                try { hasText = Clipboard.ContainsText(); } catch { }
                paste.Enabled = !box.ReadOnly && hasText;
                all.Enabled = box.TextLength > 0 && box.SelectionLength != box.TextLength;
            };
            box.ContextMenuStrip = menu;
            box.Disposed += delegate { menu.Dispose(); };
        }
    }
}
