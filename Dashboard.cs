using System;
using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [STAThread]
    private static void Main()
    {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Dashboard());
    }
}

internal sealed class Dashboard : Form
{
    private static readonly Color Background = Color.FromArgb(15, 16, 27);
    private static readonly Color Surface = Color.FromArgb(29, 32, 48);
    private static readonly Color Field = Color.FromArgb(36, 43, 61);
    private static readonly Color Ink = Color.FromArgb(241, 243, 251);
    private static readonly Color Muted = Color.FromArgb(171, 183, 209);
    private static readonly Color Accent = Color.FromArgb(146, 239, 213);
    private static readonly Color Green = Color.FromArgb(132, 224, 180);
    private static readonly Color Error = Color.FromArgb(255, 163, 164);
    private static readonly string[] ChannelNames = { "Stable", "PTB", "Canary" };
    private static readonly string[] ActivityNames = { "Playing", "Listening", "Watching", "Competing" };
    private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly ComboBox channel, type;
    private readonly TextBox applicationId, title, details, state, asset, labelOne, urlOne, labelTwo, urlTwo;
    private readonly CheckBox timer;
    private readonly Button apply, clear, preset;
    private readonly Label status, previewType, previewTitle, previewDetails, previewState, previewTimer;
    private readonly Label previewButtonOne, previewButtonTwo;
    private readonly Timer clock = new Timer { Interval = 500 };
    private DiscordRpc active;
    private long started;
    private bool busy, closing;
    private readonly NumericUpDown minutes;
    private readonly CheckBox countdown;
    private int activeMinutes;
    private bool activeCountdown, activeTimer;
    private readonly NotifyIcon tray = new NotifyIcon();
    private bool restoreAtLogin;
    private DateTime nextAttempt;

    public Dashboard()
    {
        SuspendLayout();
        Text = "StarSignal";
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        BackColor = Background;
        ForeColor = Ink;
        ClientSize = new Size(1000, 624);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);

        var mark = new Panel { Location = new Point(25, 20), Size = new Size(48, 48) };
        Controls.Add(mark);
        mark.Paint += (o,e) => {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var area = mark.ClientRectangle;
            using (var fill = new System.Drawing.Drawing2D.LinearGradientBrush(area, Accent, Color.MediumPurple, 45f))
                e.Graphics.FillEllipse(fill, 1, 1, area.Width-2, area.Height-2);
            e.Graphics.ScaleTransform(area.Width/48f, area.Height/48f);
            using (var ink = new SolidBrush(Background))
                e.Graphics.FillPolygon(ink, new[] {new Point(26,5),new Point(29,19),new Point(41,23),
                    new Point(28,28),new Point(21,43),new Point(19,29),new Point(7,24),new Point(20,20)});
        };
        Caption(this, "StarSignal", 86, 12, 650, 42, 26, Ink, true);
        Caption(this, "Discord activity studio", 88, 55, 540, 25, 11, Muted);

        var save = Action(this, "Save preset", 585, 32, 185, 38, false);
        var load = Action(this, "Load preset", 790, 32, 185, 38, false);
        save.Click += (o, e) => PresetFile(true);
        load.Click += (o, e) => PresetFile(false);
        var editor = Card(this, 25, 94, 540, 509, Surface);
        Caption(editor, "Activity settings", 18, 12, 300, 30, 16, Ink, true);
        preset = Action(editor, "VPN preset", 382, 14, 139, 30, false);
        channel = Choice(editor, "Discord client", ChannelNames, 18, 53, 240);
        type = Choice(editor, "Activity type", ActivityNames, 278, 53, 243);
        applicationId = Entry(editor, "Application ID", 18, 113, 330, 20);
        var portal = Action(editor, "Developer Portal", 360, 135, 161, 27, false);
        portal.Click += (sender, args) =>
        {
            try { Process.Start("https://discord.com/developers/applications"); }
            catch (Exception error) { ShowStatus(error.Message, Error); }
        };

        title = Entry(editor, "Activity title", 18, 173, 240, 128);
        asset = Entry(editor, "Large image asset key", 278, 173, 243, 128);
        details = Entry(editor, "Details", 18, 233, 240, 128);
        state = Entry(editor, "Second line", 278, 233, 243, 128);
        labelOne = Entry(editor, "Button 1 label", 18, 293, 240, 32);
        urlOne = Entry(editor, "Button 1 HTTPS URL", 278, 293, 243, 512);
        labelTwo = Entry(editor, "Button 2 label", 18, 353, 240, 32);
        urlTwo = Entry(editor, "Button 2 HTTPS URL", 278, 353, 243, 512);
        timer = new CheckBox { Text = "Show timer", Location = new Point(18, 410), Size = new Size(118, 32) };
        editor.Controls.Add(timer);
        countdown = new CheckBox { Text = "Countdown", Location = new Point(151,410), Size = new Size(120,32) };
        editor.Controls.Add(countdown);
        Caption(editor, "Minutes", 278,410,83,32,10,Muted);
        minutes = new NumericUpDown { Location = new Point(366,415), Width = 155, Maximum = 10080, BackColor = Field, ForeColor = Ink };
        editor.Controls.Add(minutes);
        apply = Action(editor, "Apply presence", 18, 454, 247, 36, true);
        clear = Action(editor, "Clear presence", 278, 454, 243, 36, false);

