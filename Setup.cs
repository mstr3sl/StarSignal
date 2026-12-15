using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]
internal static class Setup
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"StarSignal");
    static readonly string App = Path.Combine(Root,"StarSignal.exe");
    static readonly string Installer = Path.Combine(Root,"StarSignalSetup.exe");
    static readonly string Menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"StarSignal.lnk");
    static readonly string Login = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"StarSignal.lnk");
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\StarSignal";

    static void Link(string path, string arguments)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = App;
        link.Arguments = arguments;
        link.WorkingDirectory = Root;
        link.IconLocation = App + ",0";
        link.Save();
    }

    static bool OwnLogin()
    {
        if (!File.Exists(Login)) return false;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(Login);
        return string.Equals(link.TargetPath,App,StringComparison.OrdinalIgnoreCase);
    }

    static void Install(bool login)
    {
        Directory.CreateDirectory(Root);
        var backups = new Dictionary<string,byte[]>();
        bool copySetup = !string.Equals(Application.ExecutablePath,Installer,StringComparison.OrdinalIgnoreCase);
        foreach (string path in new[] { App,Menu,Login,Installer })
            if (path != Installer || copySetup) backups[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
        var originals = new Dictionary<string,object>();
        using (var previous = Registry.CurrentUser.OpenSubKey(Key))
            if (previous != null) foreach (var name in previous.GetValueNames()) originals[name] = previous.GetValue(name);
        string temp = Path.Combine(Root,Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var data = typeof(Setup).Assembly.GetManifestResourceStream("StarSignal.exe"))
            using (var output = File.Create(temp)) data.CopyTo(output);
            if (File.Exists(App)) File.Replace(temp,App,null);
            else File.Move(temp,App);
            if (copySetup) File.Copy(Application.ExecutablePath,Installer,true);
            Link(Menu,"");
            if (login) Link(Login,"--background");
            else if (OwnLogin()) File.Delete(Login);
            using (var entry = Registry.CurrentUser.CreateSubKey(Key))
            {
                entry.SetValue("DisplayName","StarSignal");
                entry.SetValue("DisplayVersion","2.0.0");
                entry.SetValue("DisplayIcon",App);
                entry.SetValue("UninstallString","\"" + Installer + "\" --uninstall");
            }
        }
        catch
        {
            foreach (var pair in backups)
            {
                try
                {
                    if (pair.Value == null) File.Delete(pair.Key);
                    else File.WriteAllBytes(pair.Key,pair.Value);
                }
                catch (IOException) { }
            }
            if (originals.Count == 0) Registry.CurrentUser.DeleteSubKeyTree(Key,false);
            else using (var entry = Registry.CurrentUser.CreateSubKey(Key))
                foreach (var pair in originals) entry.SetValue(pair.Key,pair.Value);
            throw;
        }
        finally { File.Delete(temp); }
    }

    static void Remove()
    {
        if (MessageBox.Show("Remove StarSignal and keep your presets?", "StarSignal",MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        File.Delete(App);
        File.Delete(Menu);
        if (OwnLogin()) File.Delete(Login);
        Registry.CurrentUser.DeleteSubKeyTree(Key,false);
        if (!string.Equals(Application.ExecutablePath,Installer,StringComparison.OrdinalIgnoreCase)) File.Delete(Installer);
        MessageBox.Show("Removed StarSignal. Saved data is in " + Path.Combine(Root,"Data"));
    }

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        try
        {
            if (Array.IndexOf(args,"--uninstall") >= 0) { Remove(); return; }
            using (var dialog = new Form {
                Text = "StarSignal setup", Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath),
                BackColor = System.Drawing.Color.FromArgb(36,33,55), ForeColor = System.Drawing.Color.White,
                Font = new System.Drawing.Font("Segoe UI",10), ClientSize = new System.Drawing.Size(470,195),
                StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false })
            {
                var login = new CheckBox { Text = "Open in the tray at Windows sign-in", Left = 24, Top = 78, Width = 415, Checked = OwnLogin() };
                var install = new Button { Text = "Install / update", Left = 24, Top = 125, Width = 190, Height = 42, FlatStyle = FlatStyle.Flat, BackColor = System.Drawing.Color.MediumPurple };
                var remove = new Button { Text = "Uninstall", Left = 232, Top = 125, Width = 150, Height = 42, FlatStyle = FlatStyle.Flat, Enabled = File.Exists(App) };
                dialog.Controls.AddRange(new Control[] { new Label { Text = "StarSignal   /   2.0", Left = 20, Top = 20, Width = 410, Height = 45, Font = new System.Drawing.Font("Segoe UI",20,System.Drawing.FontStyle.Bold) },login,install,remove });
                install.Click += (o,e) => {
                    try { Install(login.Checked); MessageBox.Show("Installed. Open StarSignal from Start. Enable activity restore in Settings."); dialog.Close(); }
                    catch (Exception ex) { MessageBox.Show(ex.Message,"Quit StarSignal from the tray and retry"); }
                };
                remove.Click += (o,e) => {
                    try { Remove(); dialog.Close(); }
                    catch (Exception ex) { MessageBox.Show(ex.Message); }
                };
                Application.Run(dialog);
            }
        }
        catch (Exception ex) { MessageBox.Show(ex.Message,"StarSignal setup"); }
    }
}
