using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Markup;
using Forms = System.Windows.Forms;

[assembly: AssemblyVersion("2.0.0.0")]
[assembly: AssemblyProduct("StarSignal")]

internal class Dashboard
{
    static object Resource(string name)
    {
        using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            return XamlReader.Load(input);
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool first;
        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\StarSignal.Open.2", out first))
        {
            bool background = Array.IndexOf(args, "--background") >= 0;
            if (!first) { if (!background) signal.Set(); return; }
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                var studio = new Dashboard(background);
                var listener = ThreadPool.RegisterWaitForSingleObject(signal,
                    (state,timeout) => app.Dispatcher.BeginInvoke(new Action(studio.Open)), null, -1, false);
                app.Run();
                listener.Unregister(null);
            }
            catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "StarSignal"); }
        }
    }

    readonly Window window = (Window)Resource("Studio.xaml");
    readonly Forms.NotifyIcon tray = new Forms.NotifyIcon();
    readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    readonly string[] kinds = { "Playing", "Listening", "Watching", "Competing" };
    readonly string[] modes = { "Timer off", "Elapsed", "Countdown" };
    readonly Session session;
    readonly Button[] channels = new Button[3];
    readonly string startup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "StarSignal.lnk");
    readonly string folder = Path.Combine(PresenceSettings.DataFolder, "Presets");
    int channel, kind, mode;
    bool quitting, filling, clearing;
    string draft = "New activity";
    string loadedPath;
    T Find<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
    TextBox Box(string name) { return Find<TextBox>(name); }
    TextBlock Label(string name) { return Find<TextBlock>(name); }
    Button Btn(string name) { return Find<Button>(name); }
    CheckBox Check(string name) { return Find<CheckBox>(name); }
    ListBox List { get { return Find<ListBox>("Presets"); } }
    void On(string name, Action action)
    {
        Btn(name).Click += (o,e) => {
            try { action(); }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "StarSignal"); }
        };
    }

    public Dashboard(bool background)
    {
        window.MaxHeight = SystemParameters.WorkArea.Height;
        window.MaxWidth = SystemParameters.WorkArea.Width;
        Directory.CreateDirectory(folder);
        Profile profile;
        try { profile = Profile.Load(); }
        catch (Exception ex)
        {
            profile = new Profile();
            MessageBox.Show("Could not restore your previous session. " + ex.Message, "StarSignal");
        }
        session = new Session(profile, background);
        session.Changed += Refresh;
        Find<ContentControl>("Logo").Content = Resource("Star.xaml");
        Find<ContentControl>("Mascot").Content = Resource("Star.xaml");
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var button = new Button { Content = Session.Clients[i], Padding = new Thickness(3,10,3,10) };
            channels[i] = button;
            Find<System.Windows.Controls.Primitives.UniformGrid>("Clients").Children.Add(button);
            button.Click += (o,e) => { channel = index; Preview(); };
        }
        On("Kind", () => SelectMenu("Kind", kinds, i => kind = i));
        On("TimerMode", () => SelectMenu("TimerMode", modes, i => mode = i));
        On("Library", () => { ReloadList(); Toggle("Shelf"); });
        On("Options", () => Toggle("Preferences"));
        On("Portal", () => Process.Start("https://discord.com/developers/applications"));
        On("Folder", () => Process.Start(PresenceSettings.DataFolder));
        On("VPN", () => {
            var s = PresenceSettings.Preset();
            s.Channel = channel;
            s.ApplicationId = Box("AppId").Text;
            s.Asset = Box("Asset").Text;
            Fill(s,"VPN preset");
        });
        On("Apply", () => Publish(false));
        On("Reset", () => Publish(true));
        Btn("Reset").ToolTip = "Apply this draft and restart its timer";
        On("Clear", () => Clear());
        foreach (string name in new[] { "AppId","TitleBox","Asset","Details","State","Label1","Url1","Label2","Url2","Duration" })
            Box(name).TextChanged += (o,e) => { if (!filling) Preview(); };
        SetupLibrary();
        Check("ToTray").IsChecked = profile.CloseToTray;
        Check("Resume").IsChecked = profile.Resume;
        Check("Motion").IsChecked = profile.Motion;
        Check("Login").IsChecked = File.Exists(startup) && OwnShortcut();
        Check("Resume").IsEnabled = Check("Login").IsChecked == true;
        Check("ToTray").Click += (o,e) => { profile.CloseToTray = Check("ToTray").IsChecked == true; session.Save(); };
        Check("Resume").Click += (o,e) => { profile.Resume = Check("Resume").IsChecked == true; session.Save(); };
        Check("Motion").Click += (o,e) => { profile.Motion = Check("Motion").IsChecked == true; Animate(); session.Save(); };
        Check("Login").Click += (o,e) => SetStartup();
        try { Fill(profile.Published ?? PresenceSettings.Load(), profile.Published == null ? "New activity" : "Last applied"); }
        catch (Exception ex) { Fill(PresenceSettings.Preset(),"VPN preset"); Label("Hint").Text = ex.Message; }
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
        window.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(tray.Icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        tray.ContextMenuStrip = new Forms.ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("Open StarSignal",null,(o,e) => Open());
        tray.ContextMenuStrip.Items.Add("Clear activity",null,(o,e) => Clear());
        tray.ContextMenuStrip.Items.Add("Quit",null,(o,e) => Quit());
        tray.DoubleClick += (o,e) => Open();
        tray.Visible = true;
        window.SizeChanged += (o,e) => {
            bool compact = window.ActualWidth < 955;
            var preview = Find<StackPanel>("PreviewPanel");
            Grid.SetColumn(preview,compact ? 0 : 1);
            Grid.SetRow(preview,compact ? 1 : 0);
            Find<Grid>("Workspace").ColumnDefinitions[1].Width = compact ? new GridLength(0) : new GridLength(1,GridUnitType.Star);
        };
        window.StateChanged += (o,e) => { if (window.WindowState == WindowState.Minimized) window.Hide(); };
        window.IsVisibleChanged += (o,e) => Animate();
        window.Closing += (o,e) => {
            if (quitting) return;
            e.Cancel = true;
            if (profile.CloseToTray) window.Hide();
            else window.Dispatcher.BeginInvoke(new Action(Quit));
        };
        Application.Current.SessionEnding += (o,e) => { quitting = true; tray.Dispose(); };
        clock.Tick += async (o,e) => { if (window.IsVisible) UpdateTime(); await session.Tick(); };
        clock.Start();
        Refresh();
        if (!background) Open();
    }

    bool OwnShortcut()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic shortcut = shell.CreateShortcut(startup);
        return string.Equals(shortcut.TargetPath, Forms.Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
    }

    void SetStartup()
    {
        try
        {
            if (Check("Login").IsChecked == true)
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic link = shell.CreateShortcut(startup);
                link.TargetPath = Forms.Application.ExecutablePath;
                link.Arguments = "--background";
                link.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
                link.Save();
            }
            else if (OwnShortcut()) File.Delete(startup);
        }
        catch (Exception ex) { Check("Login").IsChecked = false; MessageBox.Show(ex.Message); }
        Check("Resume").IsEnabled = Check("Login").IsChecked == true;
    }

    void Open()
    {
        window.Show();
        window.WindowState = WindowState.Normal;
        window.Activate();
        window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.5,1,TimeSpan.FromMilliseconds(210)));
    }

    void Animate()
    {
        var previous = Find<ContentControl>("Mascot").RenderTransform as TranslateTransform;
        if (previous != null) previous.BeginAnimation(TranslateTransform.YProperty,null);
        var shift = new TranslateTransform();
        Find<ContentControl>("Mascot").RenderTransform = shift;
        if (!session.Data.Motion || !window.IsVisible || !SystemParameters.ClientAreaAnimation) return;
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6,6,TimeSpan.FromSeconds(1.8)) {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        });
    }

    void Toggle(string name)
    {
        var panel = Find<Border>(name);
        panel.Visibility = panel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (panel.Visibility == Visibility.Visible)
            panel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(180)));
    }

    void SelectMenu(string name, string[] choices, Action<int> choose)
    {
        var menu = new ContextMenu { PlacementTarget = Btn(name), Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            var item = new MenuItem { Header = choices[i], MinWidth = Btn(name).ActualWidth };
            item.Click += (o,e) => { choose(index); Preview(); };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void ReloadList()
    {
        List.Items.Clear();
        foreach (var file in Directory.GetFiles(folder,"*.json")) List.Items.Add(Path.GetFileNameWithoutExtension(file));
    }

    string Destination()
    {
        string name = Box("PresetName").Text.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith("."))
            throw new ArgumentException("Enter a valid preset name.");
        return Path.Combine(folder,name + ".json");
    }

    string Selected()
    {
        if (List.SelectedItem == null) throw new ArgumentException("Select a saved preset first.");
        return Path.Combine(folder,List.SelectedItem + ".json");
    }

    void LoadPreset(string path)
    {
        var s = PresenceSettings.Read(path);
        s.Validate();
        s.ValidateButtons();
        if (!string.IsNullOrEmpty(s.ApplicationId)) s.Activity(0);
        Fill(s,Path.GetFileNameWithoutExtension(path));
        loadedPath = path;
        Find<Border>("Shelf").Visibility = Visibility.Collapsed;
    }

    void SetupLibrary()
    {
        List.SelectionChanged += (o,e) => { if (List.SelectedItem != null) Box("PresetName").Text = List.SelectedItem.ToString(); };
        On("Save", () => {
            string path = Destination();
            if (File.Exists(path) && MessageBox.Show("Replace this preset?", "StarSignal", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            var s = Read();
            s.Validate();
            s.ValidateButtons();
            if (!string.IsNullOrEmpty(s.ApplicationId)) s.Activity(0);
            s.Save(path);
            loadedPath = path;
            draft = Path.GetFileNameWithoutExtension(path);
            Label("Draft").Text = draft;
            ReloadList();
        });
        On("Load", () => LoadPreset(Selected()));
        On("Rename", () => {
            string from = Selected(), to = Destination();
            File.Move(from,to);
            if (from == loadedPath) { loadedPath = to; draft = Path.GetFileNameWithoutExtension(to); Label("Draft").Text = draft; }
            ReloadList();
        });
        On("Copy", () => {
            string from = Selected(), to = Destination();
            if (from == to) to = Path.Combine(folder,List.SelectedItem + " copy.json");
            File.Copy(from,to);
            ReloadList();
        });
        On("Delete", () => {
            string path = Selected();
            if (MessageBox.Show("Delete " + List.SelectedItem + "?", "StarSignal", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            File.Delete(path);
            if (path == loadedPath) { loadedPath = null; draft = "New activity"; Label("Draft").Text = draft; }
            ReloadList();
        });
        On("Import", () => {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "JSON preset|*.json" };
            if (dialog.ShowDialog(window) == true) LoadPreset(dialog.FileName);
        });
        On("Export", () => {
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "JSON preset|*.json", FileName = draft };
            if (dialog.ShowDialog(window) == true)
            {
                var s = Read();
                s.Validate();
                s.ValidateButtons();
                s.Save(dialog.FileName);
            }
        });
    }

    static string Format(long seconds)
    {
        return string.Format("{0:00}:{1:00}:{2:00}",seconds / 3600,seconds / 60 % 60,seconds % 60);
    }

    int Duration()
    {
        var parts = Box("Duration").Text.Split(':');
        int h,m,s;
        if (parts.Length != 3 || !int.TryParse(parts[0],out h) || !int.TryParse(parts[1],out m) ||
            !int.TryParse(parts[2],out s) || h < 0 || h > 168 || m < 0 || m > 59 || s < 0 || s > 59 ||
            h * 3600 + m * 60 + s > 604800) return -1;
        return h * 3600 + m * 60 + s;
    }

    void Fill(PresenceSettings s, string name)
    {
        s.Validate();
        filling = true;
        loadedPath = null;
        draft = name;
        channel = s.Channel;
        kind = s.Type;
        mode = s.Timer ? (s.Countdown ? 2 : 1) : 0;
        Box("AppId").Text = s.ApplicationId;
        Box("TitleBox").Text = s.Title;
        Box("Details").Text = s.Details;
        Box("State").Text = s.State;
        Box("Asset").Text = s.Asset;
        Box("Label1").Text = s.ButtonOne;
        Box("Label2").Text = s.ButtonTwo;
        Box("Url1").Text = s.UrlOne;
        Box("Url2").Text = s.UrlTwo;
        Box("Duration").Text = Format(s.Minutes * 60 + s.Seconds);
        filling = false;
        Preview();
        Label("Draft").Text = draft;
    }

    PresenceSettings Read()
    {
        int seconds = Duration();
        if (mode != 0 && seconds < 0) throw new ArgumentException("Use HH:MM:SS up to 168:00:00.");
        seconds = Math.Max(0,seconds);
        return new PresenceSettings {
            Channel = channel, Type = kind, ApplicationId = Box("AppId").Text.Trim(),
            Title = Box("TitleBox").Text.Trim(), Details = Box("Details").Text.Trim(), State = Box("State").Text.Trim(),
            Asset = Box("Asset").Text.Trim(), Timer = mode != 0, Countdown = mode == 2, Minutes = seconds / 60, Seconds = seconds % 60,
            ButtonOne = Box("Label1").Text.Trim(), ButtonTwo = Box("Label2").Text.Trim(),
            UrlOne = Box("Url1").Text.Trim(), UrlTwo = Box("Url2").Text.Trim()
        };
    }

    void Preview()
    {
        Label("Draft").Text = draft + "  ·  Edited";
        for (int i = 0; i < 3; i++)
        {
            channels[i].Background = i == channel ? Brushes.Thistle : new SolidColorBrush(Color.FromRgb(55,50,79));
            channels[i].Foreground = i == channel ? Brushes.MidnightBlue : Brushes.White;
        }
        Btn("Kind").Content = kinds[kind] + "   ▾";
        Btn("TimerMode").Content = modes[mode] + "   ▾";
        Box("Duration").IsEnabled = mode != 0;
        Btn("Reset").IsEnabled = mode != 0 && !session.Busy && !clearing;
        Label("Mode").Text = "DRAFT   /   " + kinds[kind].ToUpperInvariant() + "   ·   " + Session.Clients[channel];
        Label("Headline").Text = string.IsNullOrWhiteSpace(Box("TitleBox").Text) ? "Discord application" : Box("TitleBox").Text;
        Label("Line1").Text = Box("Details").Text;
        Label("Art").Text = string.IsNullOrWhiteSpace(Box("Asset").Text) ? "" : "Artwork  ·  " + Box("Asset").Text;
        Label("Line2").Text = Box("State").Text;
        var links = Find<StackPanel>("Links");
        links.Children.Clear();
        Label("Hint").Text = "";
        foreach (string number in new[] { "1","2" })
        {
            string text = Box("Label"+number).Text.Trim(), url = Box("Url"+number).Text.Trim();
            if (text == "" && url == "") continue;
            Uri uri;
            if (text == "" || !Uri.TryCreate(url,UriKind.Absolute,out uri) || uri.Scheme != "https" || uri.UserInfo != "")
                Label("Hint").Text = "Check button " + number + " and its HTTPS link.";
            links.Children.Add(new Border {
                Background = new SolidColorBrush(Color.FromRgb(56,50,80)), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9), Margin = new Thickness(0,3,0,3), ToolTip = url,
                Child = new TextBlock { Text = text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap }
            });
        }
        UpdateTime();
    }

    void UpdateTime()
    {
        int duration = Duration();
        if (mode == 0 || duration < 0) { Label("Time").Text = mode == 0 ? "" : "Use HH:MM:SS"; return; }
        long delta = Session.Now - session.Data.Anchor;
        long seconds = session.Matches(Read()) ? Math.Max(0,mode == 2 ? -delta : delta) : duration;
        Label("Time").Text = Format(seconds) + (mode == 2 ? " remaining" : " elapsed");
    }

    void Refresh()
    {
        if (quitting) return;
        var live = session.Current;
        string status = live == null ? (session.Waiting ? "Waiting for Discord" : "Offline") :
            "Live on " + Session.Clients[live.Channel] + "  ·  " + session.Data.Published.Title;
        Label("Live").Text = status;
        Label("Status").Text = session.Message;
        tray.Text = "StarSignal · " + status.Substring(0, Math.Min(46,status.Length));
        Btn("Apply").IsEnabled = !session.Busy && !clearing;
        Btn("Reset").IsEnabled = Btn("Apply").IsEnabled && mode != 0;
        Btn("Clear").IsEnabled = !clearing && (live != null || session.Waiting || session.Busy || session.Data.Armed);
        UpdateTime();
    }

    async void Publish(bool reset)
    {
        try
        {
            var settings = Read();
            await session.Publish(settings,reset,false);
        }
        catch (Exception ex) { Label("Hint").Text = ex.Message; }
    }

    async void Clear()
    {
        if (clearing || quitting) return;
        clearing = true;
        await session.Clear(false);
        clearing = false;
        Refresh();
    }

    async void Quit()
    {
        if (quitting) return;
        quitting = true;
        clock.Stop();
        tray.Visible = false;
        await session.Clear(true);
        tray.Dispose();
        Application.Current.Shutdown();
    }
}
