// Copyright (c) 2026 Youssef Emad. All rights reserved.
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using HidSharp;
using Microsoft.Win32;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace DS4Launcher;

public record Game(string Name, string Path, string? Emulator);
public record Item(Func<string> Label, string Glyph, Action Run);

public static class Program
{
    [STAThread]
    public static void Main() => new Application().Run(new MainWindow());
}

class Row
{
    public StackPanel Panel = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    public TranslateTransform Shift = new();
    public List<Border> Tiles = new();
    public double Size, Step;
    public int Index;
    public Row(double size, double step) { Size = size; Step = step; Panel.RenderTransform = Shift; }
    public void Reset() { Panel.Children.Clear(); Tiles.Clear(); }
    public void Add(Border b) { Panel.Children.Add(b); Tiles.Add(b); }
}

class Dust
{
    public Ellipse El = null!;
    public TranslateTransform T = new();
    public double X, Y, Angle, Turn, Speed, Phase, Pulse, Alpha;
}

public class MainWindow : Window
{
    const double AnchorX = 150;
    const string DarkImg = "1000039463.jpg";   // الثيم الأسود
    const string LightImg = "1000039464.jpg";  // الثيم الأبيض

    static readonly string Dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DS4Launcher");
    static readonly string Store = System.IO.Path.Combine(Dir, "games.json");
    static readonly string ThemeFile = System.IO.Path.Combine(Dir, "theme.txt");
    static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };
    static readonly IEasingFunction Smooth = new SineEase { EasingMode = EasingMode.EaseInOut };
    static readonly Random Rng = new();

    // ألوان مشتركة، بتتغير بنعومة مع الثيم
    static readonly SolidColorBrush Ink = new(Colors.White);
    static readonly SolidColorBrush TileBg = new(Color.FromArgb(150, 8, 24, 60));
    static readonly SolidColorBrush Veil = new(Color.FromArgb(70, 0, 0, 0));
    static readonly RadialGradientBrush Glow = MakeGlow();

    readonly List<Game> games = new();
    readonly List<Item> items = new();
    readonly Row gameRow = new(180, 240);
    readonly Row setRow = new(130, 170);
    readonly Image bgDark = new() { Stretch = Stretch.UniformToFill };
    readonly Image bgLight = new() { Stretch = Stretch.UniformToFill, Opacity = 0 };
    readonly Canvas sky = new() { IsHitTestVisible = false };
    readonly List<Dust> dust = new();
    readonly TextBlock title = Lbl(44);
    readonly TextBlock sub = Lbl(20);
    readonly TextBlock hint = Lbl(16);
    readonly TextBlock clock = Lbl(26);
    readonly Bridge bridge = new();
    readonly Stopwatch sw = Stopwatch.StartNew();
    double last;
    int focus; // 0 = صف الألعاب، 1 = صف الإعدادات
    bool dark = true;

    static TextBlock Lbl(double size) => new()
    {
        FontSize = size,
        Foreground = Ink,
        FontFamily = new FontFamily("Segoe UI Light")
    };

    static RadialGradientBrush MakeGlow()
    {
        var b = new RadialGradientBrush();
        b.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(90, 255, 255, 255), 0.4));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        return b;
    }

    static ImageSource? Res(string name)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri("pack://application:,,,/DS4Launcher;component/" + name, UriKind.Absolute);
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    public MainWindow()
    {
        Title = "DS4 Launcher";
        WindowState = WindowState.Maximized;
        WindowStyle = WindowStyle.None;
        Background = Brushes.Black;

        bgDark.Source = Res(DarkImg);
        bgLight.Source = Res(LightImg);

        items.Add(new Item(() => dark ? "Theme: Dark" : "Theme: Light", "\uE706", ToggleTheme));
        items.Add(new Item(() => "Add game folder", "\uE838", AddFolder));
        items.Add(new Item(() => "Add file / ROM", "\uE8E5", AddFile));
        items.Add(new Item(() => "Exit", "\uE7E8", Close));

        var veil = new Rectangle { Fill = Veil, IsHitTestVisible = false };

        var ui = new Grid { Margin = new Thickness(0, 24, 0, 24) };
        ui.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ui.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ui.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ui.RowDefinitions.Add(new RowDefinition());
        ui.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ui.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        clock.HorizontalAlignment = HorizontalAlignment.Right;
        clock.Margin = new Thickness(0, 0, 60, 0);

        var gamesBox = new Border { Height = 330, ClipToBounds = true, Child = gameRow.Panel };
        Grid.SetRow(gamesBox, 1);

        var titleBox = new StackPanel { Margin = new Thickness(AnchorX - 24, 0, 0, 0) };
        titleBox.Children.Add(title);
        sub.Opacity = 0.7;
        titleBox.Children.Add(sub);
        Grid.SetRow(titleBox, 2);

        var setBox = new Border { Height = 230, ClipToBounds = true, Child = setRow.Panel };
        Grid.SetRow(setBox, 4);

        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.Opacity = 0.65;
        hint.Margin = new Thickness(0, 10, 0, 0);
        Grid.SetRow(hint, 5);

        ui.Children.Add(clock);
        ui.Children.Add(gamesBox);
        ui.Children.Add(titleBox);
        ui.Children.Add(setBox);
        ui.Children.Add(hint);

        var root = new Grid();
        root.Children.Add(bgDark);
        root.Children.Add(bgLight);
        root.Children.Add(veil);
        root.Children.Add(sky);
        root.Children.Add(ui);
        Content = root;

        try { dark = !(System.IO.File.Exists(ThemeFile) && System.IO.File.ReadAllText(ThemeFile).Trim() == "light"); } catch { }

        LoadGames();
        BuildGames();
        BuildSettings();
        MakeDust();
        ApplyTheme(false);

        KeyDown += OnKey;
        Loaded += (_, _) =>
        {
            ApplyFocus(false);
            CompositionTarget.Rendering += Tick;
        };
        Closed += (_, _) => CompositionTarget.Rendering -= Tick;

        bridge.Left += () => OnPad(() => MoveH(-1));
        bridge.Right += () => OnPad(() => MoveH(1));
        bridge.Up += () => OnPad(() => MoveV(-1));
        bridge.Down += () => OnPad(() => MoveV(1));
        bridge.Select += () => OnPad(ActivateSelected);
        bridge.Back += () => OnPad(Back);
        bridge.Options += () => OnPad(RemoveSelected);
        bridge.Theme += () => OnPad(ToggleTheme);
        bridge.Start();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            clock.Text = DateTime.Now.ToString("HH:mm");
            hint.Text = bridge.Status + "   |   Arrows: move   Enter / X: open   Down: settings   Delete / Triangle: remove   Square / T: theme   Esc / Circle: back";
        };
        timer.Start();
    }

    // يتجاهل الدراع لو اللعبة هي اللي شغالة
    void OnPad(Action a) => Dispatcher.BeginInvoke(new Action(() => { if (IsActive) a(); }));

    // ---------- الثيمات ----------

    static void Tint(Animatable a, DependencyProperty p, Color c, double ms)
    {
        if (ms <= 0) { a.BeginAnimation(p, null); a.SetValue(p, c); return; }
        a.BeginAnimation(p, new ColorAnimation(c, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Smooth });
    }

    static void Fade(UIElement e, double to, double ms)
    {
        if (ms <= 0) { e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = to; return; }
        e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Smooth });
    }

    void ApplyTheme(bool animate)
    {
        double ms = animate ? 800 : 0;
        var ink = dark ? Color.FromRgb(255, 255, 255) : Color.FromRgb(16, 26, 40);
        var tile = dark ? Color.FromArgb(150, 8, 24, 60) : Color.FromArgb(175, 255, 255, 255);
        var veil = dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(45, 255, 255, 255);
        byte v = (byte)(dark ? 255 : 0); // النقط بيضا في الأسود، وسودا في الأبيض

        Tint(Ink, SolidColorBrush.ColorProperty, ink, ms);
        Tint(TileBg, SolidColorBrush.ColorProperty, tile, ms);
        Tint(Veil, SolidColorBrush.ColorProperty, veil, ms);
        Tint(Glow.GradientStops[0], GradientStop.ColorProperty, Color.FromArgb(255, v, v, v), ms);
        Tint(Glow.GradientStops[1], GradientStop.ColorProperty, Color.FromArgb(90, v, v, v), ms);
        Tint(Glow.GradientStops[2], GradientStop.ColorProperty, Color.FromArgb(0, v, v, v), ms);
        Fade(bgLight, dark ? 0 : 1, ms);
    }

    void ToggleTheme()
    {
        dark = !dark;
        try
        {
            System.IO.Directory.CreateDirectory(Dir);
            System.IO.File.WriteAllText(ThemeFile, dark ? "dark" : "light");
        }
        catch { }
        ApplyTheme(true);
        BuildSettings();
        ApplyFocus(false);
    }

    // ---------- الحركة والتحكم ----------

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left: MoveH(-1); break;
            case Key.Right: MoveH(1); break;
            case Key.Up: MoveV(-1); break;
            case Key.Down: MoveV(1); break;
            case Key.Enter: ActivateSelected(); break;
            case Key.Delete: RemoveSelected(); break;
            case Key.T: ToggleTheme(); break;
            case Key.Escape: if (focus == 1) Back(); else Close(); break;
        }
    }

    void MoveH(int d)
    {
        var r = focus == 0 ? gameRow : setRow;
        int n = Math.Max(1, r.Tiles.Count);
        int ni = Math.Clamp(r.Index + d, 0, n - 1);
        if (ni == r.Index) return;
        r.Index = ni;
        ApplyFocus();
    }

    void MoveV(int d)
    {
        int nf = Math.Clamp(focus + d, 0, 1);
        if (nf == focus) return;
        focus = nf;
        ApplyFocus();
    }

    void Back()
    {
        if (focus != 1) return;
        focus = 0;
        ApplyFocus();
    }

    void ActivateSelected()
    {
        if (focus == 1) { items[setRow.Index].Run(); return; }
        if (games.Count == 0) { AddFolder(); return; }
        Launch(games[gameRow.Index]);
    }

    void RemoveSelected()
    {
        if (focus != 0 || games.Count == 0) return;
        games.RemoveAt(gameRow.Index);
        SaveGames();
        BuildGames();
        ApplyFocus();
    }

    // ---------- الشكل والحركة ----------

    static void To(DependencyObject t, DependencyProperty p, double v, double ms)
    {
        var a = (IAnimatable)t;
        if (ms <= 0) { a.BeginAnimation(p, null); t.SetValue(p, v); return; }
        a.BeginAnimation(p, new DoubleAnimation(v, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease });
    }

    void ApplyRow(Row r, bool focused, bool animate)
    {
        double ms = animate ? 240 : 0;
        for (int i = 0; i < r.Tiles.Count; i++)
        {
            var b = r.Tiles[i];
            bool sel = focused && i == r.Index;
            double scale = sel ? 1.3 : 1.0;
            double op = focused ? (i == r.Index ? 1.0 : 0.8) : 0.4;
            var st = (ScaleTransform)b.RenderTransform;
            To(st, ScaleTransform.ScaleXProperty, scale, ms);
            To(st, ScaleTransform.ScaleYProperty, scale, ms);
            To(b, UIElement.OpacityProperty, op, ms);
            b.BorderBrush = sel ? Ink : Brushes.Transparent;
        }
        To(r.Shift, TranslateTransform.XProperty, AnchorX - r.Index * r.Step, ms);
    }

    void ApplyFocus(bool animate = true)
    {
        ApplyRow(gameRow, focus == 0, animate);
        ApplyRow(setRow, focus == 1, animate);
        if (focus == 0 && games.Count > 0)
        {
            var g = games[gameRow.Index];
            title.Text = g.Name;
            sub.Text = System.IO.Path.GetFileName(g.Path);
        }
        else if (focus == 0)
        {
            title.Text = "No games yet";
            sub.Text = "Press X or Enter to add a game folder";
        }
        else
        {
            title.Text = items[setRow.Index].Label();
            sub.Text = "Settings";
        }
    }

    static Border MakeTile(Row r, UIElement content) => new()
    {
        Width = r.Size,
        Height = r.Size,
        Margin = new Thickness(0, 0, r.Step - r.Size, 0),
        CornerRadius = new CornerRadius(10),
        Background = TileBg,
        BorderBrush = Brushes.Transparent,
        BorderThickness = new Thickness(3),
        RenderTransformOrigin = new Point(0.5, 0.5),
        RenderTransform = new ScaleTransform(1, 1),
        Opacity = 0.4,
        Child = content
    };

    static TextBlock Glyph(string g, double size) => new()
    {
        Text = g,
        FontFamily = new FontFamily("Segoe MDL2 Assets"),
        FontSize = size,
        Foreground = Ink,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    static TextBlock Big(string s) => new()
    {
        Text = s,
        FontSize = 80,
        Foreground = Ink,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    static ImageSource? GetIcon(string path)
    {
        try
        {
            using var ic = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (ic == null) return null;
            return System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        catch { return null; }
    }

    void BuildGames()
    {
        gameRow.Reset();
        if (games.Count == 0) gameRow.Add(MakeTile(gameRow, Glyph("\uE710", 60)));
        foreach (var g in games)
        {
            var icon = GetIcon(g.Path) ?? (g.Emulator != null ? GetIcon(g.Emulator) : null);
            UIElement content;
            if (icon != null)
            {
                var img = new Image { Source = icon, Width = 96, Height = 96 };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                content = img;
            }
            else content = Big(g.Name.Substring(0, 1).ToUpper());
            gameRow.Add(MakeTile(gameRow, content));
        }
        gameRow.Index = Math.Clamp(gameRow.Index, 0, Math.Max(0, gameRow.Tiles.Count - 1));
    }

    void BuildSettings()
    {
        setRow.Reset();
        foreach (var it in items)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Glyph(it.Glyph, 40));
            sp.Children.Add(new TextBlock
            {
                Text = it.Label(),
                FontSize = 14,
                Foreground = Ink,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(6, 8, 6, 0)
            });
            setRow.Add(MakeTile(setRow, sp));
        }
    }

    // ---------- النقط المتحركة ----------

    void MakeDust()
    {
        double w = SystemParameters.PrimaryScreenWidth, h = SystemParameters.PrimaryScreenHeight;
        for (int i = 0; i < 70; i++)
        {
            double size = 4 + Rng.NextDouble() * 12;
            var d = new Dust
            {
                X = Rng.NextDouble() * w,
                Y = Rng.NextDouble() * h,
                Angle = Rng.NextDouble() * Math.PI * 2,
                Speed = 10 + Rng.NextDouble() * 30,
                Phase = Rng.NextDouble() * 6.28,
                Pulse = 0.3 + Rng.NextDouble() * 0.9,
                Alpha = 0.25 + Rng.NextDouble() * 0.6
            };
            d.El = new Ellipse { Width = size, Height = size, Fill = Glow, IsHitTestVisible = false, RenderTransform = d.T };
            sky.Children.Add(d.El);
            dust.Add(d);
        }
    }

    void Tick(object? s, EventArgs e)
    {
        double t = sw.Elapsed.TotalSeconds;
        double dt = Math.Min(t - last, 0.05);
        last = t;
        double w = ActualWidth > 0 ? ActualWidth : 1920;
        double h = ActualHeight > 0 ? ActualHeight : 1080;
        foreach (var d in dust)
        {
            d.Turn += (Rng.NextDouble() - 0.5) * 2.4 * dt;
            d.Turn = Math.Clamp(d.Turn * (1 - 0.3 * dt), -0.7, 0.7);
            d.Angle += d.Turn * dt;
            double spd = d.Speed * (0.75 + 0.25 * Math.Sin(t * 0.4 + d.Phase));
            d.X += Math.Cos(d.Angle) * spd * dt;
            d.Y += Math.Sin(d.Angle) * spd * dt;
            if (d.X < -30) d.X = w + 30; else if (d.X > w + 30) d.X = -30;
            if (d.Y < -30) d.Y = h + 30; else if (d.Y > h + 30) d.Y = -30;
            d.El.Opacity = d.Alpha * (0.55 + 0.45 * Math.Sin(t * d.Pulse + d.Phase));
            d.T.X = d.X;
            d.T.Y = d.Y;
        }
    }

    // ---------- إضافة وتشغيل الألعاب ----------

    void LoadGames()
    {
        try
        {
            if (System.IO.File.Exists(Store))
                games.AddRange(JsonSerializer.Deserialize<List<Game>>(System.IO.File.ReadAllText(Store)) ?? new());
        }
        catch { }
    }

    void SaveGames()
    {
        System.IO.Directory.CreateDirectory(Dir);
        System.IO.File.WriteAllText(Store, JsonSerializer.Serialize(games));
    }

    void AddGame(Game g)
    {
        if (games.Any(x => x.Path.Equals(g.Path, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show("This game is already added.");
            return;
        }
        games.Add(g);
        SaveGames();
        focus = 0;
        gameRow.Index = games.Count - 1;
        BuildGames();
        ApplyFocus();
    }

    // بتختار فولدر اللعبة كله، والبرنامج يلاقي ملف التشغيل لوحده
    void AddFolder()
    {
        var d = new OpenFolderDialog { Title = "Pick the game folder" };
        if (d.ShowDialog() != true) return;
        var exe = FindMainExe(d.FolderName);
        if (exe == null) { MessageBox.Show("No game executable found in this folder."); return; }
        var name = System.IO.Path.GetFileName(d.FolderName.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(name)) name = System.IO.Path.GetFileNameWithoutExtension(exe);
        AddGame(new Game(name, exe, null));
    }

    void AddFile()
    {
        var d = new OpenFileDialog { Title = "Pick a game or a ROM" };
        if (d.ShowDialog() != true) return;
        string? emu = null;
        var ext = System.IO.Path.GetExtension(d.FileName).ToLower();
        if (ext is not (".exe" or ".lnk" or ".bat" or ".url"))
        {
            var e = new OpenFileDialog { Title = "Pick the emulator for this file", Filter = "Programs|*.exe" };
            if (e.ShowDialog() != true) return;
            emu = e.FileName;
        }
        AddGame(new Game(System.IO.Path.GetFileNameWithoutExtension(d.FileName), d.FileName, emu));
    }

    static string Norm(string s) => new string(s.ToLower().Where(char.IsLetterOrDigit).ToArray());

    static string? FindMainExe(string folder)
    {
        string[] badName = { "unins", "uninstall", "crash", "vc_redist", "vcredist", "dxsetup", "dotnet", "setup", "installer", "prereq", "updater", "helper", "redist", "report", "cefprocess" };
        string[] badDir = { "redist", "_commonredist", "directx", "vcredist", "__installer", "crashreport", "easyanticheat", "installer", "prerequisites", "dotnet" };

        var folderKey = Norm(System.IO.Path.GetFileName(folder.TrimEnd('\\', '/')));
        string? best = null;
        double bestScore = double.MinValue;
        var opt = new System.IO.EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 5, IgnoreInaccessible = true };

        foreach (var f in System.IO.Directory.EnumerateFiles(folder, "*.exe", opt))
        {
            var rel = System.IO.Path.GetRelativePath(folder, f).ToLower();
            var relDir = System.IO.Path.GetDirectoryName(rel) ?? "";
            var nm = System.IO.Path.GetFileNameWithoutExtension(f).ToLower();
            if (badName.Any(x => nm.Contains(x)) || badDir.Any(x => relDir.Contains(x))) continue;

            int depth = rel.Count(c => c == '\\');
            double mb = new System.IO.FileInfo(f).Length / 1048576.0;
            var key = Norm(nm);
            double score = Math.Min(mb, 500) - depth * 100;
            if (folderKey.Length > 2 && key.Length > 2 && (key.Contains(folderKey) || folderKey.Contains(key))) score += 1000;
            if (score > bestScore) { bestScore = score; best = f; }
        }
        return best;
    }

    void Launch(Game g)
    {
        try
        {
            var file = g.Emulator ?? g.Path;
            var p = Process.Start(new ProcessStartInfo
            {
                FileName = file,
                Arguments = g.Emulator != null ? $"{(char)34}{g.Path}{(char)34}" : "",
                WorkingDirectory = System.IO.Path.GetDirectoryName(file) ?? "",
                UseShellExecute = true
            });
            if (p == null) return;
            WindowState = WindowState.Minimized;
            var started = DateTime.Now;
            try
            {
                p.EnableRaisingEvents = true;
                p.Exited += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if ((DateTime.Now - started).TotalSeconds > 15)
                    {
                        WindowState = WindowState.Maximized;
                        Activate();
                    }
                }));
            }
            catch { }
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "Could not start");
        }
    }
}