        var preview = Card(this, 585, 94, 390, 345, Surface);
        Caption(preview, "Activity preview", 18, 12, 320, 36, 16, Ink, true);
        var tile = Card(preview, 18, 60, 354, 265, Background);
        var stripe = new Panel { Dock = DockStyle.Top, Height = 4 };
        tile.Controls.Add(stripe);
        stripe.Paint += (o,e) => {
            using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(stripe.ClientRectangle, Accent, Color.MediumPurple, 0f))
                e.Graphics.FillRectangle(brush, stripe.ClientRectangle);
        };
        previewType = Caption(tile, "", 16, 12, 320, 25, 10, Accent, true);
        previewTitle = Caption(tile, "", 16, 43, 320, 31, 18, Ink, true);
        previewDetails = Caption(tile, "", 16, 83, 320, 24, 10, Ink);
        previewState = Caption(tile, "", 16, 108, 320, 24, 10, Muted);
        previewTimer = Caption(tile, "", 16, 138, 320, 24, 10, Green);
        previewButtonOne = Caption(tile, "", 16, 174, 322, 34, 10, Ink);
        previewButtonTwo = Caption(tile, "", 16, 216, 322, 34, 10, Ink);
        foreach (var label in new[] { previewButtonOne, previewButtonTwo })
        {
            label.BackColor = Field;
            label.TextAlign = ContentAlignment.MiddleCenter;
        }

        var connection = Card(this, 585, 454, 390, 149, Surface);
        Caption(connection, "Connection", 18, 12, 350, 30, 16, Ink, true);
        status = Caption(connection, "", 18, 49, 354, 84, 11, Muted);
        status.TextAlign = ContentAlignment.TopLeft;
        status.AutoEllipsis = false;
        clear.Enabled = false;
        ShowStatus("Open the Discord client you want to use, then apply your activity.", Muted);

        foreach (var field in new[] { title, details, state, labelOne, labelTwo })
            field.TextChanged += (sender, args) => UpdatePreview();
        type.SelectedIndexChanged += (sender, args) => UpdatePreview();
        timer.CheckedChanged += (sender, args) => UpdatePreview();
        preset.Click += (sender, args) =>
        {
            var settings = PresenceSettings.Preset();
            settings.Channel = channel.SelectedIndex;
            settings.Type = 0;
            settings.ApplicationId = applicationId.Text;
            settings.Asset = asset.Text;
            Fill(settings);
        };
        apply.Click += async (sender, args) => await Apply();
        clear.Click += async (sender, args) => await Clear();
        clock.Tick += (sender, args) => UpdateClock();
        LoadSettings();
        tray.Icon = SystemIcons.Application;
        tray.Text = "StarSignal";
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open studio", null, (o,e) => Restore());
        menu.Items.Add("Quit", null, (o,e) => Close());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (o,e) => Restore();
        Resize += (o,e) => { if (WindowState == FormWindowState.Minimized) { tray.Visible = true; Hide(); } };
        FormClosed += (o,e) => tray.Dispose();
        Shown += (o,e) => {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--background") >= 0) {
                restoreAtLogin = applicationId.Text.Length > 0;
                WindowState = FormWindowState.Minimized;
            }
        };
        clock.Tick += async (o,e) => {
            if (!restoreAtLogin || busy || active != null || DateTime.UtcNow < nextAttempt) return;
            nextAttempt = DateTime.UtcNow.AddSeconds(30);
            await Apply();
        };
        clock.Start();
        ResumeLayout(false);
    }

    private void Restore()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        tray.Visible = false;
    }

    private void PresetFile(bool save)
    {
        try
        {
            string folder = Path.Combine(PresenceSettings.DataFolder, "Presets");
            Directory.CreateDirectory(folder);
            using (FileDialog dialog = save ? (FileDialog)new SaveFileDialog() : new OpenFileDialog())
            {
                dialog.InitialDirectory = folder;
                dialog.Filter = "StarSignal presets (*.json)|*.json";
                dialog.DefaultExt = "json";
                dialog.RestoreDirectory = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (save) ReadSettings().Save(dialog.FileName);
                else Fill(PresenceSettings.Read(dialog.FileName));
                Text = "StarSignal  /  " + Path.GetFileNameWithoutExtension(dialog.FileName);
            }
        }
        catch (Exception error) { MessageBox.Show(this, error.Message, "Preset"); }
    }

    private void LoadSettings()
    {
        try { Fill(PresenceSettings.Load()); }
        catch (Exception)
        {
            Fill(PresenceSettings.Preset());
            ShowStatus("Saved settings could not be loaded. The VPN preset is ready to edit.", Error);
        }
    }

    private void Fill(PresenceSettings settings)
    {
        channel.SelectedIndex = settings.Channel >= 0 && settings.Channel < ChannelNames.Length ? settings.Channel : 0;
        type.SelectedIndex = settings.Type >= 0 && settings.Type < ActivityNames.Length ? settings.Type : 0;
        applicationId.Text = settings.ApplicationId ?? "";
        title.Text = settings.Title ?? "";
        details.Text = settings.Details ?? "";
        state.Text = settings.State ?? "";
        asset.Text = settings.Asset ?? "";
        minutes.Value = Math.Max(0, Math.Min(10080, settings.Minutes));
        countdown.Checked = settings.Countdown;
        timer.Checked = settings.Timer;
        labelOne.Text = settings.ButtonOne ?? "";
        urlOne.Text = settings.UrlOne ?? "";
        labelTwo.Text = settings.ButtonTwo ?? "";
        urlTwo.Text = settings.UrlTwo ?? "";
        UpdatePreview();
    }

    private PresenceSettings ReadSettings()
    {
        return new PresenceSettings {
            Channel = channel.SelectedIndex, Type = type.SelectedIndex, ApplicationId = applicationId.Text.Trim(),
            Title = title.Text.Trim(), Details = details.Text.Trim(), State = state.Text.Trim(), Asset = asset.Text.Trim(),
            Minutes = (int)minutes.Value, Countdown = countdown.Checked, Timer = timer.Checked, ButtonOne = labelOne.Text.Trim(), UrlOne = urlOne.Text.Trim(),
            ButtonTwo = labelTwo.Text.Trim(), UrlTwo = urlTwo.Text.Trim()
        };
    }

    private async Task Apply()
    {
        PresenceSettings settings = ReadSettings();
        long start = started == 0 ? (long)(DateTime.UtcNow - Epoch).TotalSeconds : started;
        bool reuse = active != null && !active.Closed.IsCompleted &&
            active.Channel == settings.Channel && active.ApplicationId == settings.ApplicationId;
        if (settings.Timer && settings.Countdown && settings.Minutes == 0)
        { ShowStatus("Set a countdown of at least one minute.", Error); return; }
        if (!reuse || settings.Countdown != activeCountdown || settings.Minutes != activeMinutes || settings.Timer != activeTimer)
            start = (long)(DateTime.UtcNow - Epoch).TotalSeconds + (settings.Countdown ? 1 : -1) * settings.Minutes * 60L;
        object activity;
        try { activity = settings.Activity(start); }
        catch (ArgumentException error) { ShowStatus(error.Message + ActiveNote(), Error); return; }

        SetBusy(true);
        DiscordRpc target = reuse ? active : null;
        try
        {
            ShowStatus("Connecting to Discord " + ChannelNames[settings.Channel] + "...", Muted);
            settings.Save();
            if (!reuse)
            {
                target = await Task.Run(() => DiscordRpc.Connect(settings.Channel, settings.ApplicationId));
                await ReleaseActive();
            }
            await target.SetActivity(activity);
            active = target;
            started = start;
            activeMinutes = settings.Minutes;
            activeCountdown = settings.Countdown;
            activeTimer = settings.Timer;
            ShowStatus("Live on Discord " + ChannelNames[active.Channel] + " as @" + active.Username + ".", Green);
            if (!reuse) WatchConnection(target);
        }
        catch (Exception error)
        {
            if (target != null)
            {
                if (target == active) { active = null; started = 0; }
                target.Dispose();
            }
            ShowStatus(error.Message + ActiveNote(), Error);
        }
        finally { SetBusy(false); UpdateClock(); }
    }

    private string ActiveNote()
    {
        return active == null ? "" : " The previous activity is still live on " + ChannelNames[active.Channel] + ".";
    }

    private async void WatchConnection(DiscordRpc target)
    {
        await target.Closed;
        if (closing || active != target) return;
        active = null;
        started = 0;
        clear.Enabled = false;
        ShowStatus("Discord disconnected. Apply again after you reopen the client.", Error);
        UpdateClock();
    }

    private async Task ReleaseActive()
    {
        DiscordRpc previous = active;
        active = null;
        started = 0;
        if (previous == null) return;
        try { await previous.SetActivity(null); }
        finally { previous.Dispose(); }
    }

    private async Task Clear()
    {
        restoreAtLogin = false;
        SetBusy(true);
        try { await ReleaseActive(); ShowStatus("Presence cleared.", Muted); }
        catch (Exception error) { ShowStatus("Could not confirm clearing. " + error.Message, Error); }
        finally { SetBusy(false); UpdateClock(); }
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        if (closing) { base.OnFormClosing(e); return; }
        if (busy) { e.Cancel = true; return; }
        if (active == null) { clock.Dispose(); base.OnFormClosing(e); return; }
        e.Cancel = true;
        await Clear();
        closing = true;
        clock.Dispose();
        Close();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        apply.Enabled = !value;
        preset.Enabled = !value;
        clear.Enabled = !value && active != null;
    }

    private void ShowStatus(string message, Color color)
    {
        status.Text = message;
        status.ForeColor = color;
    }

    private void UpdatePreview()
    {
        previewType.Text = type.SelectedIndex < 0 ? "" : ActivityNames[type.SelectedIndex].ToUpperInvariant();
        previewTitle.Text = title.Text.Trim().Length == 0 ? "Discord application name" : title.Text.Trim();
        previewDetails.Text = details.Text.Trim();
        previewState.Text = state.Text.Trim();
        previewButtonOne.Visible = labelOne.Text.Trim().Length > 0;
        previewButtonTwo.Visible = labelTwo.Text.Trim().Length > 0;
        previewButtonOne.Text = labelOne.Text.Trim();
        previewButtonTwo.Text = labelTwo.Text.Trim();
        UpdateClock();
    }

    private void UpdateClock()
    {
        bool matching = started != 0 && activeTimer && activeCountdown == countdown.Checked && activeMinutes == minutes.Value;
        long delta = (long)(DateTime.UtcNow - Epoch).TotalSeconds - started;
        long seconds = matching ? Math.Max(0, countdown.Checked ? -delta : delta) : (long)minutes.Value * 60;
        previewTimer.Text = timer.Checked ? string.Format("{0}:{1:00}:{2:00} {3}", seconds / 3600,
            seconds / 60 % 60, seconds % 60, countdown.Checked ? "remaining" : "elapsed") : "";
    }

    private static Panel Card(Control parent, int x, int y, int width, int height, Color color)
    {
        var card = new Panel { Location = new Point(x, y), Size = new Size(width, height), BackColor = color };
        card.Paint += (o,e) => {
            var r = card.ClientRectangle;
            using (var border = new Pen(Color.FromArgb(53, 57, 77)))
                e.Graphics.DrawRectangle(border, 0, 0, r.Width-1, r.Height-1);
        };
        parent.Controls.Add(card);
        return card;
    }

    private static Label Caption(Control parent, string text, int x, int y, int width, int height,
        float size, Color color, bool bold = false)
    {
        var label = new Label {
            Text = text, Location = new Point(x, y), Size = new Size(width, height), AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft, ForeColor = color,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
        };
        parent.Controls.Add(label);
        return label;
    }

    private static TextBox Entry(Control parent, string caption, int x, int y, int width, int max)
    {
        Caption(parent, caption, x, y, width, 20, 9, Muted);
        var box = new TextBox { AccessibleName = caption, Location = new Point(x, y + 22),
            Size = new Size(width, 27), MaxLength = max, BackColor = Field, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle };
        parent.Controls.Add(box);
        return box;
    }

    private static ComboBox Choice(Control parent, string caption, string[] options, int x, int y, int width)
    {
        Caption(parent, caption, x, y, width, 20, 9, Muted);
        var box = new ComboBox { AccessibleName = caption, Location = new Point(x, y + 22), Width = width,
            BackColor = Field, ForeColor = Ink, FlatStyle = FlatStyle.Flat, DropDownStyle = ComboBoxStyle.DropDownList };
        box.DrawMode = DrawMode.OwnerDrawFixed;
        box.DrawItem += (sender, args) =>
        {
            if (args.Index < 0) return;
            bool selected = (args.State & DrawItemState.Selected) != 0;
            using (var brush = new SolidBrush(selected ? Accent : Field))
                args.Graphics.FillRectangle(brush, args.Bounds);
            TextRenderer.DrawText(args.Graphics, box.GetItemText(box.Items[args.Index]), box.Font,
                args.Bounds, selected ? Background : Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
        box.Items.AddRange(options);
        parent.Controls.Add(box);
        return box;
    }

    private static Button Action(Control parent, string text, int x, int y, int width, int height, bool primary)
    {
        var button = new Button { Text = text, Location = new Point(x, y), Size = new Size(width, height),
            FlatStyle = FlatStyle.Flat, BackColor = primary ? Accent : Field, ForeColor = primary ? Background : Ink,
            Font = new Font("Segoe UI", 10, FontStyle.Bold), UseVisualStyleBackColor = false, Cursor = Cursors.Hand };
        button.FlatAppearance.BorderSize = 0;
        parent.Controls.Add(button);
        return button;
    }
}

