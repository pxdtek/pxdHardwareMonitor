using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using pxdHardwareMonitor.Core;

namespace pxdHardwareMonitor.Views;

/// <summary>
/// The whole app: banners (PawnIO missing, no admin), the overview cards, the "is it slowing down?" verdict, every
/// sensor grouped per component with min / max / average, and the selected sensor's 10-minute graph with its alarm
/// thresholds. Built in code, pxd neon theme. Reads once a second.
/// </summary>
public sealed class MainWindow : Window
{
    public const string PawnIoUrl = "https://pawnio.eu/";

    internal static IBrush Brush(string c) => new SolidColorBrush(Color.Parse(c));
    internal static readonly IBrush Muted = Brush("#8A92A6");
    internal static readonly IBrush Good = Brush("#19F58C");
    internal static readonly IBrush Warn = Brush("#F5B14C");
    internal static readonly IBrush Bad = Brush("#F2666A");
    internal static readonly IBrush Info = Brush("#00C8FF");
    internal static readonly IBrush TextB = Brush("#E8EAF0");
    internal static readonly FontFamily Mono = new("Cascadia Mono, Consolas, monospace");

    private readonly Settings _settings;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private SensorHub? _hub;
    private bool _reading;

    private readonly Border _driverBanner = Notice();
    private readonly TextBlock _driverText = NoticeText();
    private readonly Border _adminBanner = Notice();
    private readonly TextBlock _adminText = NoticeText();

    private readonly Card _cpuTemp = new("CPU TEMPERATURE");
    private readonly Card _gpuTemp = new("GPU TEMPERATURE");
    private readonly Card _fan = new("FAN");
    private readonly Card _clock = new("CPU CLOCK VS RATED", bar: true);
    private readonly Card _throttle = new("THROTTLING");

