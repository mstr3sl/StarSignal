using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public sealed class PresenceSettings
{
    public int Channel { get; set; }
    public int Type { get; set; }
    public string ApplicationId { get; set; }
    public string Title { get; set; }
    public string Details { get; set; }
    public string State { get; set; }
    public string Asset { get; set; }
    public int Minutes { get; set; }
    public bool Countdown { get; set; }
    public bool Timer { get; set; }
    public string ButtonOne { get; set; }
    public string UrlOne { get; set; }
    public string ButtonTwo { get; set; }
    public string UrlTwo { get; set; }

    public static readonly string DataFolder = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable.flag"))
        ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSignal", "Data");
    private static readonly string SettingsPath = Path.Combine(DataFolder, "settings.json");
    private static readonly string LegacyPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PresenceStudio", "settings.json");
    private static readonly int[] DiscordTypes = { 0, 2, 3, 5 };

    public static PresenceSettings Preset()
    {
        return new PresenceSettings {
            Title = "Mullvad VPN",
            Details = "Connected to ca-tor-wg-001",
            Timer = true,
            ButtonOne = "Real IP: 192.0.2.42",
            UrlOne = "https://example.com/",
            ButtonTwo = "VPN IP: 203.0.113.87",
            UrlTwo = "https://example.org/"
        };
    }

    public static PresenceSettings Load()
    {
        return Read(File.Exists(SettingsPath) ? SettingsPath : LegacyPath);
    }

    public static PresenceSettings Read(string path)
    {
        if (!File.Exists(path)) return Preset();
        return new JavaScriptSerializer().Deserialize<PresenceSettings>(File.ReadAllText(path)) ?? Preset();
    }

    public void Save() { Save(SettingsPath); }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public object Activity(long started)
    {
        ulong parsed;
        if (!Regex.IsMatch(ApplicationId ?? "", "\\A[0-9]{17,20}\\z") || !ulong.TryParse(ApplicationId, out parsed))
            throw new ArgumentException("Enter the Application ID from the Discord Developer Portal.");

        var activity = new Dictionary<string, object> { { "type", DiscordTypes[Type] } };
        if (!string.IsNullOrEmpty(Title)) activity.Add("name", Title);
        if (!string.IsNullOrEmpty(Details)) activity.Add("details", Details);
        if (!string.IsNullOrEmpty(State)) activity.Add("state", State);
        if (!string.IsNullOrEmpty(Asset)) activity.Add("assets", new { large_image = Asset });
        if (Timer) activity.Add("timestamps", new Dictionary<string, long> { { Countdown ? "end" : "start", started } });

        var buttons = new List<object>();
        AddButton(buttons, 1, ButtonOne, UrlOne);
        AddButton(buttons, 2, ButtonTwo, UrlTwo);
        if (buttons.Count > 0) activity.Add("buttons", buttons);
        return activity;
    }

    private static void AddButton(List<object> buttons, int number, string label, string url)
    {
        if (string.IsNullOrEmpty(label) && string.IsNullOrEmpty(url)) return;
        Uri address;
        if (string.IsNullOrEmpty(label) || !Uri.TryCreate(url, UriKind.Absolute, out address) ||
            address.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(address.Host) || !string.IsNullOrEmpty(address.UserInfo))
            throw new ArgumentException("Button " + number + " needs a label and a valid HTTPS URL. Clear both to hide it.");
        buttons.Add(new { label = label, url = address.AbsoluteUri });
    }
}
