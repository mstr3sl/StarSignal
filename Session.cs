using System;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

public sealed class Profile
{
    public PresenceSettings Published { get; set; }
    public long Anchor { get; set; }
    public bool Armed { get; set; }
    public bool Resume { get; set; }
    public bool CloseToTray { get; set; }
    public bool Motion { get; set; }
    public string UserId { get; set; }

    static readonly string FileName = Path.Combine(PresenceSettings.DataFolder, "session.json");

    public Profile() { CloseToTray = Motion = true; }

    public static Profile Load()
    {
        if (!File.Exists(FileName)) return new Profile();
        var saved = new JavaScriptSerializer().Deserialize<Profile>(File.ReadAllText(FileName));
        if (saved == null) throw new InvalidDataException("Empty session file.");
        if (saved.Published != null) saved.Published.Activity(saved.Anchor);
        return saved;
    }

    public void Write()
    {
        Directory.CreateDirectory(PresenceSettings.DataFolder);
        string tmp = FileName + ".tmp";
        File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
        if (File.Exists(FileName)) File.Replace(tmp, FileName, null);
        else File.Move(tmp, FileName);
    }

    public static void Log(string message)
    {
        try
        {
            string path = Path.Combine(PresenceSettings.DataFolder, "connection.log");
            if (File.Exists(path) && new FileInfo(path).Length > 65536) File.WriteAllText(path, "");
            File.AppendAllText(path, DateTime.UtcNow.ToString("s") + " " + message + Environment.NewLine);
        }
        catch (Exception) { }
    }
}

internal sealed class Session
{
    public static readonly string[] Clients = { "Stable", "PTB", "Canary" };
    public readonly Profile Data;
    public event Action Changed = delegate {};
    public string Message = "Choose an activity and click Apply.";
    public bool Busy, Waiting;
    public DiscordRpc Current;
    private bool stopped;
    private int failures;
    private DateTime retry;
    private int revision;
    public static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }

    public Session(Profile data, bool background)
    {
        Data = data;
        Waiting = background && data.Resume && data.Armed && data.Published != null;
        if (Waiting) Message = "Waiting for Discord.";
    }

    public bool Matches(PresenceSettings s)
    {
        var p = Data.Published;
        return p != null && (Current != null || Waiting) && p.Channel == s.Channel &&
            p.ApplicationId == s.ApplicationId && p.Timer == s.Timer && p.Countdown == s.Countdown &&
            p.Minutes == s.Minutes && p.Seconds == s.Seconds;
    }

    public void Save()
    {
        try { Data.Write(); }
        catch (Exception ex) { Message = "Could not save session. " + ex.Message; }
        Changed();
    }

    public async Task Tick()
    {
        if (Busy || stopped) return;
        if (Current != null && Data.Published.Timer && Data.Published.Countdown && Data.Anchor <= Now)
        {
            await Clear(false);
            return;
        }
        if (!Waiting || Current != null || DateTime.UtcNow < retry) return;
        var s = Data.Published;
        if (s.Timer && s.Countdown && Data.Anchor <= Now)
        {
            Waiting = false;
            Data.Armed = false;
            Message = "Countdown finished. Restart it to publish again.";
            Save();
            return;
        }
        await Publish(s, false, true);
    }

    public async Task Publish(PresenceSettings s, bool reset, bool automatic)
    {
        if (Busy || stopped) return;
        long duration = 60L * s.Minutes + s.Seconds;
        long anchor = !reset && Matches(s) ? Data.Anchor : Now + (s.Countdown ? duration : -duration);
        object activity;
        try { activity = s.Activity(anchor); }
        catch (Exception ex) { Message = ex.Message; Changed(); return; }
        int operation = ++revision;
        Busy = true;
        Message = "Connecting to " + Clients[s.Channel] + "...";
        Changed();
        DiscordRpc old = Current;
        DiscordRpc target = null;
        bool reuse = old != null && old.Channel == s.Channel && old.ApplicationId == s.ApplicationId;
        try
        {
            target = reuse ? old : await Task.Run(() => DiscordRpc.Connect(s.Channel, s.ApplicationId));
            if (operation != revision) return;
            if (automatic && !string.IsNullOrEmpty(Data.UserId) && Data.UserId != target.UserId)
                throw new InvalidDataException("Discord account changed. Apply manually to confirm.");
            await target.SetActivity(activity);
            if (operation != revision)
            {
                try { await target.SetActivity(null); } catch (IOException) { }
                return;
            }
            Current = target;
            Data.Published = s;
            Data.Anchor = anchor;
            Data.UserId = target.UserId;
            Data.Armed = true;
            Waiting = false;
            failures = 0;
            Message = "Connected as @" + target.Username;
            Profile.Log("Published " + Clients[s.Channel]);
            Save();
            if (!reuse) Watch(target);
            if (old != null && !reuse)
            {
                try { if (old.Channel != s.Channel) await old.SetActivity(null); }
                catch (Exception) { Message = "New activity live. Previous clear unconfirmed."; }
                finally { old.Dispose(); }
            }
        }
        catch (Exception ex)
        {
            if (operation != revision) return;
            Message = ex.Message;
            Profile.Log("Apply failed " + Clients[s.Channel] + " " + ex.GetType().Name);
            if (automatic)
            {
                Waiting = !(ex is InvalidDataException);
                if (Waiting) Retry();
            }
        }
        finally
        {
            if (target != null && target != Current) target.Dispose();
            Busy = false;
            Changed();
        }
    }

    private void Retry()
    {
        Waiting = true;
        int seconds = Math.Min(60, 2 << Math.Min(5, failures++));
        retry = DateTime.UtcNow.AddSeconds(seconds);
        Message += " Retrying in " + seconds + "s.";
    }

    private async void Watch(DiscordRpc connection)
    {
        await connection.Closed;
        if (Current != connection || stopped) return;
        Current = null;
        Message = "Discord disconnected.";
        Profile.Log("Disconnected");
        if (Data.Armed) Retry();
        Changed();
    }

    public async Task Clear(bool quit)
    {
        bool wasBusy = Busy;
        Busy = true;
        revision++;
        stopped = quit;
        Waiting = false;
        var old = Current;
        Current = null;
        Message = "Activity cleared.";
        if (!quit)
        {
            Data.Armed = false;
            Save();
        }
        if (old != null)
        {
            try
            {
                var clearing = old.SetActivity(null);
                if (await Task.WhenAny(clearing, Task.Delay(1600)) == clearing) await clearing;
                else Message = "Discord did not confirm clearing.";
            }
            catch (Exception ex) { Message = ex.Message; }
            finally { old.Dispose(); }
        }
        if (!wasBusy) Busy = false;
        Changed();
    }
}