    private readonly Ellipse _verdictDot = new() { Width = 12, Height = 12, Fill = Muted, Classes = { "pulse" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _headline = new() { FontSize = 17, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, Text = "Reading sensors…" };
    private readonly ChipPanel _cpuPanel = new("CPU");
    private readonly ChipPanel _gpuPanel = new("GRAPHICS CARD");

    private readonly TextBox _filter = new() { PlaceholderText = "Filter sensors…", MinHeight = 34, Padding = new Thickness(10, 6) };
    private readonly StackPanel _rows = new() { Spacing = 0 };
    private readonly Dictionary<string, Row> _rowMap = [];
    private readonly List<(Control Header, List<Row> Rows)> _groups = [];

    private readonly TextBlock _selTitle = new() { FontSize = 15, FontWeight = FontWeight.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _selComponent = new() { Classes = { "muted" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _selValue = new() { FontSize = 30, FontWeight = FontWeight.Bold };
    private readonly TextBlock _selStats = new() { Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly Graph _graph = new() { Height = 190, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBox _warnBox = new() { Width = 90, MinHeight = 32, Padding = new Thickness(8, 5) };
    private readonly TextBox _badBox = new() { Width = 90, MinHeight = 32, Padding = new Thickness(8, 5) };
    private readonly CheckBox _lowerBox = new() { Content = "Lower is worse" };
    private readonly TextBlock _thresholdNote = new() { Classes = { "muted" }, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    private string? _selected;

    private readonly TextBlock _status = new() { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ToggleSwitch _log = new() { OnContent = "Log to CSV", OffContent = "Log to CSV", VerticalAlignment = VerticalAlignment.Center };
    private bool _loading = true;

    public bool SelfTestMode { get; set; }
    public SensorHub? Hub => _hub;
    public string? Selected => _selected;
    public bool DriverBannerVisible => _driverBanner.IsVisible;
    public bool AdminBannerVisible => _adminBanner.IsVisible;
    public string HeadlineText => _headline.Text ?? "";
    public string ThrottleCardText => _throttle.Value.Text ?? "";
    public int RowCount => _rowMap.Count;
    public IBrush? RowValueBrush(string id) => _rowMap.TryGetValue(id, out var r) ? r.Value.Foreground : null;
    public string? RowValueText(string id) => _rowMap.TryGetValue(id, out var r) ? r.Value.Text : null;

    /// <summary>The real app: opens LibreHardwareMonitor in the background once the window is up.</summary>
    public MainWindow() : this(null)
    {
    }

    /// <param name="hub">A ready sensor hub (self-test, screenshots); null reads this PC.</param>
    public MainWindow(SensorHub? hub)
    {
        _settings = Settings.Load();
        Title = "pxd Hardware Monitor";
        Icon = BrandIcon.Window();
        Width = 1280;
        Height = 900;
        MinWidth = 1080;
        MinHeight = 700;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"), Margin = new Thickness(20, 14, 20, 10) };
        root.Children.Add(BuildDriverBanner());
        var admin = BuildAdminBanner();
        Grid.SetRow(admin, 1);
        root.Children.Add(admin);
        var cards = BuildCards();
        Grid.SetRow(cards, 2);
        root.Children.Add(cards);
        var verdict = BuildVerdict();
        Grid.SetRow(verdict, 3);
        root.Children.Add(verdict);
        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("11*,9*"), Margin = new Thickness(0, 12, 0, 0) };
        main.Children.Add(BuildList());
        var detail = BuildDetail();
        Grid.SetColumn(detail, 1);
        main.Children.Add(detail);
        Grid.SetRow(main, 4);
        root.Children.Add(main);
        var bar = BuildStatus();
        Grid.SetRow(bar, 5);
        root.Children.Add(bar);

        Content = pxdStandard.pxdChrome.Wrap(this, root, Title, BrandIcon.Render(36));
        _timer.Tick += async (_, _) => await TickAsync();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control)) _filter.Focus();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _hub?.Dispose();
        };

        if (hub is not null)
        {
            Attach(hub);
        }
        else
        {
            _status.Text = "Opening the sensors…";
            Opened += async (_, _) =>
            {
                try
                {
                    var src = await Task.Run(() => new LhmSource());
                    Attach(new SensorHub(src));
                    await TickAsync();
                    _timer.Start();
                }
                catch (Exception ex)
                {
                    _status.Text = "Couldn't open the sensors: " + ex.Message;
                }
            };
        }
    }

    // ---------- Building ----------

    private static Border Notice() => new() { Classes = { "notice" }, IsVisible = false, Margin = new Thickness(0, 0, 0, 10) };

    private static TextBlock NoticeText() => new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private Control BuildDriverBanner()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        g.Children.Add(new TextBlock { Text = "⚠", FontSize = 18, Foreground = Warn, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_driverText, 1);
        g.Children.Add(_driverText);
        var get = new Button { Content = "Get PawnIO (pawnio.eu)", Classes = { "primary" }, MinHeight = 30, Padding = new Thickness(14, 3), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(get, "Opens the official PawnIO page in your browser. Install it from there, then restart this app. Nothing is installed by this app.");
        get.Click += (_, _) => OpenUrl(PawnIoUrl);
        Grid.SetColumn(get, 2);
        g.Children.Add(get);
        _driverBanner.Child = g;
        return _driverBanner;
    }

    /// <summary>Windows won't let a Store app restart itself as administrator, but the person can start it that way.</summary>
    private const string StoreAdminTip = "To read CPU, motherboard and drive-health sensors, right-click pxd Hardware Monitor in Start and choose Run as administrator.";

    private Control BuildAdminBanner()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        g.Children.Add(new TextBlock { Text = "⚠", FontSize = 18, Foreground = Warn, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_adminText, 1);
        g.Children.Add(_adminText);
        var restart = new Button { Content = "Restart as administrator", Classes = { "primary" }, MinHeight = 30, Padding = new Thickness(14, 3), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        restart.Click += (_, _) =>
        {
            if (SelfTestMode) return;
            SingleInstance.Release();
            if (Elevation.RestartElevated(["--elevated"]) is null) Close();
            else SingleInstance.Claim(SingleInstance.Name(Program.AppId), []);
        };
        restart.IsVisible = !pxdStandard.pxdStore.IsPackaged;
        Grid.SetColumn(restart, 2);
        g.Children.Add(restart);
        _adminBanner.Child = g;
        return _adminBanner;
    }

    private Control BuildCards()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*") };
        var i = 0;
        foreach (var c in new[] { _cpuTemp, _gpuTemp, _fan, _clock, _throttle })
        {
            c.Root.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == 4 ? 0 : 6, 0);
            Grid.SetColumn(c.Root, i++);
            g.Children.Add(c.Root);
        }

        return g;
    }

    private Control BuildVerdict()
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        head.Children.Add(_verdictDot);
        head.Children.Add(_headline);
        var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Margin = new Thickness(0, 10, 0, 0) };
        cols.Children.Add(_cpuPanel.Root);
        _gpuPanel.Root.Margin = new Thickness(18, 0, 0, 0);
        Grid.SetColumn(_gpuPanel.Root, 1);
        cols.Children.Add(_gpuPanel.Root);
        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(cols);
        return new Border { Classes = { "card" }, Padding = new Thickness(18, 14), Margin = new Thickness(0, 12, 0, 0), Child = stack };
    }

    private Control BuildList()
    {
        var dock = new DockPanel();
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(new TextBlock { Text = "SENSORS", Classes = { "label" }, VerticalAlignment = VerticalAlignment.Center });
        _filter.Width = 230;
        _filter.TextChanged += (_, _) => ApplyFilter();
        Grid.SetColumn(_filter, 1);
        top.Children.Add(_filter);
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);

        var header = Row.Columns();
        foreach (var (text, col) in new[] { ("Sensor", 0), ("Now", 1), ("Min", 2), ("Max", 3), ("Average", 4) })
        {
            var t = new TextBlock { Text = text, Classes = { "label" }, HorizontalAlignment = col == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right };
            Grid.SetColumn(t, col);
            header.Children.Add(t);
        }

        header.Margin = new Thickness(12, 0, 22, 6);
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(new ScrollViewer { Content = _rows, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 10, 0) });
        return new Border { Classes = { "card" }, Padding = new Thickness(14, 12), Child = dock };
    }

    private Control BuildDetail()
    {
        var s = new StackPanel { Spacing = 2 };
        s.Children.Add(new TextBlock { Text = "SELECTED SENSOR · LAST 10 MINUTES", Classes = { "label" }, Margin = new Thickness(0, 0, 0, 6) });
        s.Children.Add(_selTitle);
        s.Children.Add(_selComponent);
        s.Children.Add(_selValue);
        s.Children.Add(_selStats);
        s.Children.Add(_graph);

        s.Children.Add(new TextBlock { Text = "ALARM THRESHOLDS", Classes = { "label" }, Margin = new Thickness(0, 16, 0, 6) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = "Warn at", VerticalAlignment = VerticalAlignment.Center, Foreground = Warn });
        row.Children.Add(_warnBox);
        row.Children.Add(new TextBlock { Text = "Bad at", VerticalAlignment = VerticalAlignment.Center, Foreground = Bad, Margin = new Thickness(6, 0, 0, 0) });
        row.Children.Add(_badBox);
        _lowerBox.Margin = new Thickness(6, 0, 0, 0);
        row.Children.Add(_lowerBox);
        s.Children.Add(row);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        var save = new Button { Content = "Save", Classes = { "primary" }, MinHeight = 32, Padding = new Thickness(16, 4) };
        save.Click += (_, _) => SaveThreshold();
        var reset = new Button { Content = "Use default", MinHeight = 32, Padding = new Thickness(14, 4) };
        reset.Click += (_, _) => DefaultThreshold();
        buttons.Children.Add(save);
        buttons.Children.Add(reset);
        s.Children.Add(buttons);
        _thresholdNote.Margin = new Thickness(0, 6, 0, 0);
        s.Children.Add(_thresholdNote);
        return new Border { Classes = { "card" }, Padding = new Thickness(18, 14), Margin = new Thickness(12, 0, 0, 0), Child = new ScrollViewer { Content = s, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } };
    }

    private Control BuildStatus()
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto,Auto"), Margin = new Thickness(0, 10, 0, 0) };
        g.Children.Add(_status);
        _log.IsCheckedChanged += (_, _) => SetLogging(_log.IsChecked == true);
        ToolTip.SetTip(_log, "Writes every reading (one row a second) to a CSV file you can open in a spreadsheet.");
        Grid.SetColumn(_log, 1);
        g.Children.Add(_log);
        var open = new Button { Content = "Open log folder", Classes = { "ghost" }, MinHeight = 30, Padding = new Thickness(12, 3), Margin = new Thickness(8, 0, 0, 0) };
        open.Click += (_, _) =>
        {
            if (SelfTestMode) return;
            Directory.CreateDirectory(_settings.Logs);
            OpenUrl(_settings.Logs);
        };
        Grid.SetColumn(open, 2);
        g.Children.Add(open);
        var reset = new Button { Content = "Reset min / max", MinHeight = 30, Padding = new Thickness(12, 3), Margin = new Thickness(8, 0, 0, 0) };
        ToolTip.SetTip(reset, "Starts min, max, average and the throttling times again from now. The graphs keep their history.");
        reset.Click += (_, _) =>
        {
            _hub?.ResetStats();
            Refresh();
        };
        Grid.SetColumn(reset, 3);
        g.Children.Add(reset);
        var feedback = new Button { Content = "Send feedback", Classes = { "ghost" }, MinHeight = 30, Padding = new Thickness(12, 3), Margin = new Thickness(8, 0, 0, 0) };
        ToolTip.SetTip(feedback, "Report a problem, ask a question or suggest an idea. You get a ticket to follow.");
        feedback.Click += (_, _) => Feedback.Show(this);
        Grid.SetColumn(feedback, 4);
        g.Children.Add(feedback);
        var donate = new Button { Name = "DonateButton", Content = pxdStandard.pxdStore.DonateLabel, Classes = { "ghost" }, MinHeight = 30, Padding = new Thickness(12, 3), Margin = new Thickness(8, 0, 0, 0) };
        ToolTip.SetTip(donate, pxdStandard.pxdStore.DonateNote);
        donate.Click += (_, _) =>
        {
            if (!SelfTestMode && !pxdStandard.pxdStore.Donate()) _status.Text = "Couldn't open a browser. The page is " + pxdStandard.pxdStore.DonateUrl;
        };
        Grid.SetColumn(donate, 5);
        g.Children.Add(donate);
        return g;
    }