// ---------- قراءة الدراع وتحويله لدراع إكس بوكس ----------

public class Bridge
{
    public event Action? Left, Right, Up, Down, Select, Back, Options, Theme;
    public string Status { get; private set; } = "Starting...";

    public void Start() => new Thread(Run) { IsBackground = true }.Start();

    static short Ax(byte v) => (short)Math.Clamp((v - 128) * 257, -32768, 32767);
    static short AxY(byte v) => (short)Math.Clamp(-(v - 128) * 257, -32768, 32767);

    void Fire(int k)
    {
        switch (k)
        {
            case 0: Left?.Invoke(); break;
            case 1: Right?.Invoke(); break;
            case 2: Up?.Invoke(); break;
            case 3: Down?.Invoke(); break;
        }
    }

    void Run()
    {
        try
        {
            using var client = new ViGEmClient();
            var pad = client.CreateXbox360Controller();
            pad.Connect();

            var was = new bool[4];
            var due = new long[4];
            var btnWas = new bool[4]; // إكس، دايرة، مثلث، مربع

            while (true)
            {
                var dev = DeviceList.Local.GetHidDevices(0x054C)
                    .FirstOrDefault(d => d.ProductID == 0x05C4 || d.ProductID == 0x09CC);
                if (dev == null) { Status = "Connect a DS4 controller"; Thread.Sleep(2000); continue; }

                try
                {
                    using var s = dev.Open();
                    var buf = new byte[dev.GetMaxInputReportLength()];
                    Status = "DS4 connected as an Xbox 360 pad";

                    while (true)
                    {
                        s.Read(buf);
                        int o = buf[0] == 0x01 ? 1 : buf[0] == 0x11 ? 3 : -1;
                        if (o < 0) continue;

                        pad.SetAxisValue(Xbox360Axis.LeftThumbX, Ax(buf[o]));
                        pad.SetAxisValue(Xbox360Axis.LeftThumbY, AxY(buf[o + 1]));
                        pad.SetAxisValue(Xbox360Axis.RightThumbX, Ax(buf[o + 2]));
                        pad.SetAxisValue(Xbox360Axis.RightThumbY, AxY(buf[o + 3]));

                        byte b1 = buf[o + 4], b2 = buf[o + 5], b3 = buf[o + 6];
                        int hat = b1 & 0x0F;

                        pad.SetButtonState(Xbox360Button.X, (b1 & 0x10) != 0);
                        pad.SetButtonState(Xbox360Button.A, (b1 & 0x20) != 0);
                        pad.SetButtonState(Xbox360Button.B, (b1 & 0x40) != 0);
                        pad.SetButtonState(Xbox360Button.Y, (b1 & 0x80) != 0);

                        pad.SetButtonState(Xbox360Button.Up, hat == 7 || hat == 0 || hat == 1);
                        pad.SetButtonState(Xbox360Button.Right, hat >= 1 && hat <= 3);
                        pad.SetButtonState(Xbox360Button.Down, hat >= 3 && hat <= 5);
                        pad.SetButtonState(Xbox360Button.Left, hat >= 5 && hat <= 7);

                        pad.SetButtonState(Xbox360Button.LeftShoulder, (b2 & 0x01) != 0);
                        pad.SetButtonState(Xbox360Button.RightShoulder, (b2 & 0x02) != 0);
                        pad.SetButtonState(Xbox360Button.Back, (b2 & 0x10) != 0);
                        pad.SetButtonState(Xbox360Button.Start, (b2 & 0x20) != 0);
                        pad.SetButtonState(Xbox360Button.LeftThumb, (b2 & 0x40) != 0);
                        pad.SetButtonState(Xbox360Button.RightThumb, (b2 & 0x80) != 0);
                        pad.SetButtonState(Xbox360Button.Guide, (b3 & 0x01) != 0);

                        pad.SetSliderValue(Xbox360Slider.LeftTrigger, buf[o + 7]);
                        pad.SetSliderValue(Xbox360Slider.RightTrigger, buf[o + 8]);

                        // اتجاهات القائمة (دباد أو عصا الشمال) مع تكرار لو ماسكها
                        bool[] now =
                        {
                            (hat >= 5 && hat <= 7) || buf[o] < 60,
                            (hat >= 1 && hat <= 3) || buf[o] > 195,
                            hat == 7 || hat == 0 || hat == 1 || buf[o + 1] < 60,
                            (hat >= 3 && hat <= 5) || buf[o + 1] > 195
                        };
                        long t = Environment.TickCount64;
                        for (int k = 0; k < 4; k++)
                        {
                            if (now[k])
                            {
                                if (!was[k]) { Fire(k); due[k] = t + 350; }
                                else if (t >= due[k]) { Fire(k); due[k] = t + 110; }
                            }
                            was[k] = now[k];
                        }

                        bool cross = (b1 & 0x20) != 0, circle = (b1 & 0x40) != 0, tri = (b1 & 0x80) != 0, square = (b1 & 0x10) != 0;
                        if (cross && !btnWas[0]) Select?.Invoke();
                        if (circle && !btnWas[1]) Back?.Invoke();
                        if (tri && !btnWas[2]) Options?.Invoke();
                        if (square && !btnWas[3]) Theme?.Invoke();
                        btnWas[0] = cross; btnWas[1] = circle; btnWas[2] = tri; btnWas[3] = square;
                    }
                }
                catch
                {
                    Status = "Controller lost, retrying";
                    Thread.Sleep(1000);
                }
            }
        }
        catch
        {
            Status = "ViGEmBus driver problem";
        }
    }
}
