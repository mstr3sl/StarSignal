using System;
using System.IO;
using System.Windows.Forms;

internal static class Setup
{
    private static readonly string AppFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSignal");
    private static readonly string ProgramPath = Path.Combine(AppFolder, "StarSignal.exe");
    private static readonly string Menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    private static readonly string Startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);

    [STAThread]
    public static void Main()
    {
        Application.EnableVisualStyles();
        using (var dialog = new Form { Text = "StarSignal setup", ClientSize = new System.Drawing.Size(425, 150),
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false })
        {
            var login = new CheckBox { Text = "Restore my activity in the tray at Windows sign-in", Left = 18, Top = 55, Width = 390,
                Checked = File.Exists(LinkPath(Startup)) };
            var install = new Button { Text = "Install / update", Left = 18, Top = 99, Width = 150 };
            var remove = new Button { Text = "Uninstall", Left = 180, Top = 99, Width = 115, Enabled = File.Exists(ProgramPath) };
            dialog.Controls.AddRange(new Control[] { new Label { Text = "Install StarSignal for your Windows account.", Left = 18, Top = 22, Width = 390 }, login, install, remove });
            install.Click += (o,e) => {
                try {
                    Directory.CreateDirectory(AppFolder);
                    string tmp = ProgramPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try {
                        using (var data = typeof(Setup).Assembly.GetManifestResourceStream("StarSignal.exe"))
                        using (var output = File.Create(tmp)) data.CopyTo(output);
                        if (File.Exists(ProgramPath)) File.Replace(tmp, ProgramPath, null);
                        else File.Move(tmp, ProgramPath);
                    } finally { File.Delete(tmp); }
                    CreateLink(Menu, "");
                    if (login.Checked) CreateLink(Startup, "--background");
                    else File.Delete(LinkPath(Startup));
                    MessageBox.Show("Installed. Open StarSignal from the Start menu.");
                    dialog.Close();
                } catch (Exception ex) { MessageBox.Show(ex.Message, "Close StarSignal and retry setup"); }
            };
            remove.Click += (o,e) => {
                try {
                    File.Delete(ProgramPath);
                    File.Delete(LinkPath(Startup));
                    File.Delete(LinkPath(Menu));
                    MessageBox.Show("Uninstalled. Your saved presets are in " + Path.Combine(AppFolder, "Data"));
                    dialog.Close();
                } catch (Exception ex) { MessageBox.Show(ex.Message, "Close StarSignal and retry setup"); }
            };
            Application.Run(dialog);
        }
    }

    private static string LinkPath(string folder) { return Path.Combine(folder, "StarSignal.lnk"); }

    private static void CreateLink(string folder, string arguments)
    {
        Directory.CreateDirectory(folder);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(LinkPath(folder));
        link.TargetPath = ProgramPath;
        link.Arguments = arguments;
        link.WorkingDirectory = AppFolder;
        link.Save();
    }
}