    private void OpenUrl(string target)
    {
        if (SelfTestMode) return;
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch
        {
            _status.Text = "Couldn't open " + target;
        }
    }

    // ---------- Sensors ----------

    /// <summary>Shows a sensor hub: banners for what's missing, a row per sensor.</summary>
    public void Attach(SensorHub hub)
    {
        _hub = hub;
        _loading = false;
        var h = hub.Source.Health;
        if (!h.PawnIoInstalled)
        {
            _driverText.Text = "The PawnIO driver isn't installed, so CPU temperatures, clocks and power and the motherboard's fans, temperatures and voltages can't be read. "
                               + "Graphics card, drive, memory and battery readings still work. PawnIO is a small signed driver that this app (and LibreHardwareMonitor) uses to read those chips.";
            _driverBanner.IsVisible = true;
        }

        if (!h.Elevated)
        {
            _adminText.Text = (Program.LimitedReason ?? "Running without administrator rights.")
                              + (h.PawnIoInstalled ? " PawnIO is installed, but it only opens for administrators." : "")
                              + (pxdStandard.pxdStore.IsPackaged ? " " + StoreAdminTip : "");
            _adminBanner.IsVisible = true;
        }

        BuildRows();
        var pick = _settings.Selected is { } s && _rowMap.ContainsKey(s) ? s : hub.Roles.CpuTemp ?? hub.Roles.GpuTemp ?? hub.Sensors.FirstOrDefault()?.Id;
        if (pick is not null) Select(pick);
        if (_settings.LogCsv && !SelfTestMode) _log.IsChecked = true;
        Refresh();
    }

    private void BuildRows()
    {
        _rows.Children.Clear();
        _rowMap.Clear();
        _groups.Clear();
        if (_hub is null) return;
        var first = true;
        foreach (var comp in _hub.Sensors.GroupBy(s => (s.ComponentKind, s.Component)).OrderBy(g => g.Key.ComponentKind))
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(4, first ? 2 : 16, 0, 4) };
            first = false;
            head.Children.Add(new Border { Classes = { "pill", "info" }, Child = new TextBlock { Text = Units.ComponentName(comp.Key.ComponentKind).ToUpperInvariant() } });
            head.Children.Add(new TextBlock { Text = comp.Key.Component, FontWeight = FontWeight.SemiBold, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center });
            _rows.Children.Add(head);
            var members = new List<Row>();
            foreach (var kind in comp.GroupBy(s => s.Kind).OrderBy(k => k.Key))
            {
                var sub = new TextBlock { Text = Units.KindName(kind.Key).ToUpperInvariant(), Classes = { "label" }, FontSize = 10, Margin = new Thickness(12, 6, 0, 2) };
                _rows.Children.Add(sub);
                var kindRows = new List<Row>();
                foreach (var s in kind)
                {
                    var r = new Row(s);
                    r.Root.PointerPressed += (_, e) =>
                    {
                        if (e.GetCurrentPoint(r.Root).Properties.IsLeftButtonPressed) Select(s.Id);
                    };
                    _rowMap[s.Id] = r;
                    _rows.Children.Add(r.Root);
                    kindRows.Add(r);
                    members.Add(r);
                }

                _groups.Add((sub, kindRows));
            }

            _groups.Add((head, members));
        }
    }

    private void ApplyFilter()
    {
        var f = _filter.Text?.Trim() ?? "";
        foreach (var r in _rowMap.Values)
            r.Root.IsVisible = f.Length == 0 || r.Info.Label.Contains(f, StringComparison.OrdinalIgnoreCase) || Units.KindName(r.Info.Kind).Contains(f, StringComparison.OrdinalIgnoreCase);
        foreach (var (header, rows) in _groups)
            header.IsVisible = rows.Any(r => r.Root.IsVisible);
    }

    public void Select(string id)
    {
        if (_selected is { } old && _rowMap.TryGetValue(old, out var o)) o.Selected = false;
        _selected = id;
        if (_rowMap.TryGetValue(id, out var r)) r.Selected = true;
        if (_settings.Selected != id)
        {
            _settings.Selected = id;
            if (!SelfTestMode) _settings.Save();
        }

        LoadThresholdEditor();
        RefreshDetail();
    }

    private SensorInfo? SelectedInfo => _selected is { } id && _rowMap.TryGetValue(id, out var r) ? r.Info : null;

    private Threshold ThresholdOf(SensorInfo s) => Thresholds.For(s, _hub?.Last?.Facts, _settings);

    private void LoadThresholdEditor()
    {
        if (SelectedInfo is not { } s) return;
        var t = ThresholdOf(s);
        _warnBox.Text = t.Warn?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        _badBox.Text = t.Bad?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
        _lowerBox.IsChecked = t.LowerIsWorse;
        var custom = _settings.Thresholds.ContainsKey(s.Id);
        _thresholdNote.Text = (custom ? "Your own thresholds." : t.IsEmpty ? "No thresholds for this sensor. Type values to colour it." : "Built-in thresholds.")
                              + $" In {(s.Unit.Length > 0 ? s.Unit : "its own unit")}; leave a box empty to skip it.";
    }

    private static double? Parse(string? text)
    {
        var t = (text ?? "").Trim().Replace(',', '.');
        return t.Length > 0 && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    public void SaveThreshold()
    {
        if (SelectedInfo is not { } s) return;
        _settings.Thresholds[s.Id] = new SavedThreshold { Warn = Parse(_warnBox.Text), Bad = Parse(_badBox.Text), LowerIsWorse = _lowerBox.IsChecked == true };
        _settings.Save();
        LoadThresholdEditor();
        Refresh();
    }

    public void SetThresholdText(string warn, string bad, bool lowerIsWorse)
    {
        _warnBox.Text = warn;
        _badBox.Text = bad;
        _lowerBox.IsChecked = lowerIsWorse;
    }

    public void DefaultThreshold()
    {
        if (SelectedInfo is not { } s) return;
        _settings.Thresholds.Remove(s.Id);
        _settings.Save();
        LoadThresholdEditor();
        Refresh();
    }

    public void SetLogging(bool on)
    {
        if (_hub is null) return;
        if (on)
        {
            try
            {
                var path = _hub.StartLog(_settings.Logs);
                _status.Text = "Logging to " + System.IO.Path.GetFileName(path);
            }
            catch (Exception ex)
            {
                _status.Text = "Couldn't start the log: " + ex.Message;
                _log.IsChecked = false;
                return;
            }
        }
        else
        {
            _hub.StopLog();
        }

        if (_log.IsChecked != on) _log.IsChecked = on;
        if (_settings.LogCsv != on)
        {
            _settings.LogCsv = on;
            _settings.Save();
        }
    }

    // ---------- Reading ----------

    /// <summary>One read (on a worker thread) and a refresh of everything shown.</summary>
    public async Task TickAsync()
    {
        if (_hub is null || _reading) return;
        _reading = true;
        try
        {
            var hub = _hub;
            await Task.Run(() => hub.Tick());
            Refresh();
        }
        catch (Exception ex)
        {
            _status.Text = "Read failed: " + ex.Message;
        }
        finally
        {
            _reading = false;
        }
    }

    private static IBrush LevelBrush(Level l, IBrush normal) => l switch
    {
        Level.Warn => Warn,
        Level.Bad => Bad,
        _ => normal,
    };

    public void Refresh()
    {
        if (_hub is not { Last: { } snap } hub)
        {
            if (!_loading) _status.Text = "Waiting for the first reading…";
            return;
        }

        var r = hub.Roles;
        var f = snap.Facts;
        var report = hub.Report;
        Level LevelOf(string? id) => id is not null && hub.Sensors.FirstOrDefault(s => s.Id == id) is { } info ? ThresholdOf(info).Of(snap[id]) : Level.None;

        // Cards.
        var tj = ThrottleDetector.TjMaxOf(f);
        _cpuTemp.Set(snap[r.CpuTemp] is { } ct ? $"{ct:0} °C" : "—", LevelBrush(LevelOf(r.CpuTemp), TextB),
            snap[r.CpuTemp] is not null ? $"max {Stat(r.CpuTemp, st => st.Max, "°C")} · limit {tj:0} °C" : "needs PawnIO + administrator");
        _gpuTemp.Set(snap[r.GpuTemp] is { } gt ? $"{gt:0} °C" : "—", LevelBrush(LevelOf(r.GpuTemp), TextB),
            snap[r.GpuHotSpot] is { } hs ? $"hot spot {hs:0} °C · max {Stat(r.GpuTemp, st => st.Max, "°C")}" : f.GpuName ?? "no graphics card sensor");
        _fan.Set(snap[r.Fan] is { } fan ? $"{fan:N0}" : "—", TextB, snap[r.Fan] is not null ? $"RPM · {r.FanLabel}" : "no fan sensor");
        var clock = r.CpuClockNow(snap);
        if (clock is { } c && f.CpuBaseMhz is { } b && b > 0)
            _clock.Set($"{c / 1000:0.00} GHz", c < 0.8 * b && snap[r.CpuLoad] >= 50 ? Warn : TextB, $"rated {b / 1000:0.0#} GHz · {c / b * 100:0} %", Math.Min(1, c / (b * 1.3)));
        else
            _clock.Set(clock is { } c2 ? $"{c2 / 1000:0.00} GHz" : "—", TextB, f.CpuBaseMhz is { } b2 ? $"rated {b2 / 1000:0.0#} GHz" : "rated clock unknown", 0);
        if (report.Slowing)
            _throttle.Set("YES", Bad, string.Join(" · ", new[] { report.Cpu.Slowing ? "CPU: " + report.Cpu.CauseText : null, report.Gpu.Slowing ? "GPU: " + report.Gpu.CauseText : null }.Where(x => x is not null)));
        else if (!report.Cpu.Known && !report.Gpu.Known)
            _throttle.Set("?", Muted, "not enough sensors");
        else
            _throttle.Set("NO", Good, (report.Cpu.Known ? "CPU ok" : "CPU: can't tell") + " · " + (report.Gpu.Known ? "GPU ok" : report.Gpu.Present ? "GPU: can't tell" : "no GPU"));

        // Verdict.
        _headline.Text = report.Headline;
        _verdictDot.Fill = report.Slowing ? Bad : (report.Cpu.Known || report.Gpu.Known) ? Good : Muted;
        _cpuPanel.Set(report.Cpu, f.CpuName);
        _gpuPanel.Set(report.Gpu, f.GpuName);

        // Rows.
        foreach (var (id, row) in _rowMap)
        {
            var st = hub.Stats(id);
            var lvl = ThresholdOf(row.Info).Of(snap[id]);
            row.Update(snap[id], st, LevelBrush(lvl, TextB));
        }

        RefreshDetail();
        if (hub.Log is { } log) _status.Text = $"{hub.Sensors.Count} sensors, read every second · logging to {System.IO.Path.GetFileName(log.Path)} ({log.Rows:N0} rows) · {hub.Source.Description}";
        else _status.Text = $"{hub.Sensors.Count} sensors, read every second · {hub.Source.Description}";
    }

    private string Stat(string? id, Func<SensorStats, double?> pick, string unit) =>
        id is not null && _hub?.Stats(id) is { } st && pick(st) is { } v ? (unit == "°C" ? $"{v:0} °C" : Units.Format(v, unit)) : "—";

    private void RefreshDetail()
    {
        if (SelectedInfo is not { } s || _hub is null) return;
        _selTitle.Text = s.Name;
        _selComponent.Text = $"{Units.ComponentName(s.ComponentKind)} · {s.Component}";
        var st = _hub.Stats(s.Id);
        var t = ThresholdOf(s);
        var v = _hub.Last?[s.Id];
        var lvl = t.Of(v);
        _selValue.Text = v is { } x ? Units.Format(x, s.Unit) : "—";
        _selValue.Foreground = LevelBrush(lvl, Good);
        _selStats.Text = st is { Count: > 0 }
            ? $"Min {Units.Format(st.Min!.Value, s.Unit)}   ·   Max {Units.Format(st.Max!.Value, s.Unit)}   ·   Average {Units.Format(st.Average!.Value, s.Unit)}   ·   {st.Count:N0} readings"
            : "No readings yet.";
        var line = lvl switch { Level.Bad => Color.Parse("#F2666A"), Level.Warn => Color.Parse("#F5B14C"), _ => Color.Parse("#19F58C") };
        _graph.Set(st?.History() ?? [], s.Unit, t, line);
    }

    // ---------- Pieces ----------

    private sealed class Card
    {
        public readonly Border Root;
        public readonly TextBlock Value = new() { FontSize = 26, FontWeight = FontWeight.Bold, Text = "—" };
        private readonly TextBlock _sub = new() { Classes = { "muted" }, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Text = " " };
        private readonly ProgressBar? _bar;

        public Card(string label, bool bar = false)
        {
            var s = new StackPanel { Spacing = 3 };
            s.Children.Add(new TextBlock { Text = label, Classes = { "label" }, FontSize = 10.5 });
            s.Children.Add(Value);
            s.Children.Add(_sub);
            if (bar)
            {
                _bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = 0, Margin = new Thickness(0, 4, 0, 0) };
                s.Children.Add(_bar);
            }

            Root = new Border { Classes = { "card" }, Padding = new Thickness(16, 12), Child = s };
        }

        public void Set(string value, IBrush brush, string sub, double bar = 0)
        {
            Value.Text = value;
            Value.Foreground = brush;
            _sub.Text = sub;
            if (_bar is not null) _bar.Value = bar;
        }
    }

    private sealed class ChipPanel
    {
        public readonly StackPanel Root = new() { Spacing = 3 };
        private readonly TextBlock _title = new() { Classes = { "label" }, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _summary = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, FontSize = 13.5 };
        private readonly TextBlock _details = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 18 };
        private readonly string _label;

        public ChipPanel(string label)
        {
            _label = label;
            Root.Children.Add(_title);
            Root.Children.Add(_summary);
            Root.Children.Add(_details);
        }

        public void Set(ChipVerdict v, string? name)
        {
            _title.Text = _label + (name is { Length: > 0 } ? " · " + name.ToUpperInvariant() : "");
            _summary.Text = v.Summary;
            _summary.Foreground = v.Slowing ? (v.Now.HasFlag(Slowdown.Thermal) ? Bad : Warn) : v.Known ? Good : Muted;
            _details.Text = string.Join("\n", v.Details.Select(d => "•  " + d));
        }
    }

    private sealed class Row
    {
        public readonly SensorInfo Info;
        public readonly Border Root;
        public readonly TextBlock Value = new() { HorizontalAlignment = HorizontalAlignment.Right, FontWeight = FontWeight.SemiBold, FontFamily = Mono, FontSize = 12.5 };
        private readonly TextBlock _min = Cell(), _max = Cell(), _avg = Cell();
        private bool _selected;

        private static TextBlock Cell() => new() { HorizontalAlignment = HorizontalAlignment.Right, Foreground = Muted, FontFamily = Mono, FontSize = 12 };

        public static Grid Columns() => new() { ColumnDefinitions = new ColumnDefinitions("*,108,92,92,92") };

        public Row(SensorInfo info)
        {
            Info = info;
            var g = Columns();
            g.Children.Add(new TextBlock { Text = info.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
            var i = 1;
            foreach (var t in new[] { Value, _min, _max, _avg })
            {
                t.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(t, i++);
                g.Children.Add(t);
            }

            Root = new Border { Padding = new Thickness(12, 4, 8, 4), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Child = g, Cursor = new Cursor(StandardCursorType.Hand) };
            Root.PointerEntered += (_, _) => { if (!_selected) Root.Background = Brush("#1A2030"); };
            Root.PointerExited += (_, _) => { if (!_selected) Root.Background = Brushes.Transparent; };
        }

        public bool Selected
        {
            get => _selected;
            set
            {
                _selected = value;
                Root.Background = value ? Brush("#16352A") : Brushes.Transparent;
            }
        }

        public void Update(double? now, SensorStats? st, IBrush brush)
        {
            Value.Text = now is { } v ? Units.Format(v, Info.Unit) : "—";
            Value.Foreground = brush;
            _min.Text = st?.Min is { } mn ? Units.Format(mn, Info.Unit) : "";
            _max.Text = st?.Max is { } mx ? Units.Format(mx, Info.Unit) : "";
            _avg.Text = st?.Average is { } av ? Units.Format(av, Info.Unit) : "";
        }
    }
}
