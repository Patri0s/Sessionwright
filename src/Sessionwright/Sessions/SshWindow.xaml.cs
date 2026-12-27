using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Sessionwright;

/// <summary>
/// An SSH session in a window of its own: Windows' ssh.exe run in a pseudoconsole, shown by xterm.js in a web view. The
/// protocol, the keys, ~/.ssh/config and the checking of host keys are all OpenSSH's; this window is its screen and
/// keyboard, and answers what it asks through <see cref="SshAskPass"/> (the saved password, a new host key's OK).
/// Opened and kept by <see cref="SessionManager"/> (its Terminals).
/// </summary>
public partial class SshWindow : FluentWindow, IConnecting
{
    readonly string _pipe = $"Sessionwright-askpass-{Guid.NewGuid():N}";
    readonly CancellationTokenSource _closed = new();
    PseudoConsole? _console;
    (int Columns, int Rows) _size = (120, 30);
    bool _passwordGiven; // the saved password was handed over once: asked for again, it was wrong
    bool _jumpPasswordGiven; // the same for the connection gone through
    int _tunnels; // ports its ssh forwards
    const int MaxRetries = 5;
    int _retries; // tries made by itself since the connection was lost
    CancellationTokenSource? _retry; // the countdown to the next one
    bool _copying; // an scp of this window runs
    bool _alternate; // a full-screen program has the terminal (its other screen)
    bool _ready, _connecting;
    bool _pageUp; // the page is loaded: what shows in the terminal's place is drawn by it
    bool _waiting; // ssh runs but has shown nothing yet: the stage it is at shows in the terminal's place
    bool _savedRefused; // the saved password was refused: the next sign-in asks instead of sending it again
    bool _hasSelection;
    string? _toKeep; // a password typed with "save" ticked: kept once the sign-in went through
    readonly System.Text.StringBuilder _said = new(); // the end of what ssh printed, to name why it ended
    string? _shellTitle; // what the shell calls itself, while its ssh runs
    readonly HashSet<int> _children = []; // the ssh and scp this window started: only their questions are answered
    Visit? _visit; // the history's entry of the ssh that runs

    readonly System.Windows.Threading.DispatcherTimer _sizeSettled = new() { Interval = TimeSpan.FromMilliseconds(600) };

    void SaveTextSize()
    {
        if (!_sizeSettled.IsEnabled) return;
        _sizeSettled.Stop();
        SaveSettings();
        foreach (var other in App.Sessions.Terminals.Where(t => t != this)) other.SendTheme();
    }

    public Connection Connection { get; }
    /// <summary>Who signs in: the credential's account, else the connection's own user for SSH; null = as ssh decides.</summary>
    string? User => App.Store.Resolve(Connection).Credential?.FullUser is { Length: > 0 } account ? account : Connection.SshUser;
    string? KeyFile => Ssh.KeyPath(Connection.SshKeyFile);
    internal static string? UserOf(Connection c) => App.Store.Resolve(c).Credential?.FullUser is { Length: > 0 } account ? account : c.SshUser;
    /// <summary>The SSH connection this one goes through, when it names one that is still there.</summary>
    Connection? Jump => JumpOf(Connection);
    internal static Connection? JumpOf(Connection c) =>
        c.SshJumpId is { } id ? App.Store.Data.Connections.FirstOrDefault(o => o.Id == id && o.Protocol == ConnectionProtocol.Ssh) : null;

    /// <summary>Where to go through, as ssh's -J takes it (null = directly); false when the connection named is gone or cannot be given to ssh.</summary>
    /// <remarks>
    /// The key file of the connection gone through: ssh takes a key for the server on the way only from a config file,
    /// so one is written for this window (<paramref name="config"/>, for -F) that names it and then takes in the
    /// user's own ssh settings.
    /// </remarks>
    bool TryJump(out string? jump, out string? config)
    {
        var ok = TryJumpOf(Connection, _pipe, out jump, out config);
        _configFile ??= config;
        return ok;
    }

    /// <summary>The same for any SSH connection <paramref name="c"/>; the config file is named by <paramref name="name"/>, and its caller deletes it.</summary>
    internal static bool TryJumpOf(Connection c, string name, out string? jump, out string? config)
    {
        (jump, config) = (null, null);
        if (c.SshJumpId == null) return true;
        if (JumpOf(c) is not { } via || (jump = Ssh.JumpArgument(via.Host, via.Port, UserOf(via))) == null) return false;
        if (Ssh.KeyPath(via.SshKeyFile) is not { } key) return true;
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sessionwright", "ssh");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, name + ".config");
            File.WriteAllText(file, Ssh.JumpConfig(via.Host, UserOf(via), key, Ssh.OwnConfigs()));
            config = file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"{c.Title}: the key of the connection gone through could not be handed to ssh ({ex.Message}); the keys ssh finds itself are tried");
        }
        return true;
    }

    string? _configFile; // written for this window's ssh, gone with the window

    internal SshWindow(Connection c)
    {
        Connection = c;
        InitializeComponent();
        DataContext = this; // the connection's color in the strip under the title bar
        UpdateTitle();
        // Under the taskbar thumbnail, as a session window has: full screen, reconnect, close.
        Taskbar.SetThumbButtons(this, ('\uE740', Loc.Get("SshFullScreenTip"), ToggleFullScreen),
            ('\uE72C', Loc.Get("Reconnect"), () => Reconnect_Click(this, new RoutedEventArgs())), ('\uE711', Loc.Get("CloseWindow"), Close));
        c.LastUsed = DateTime.Now;
        c.PropertyChanged += OnConnectionChanged;
        _sizeSettled.Tick += (_, _) => SaveTextSize();
        Loaded += async (_, _) => await StartViewAsync();
        _ = SshAskPass.ServeAsync(_pipe, Answer, () => _children, _closed.Token); // for as long as the window is there, over every reconnect
        Closed += (_, _) =>
        {
            SaveTextSize(); // a size set a moment ago
            try { if (_configFile != null) File.Delete(_configFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // left behind: it names a key file, no secret
            _closed.Cancel();
            _console?.Dispose();
            _sftp?.Dispose();
            foreach (var folder in _dragged.ToList()) DropDragged(folder);
            if (_visit != null) History.Finish(_visit, VisitEnd.Ended);
            ApplicationThemeManager.Changed -= OnThemeChanged;
            _bar?.Close();
            c.PropertyChanged -= OnConnectionChanged;
        };
        Activated += (_, _) =>
        {
            HasActivity = false;
            Post(new { focus = true });
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.F11) return;
            e.Handled = true;
            ToggleFullScreen();
        };
    }

    void OnConnectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Connection.Title) or nameof(Connection.Host) or nameof(Connection.Port)) UpdateTitle();
    }

    /// <summary>Its terminal printed something while another window was in front: a dot on its card and its taskbar button.</summary>
    public bool HasActivity
    {
        get => (bool)GetValue(HasActivityProperty);
        private set => SetValue(HasActivityProperty, value);
    }

    public static readonly DependencyProperty HasActivityProperty = DependencyProperty.Register(nameof(HasActivity), typeof(bool), typeof(SshWindow),
        new PropertyMetadata(false, (d, e) => (((SshWindow)d).TaskbarItemInfo ??= new()).Overlay = (bool)e.NewValue ? Dot() : null));

    static System.Windows.Media.ImageSource Dot()
    {
        // A brush of its own in the accent's color: freezing the picture freezes its brush, and the one in the resources
        // is everybody's.
        var accent = new System.Windows.Media.SolidColorBrush((Application.Current.TryFindResource("AccentFillColorDefaultBrush") as System.Windows.Media.SolidColorBrush)?.Color
                                                              ?? System.Windows.Media.Colors.DodgerBlue);
        var dot = new System.Windows.Media.DrawingImage(new System.Windows.Media.GeometryDrawing(accent, null,
            new System.Windows.Media.EllipseGeometry(new Point(8, 8), 6, 6)));
        dot.Freeze();
        return dot;
    }

    /// <summary>
    /// The title: the name, then what the shell calls itself (user@host: folder) while it says so, else the groups as a
    /// session window has them; and who signs in where next to the buttons.
    /// </summary>
    void UpdateTitle()
    {
        var path = _shellTitle ?? App.Sessions.GroupPath(Connection);
        Title = Bar.Title = path.Length == 0 ? Connection.Title : $"{Connection.Title} — {path}";
        var user = User;
        WhereText.Text = string.IsNullOrWhiteSpace(user) ? Connection.Address : $"{user}@{Connection.Address}";
    }

    // ---------- The web view ----------

    async Task StartViewAsync()
    {
        ShowStatus(Loc.Get("SshStarting"), busy: true);
        try
        {
            // Its own folder under this PC's app data: next to the exe is read-only for an installed copy, and next to the
            // data may be a share or a USB stick.
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sessionwright", "WebView2");
            await View.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, folder));
        }
        catch (Exception) when (_closed.IsCancellationRequested) { return; } // the window was closed meanwhile, the view with it
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            Log.Error(ex, "SSH: the web view for the terminal could not be started");
            ShowStatus(Loc.Get("SshNoWebView"), busy: false);
            return;
        }
        if (_closed.IsCancellationRequested || View.CoreWebView2 == null) return; // closed while it was starting
        var settings = View.CoreWebView2.Settings;
        // A terminal, not a browser: no reload on F5, no zoom, no menu or tools of the browser's own.
        (settings.AreBrowserAcceleratorKeysEnabled, settings.AreDefaultContextMenusEnabled, settings.AreDevToolsEnabled) = (false, false, false);
        (settings.IsStatusBarEnabled, settings.IsZoomControlEnabled, settings.IsPinchZoomEnabled, settings.IsSwipeNavigationEnabled) = (false, false, false, false);
        View.CoreWebView2.WebMessageReceived += OnMessage;
        // The page is all there is to see: nothing may take the view elsewhere.
        View.CoreWebView2.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && e.Uri != "about:blank";
        View.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
        // The font the page asks for by a name of its own: from this program, not from the net (see terminal.html).
        View.CoreWebView2.AddWebResourceRequestedFilter("https://terminal.sessionwright.invalid/*", CoreWebView2WebResourceContext.All);
        View.CoreWebView2.WebResourceRequested += (_, e) =>
        {
            _font ??= Resource("CascadiaMonoNF.woff2");
            e.Response = View.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(_font), 200, "OK",
                "Content-Type: font/woff2\nAccess-Control-Allow-Origin: *\nCache-Control: max-age=31536000");
        };
        ApplicationThemeManager.Changed += OnThemeChanged;
        View.CoreWebView2.NavigationCompleted += (_, _) =>
        {
            if (_pageUp) return;
            _pageUp = true;
            SendTheme(); // its colors before it is seen
            ShowStatus(Loc.Get("SshStarting"), busy: true);
        };
        View.NavigateToString(Page());
    }

    static string? _page;
    static byte[]? _font;
    static bool _fontSaid;

    static byte[] Resource(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Sessionwright.Assets.terminal.{name}")
                           ?? throw new FileNotFoundException(name);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>The terminal's page with xterm.js and its style written into it: one string, no files next to the exe.</summary>
    static string Page()
    {
        static string Read(string name)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"Sessionwright.Assets.terminal.{name}")
                               ?? throw new FileNotFoundException(name);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        return _page ??= Read("terminal.html").Replace("/*XTERM_CSS*/", Read("xterm.css"))
            .Replace("/*XTERM_JS*/", Read("xterm.js")).Replace("/*FIT_JS*/", Read("addon-fit.js")).Replace("/*SEARCH_JS*/", Read("addon-search.js"));
    }

    void Post(object message)
    {
        if (View.CoreWebView2 != null) View.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message));
    }

    void OnThemeChanged(ApplicationTheme theme, System.Windows.Media.Color accent) => SendTheme();

    /// <summary>The colors, the scroll bar's shade and the text size the user chose, to the page.</summary>
    internal void SendTheme()
    {
        var light = ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Light;
        // Light text on a dark page is drawn heavier than dark text on a light one: a lighter cut of the font there.
        Post(new
        {
            theme = Theme(light), thumb = light ? "rgba(0, 0, 0, .3)" : "rgba(255, 255, 255, .28)", weight = light ? "400" : "300",
            note = light ? "rgba(225, 225, 225, .95)" : "rgba(70, 70, 70, .95)", copied = Loc.Get("TermCopied"), light,
            words = new { find = Loc.Get("TermFind"), previous = Loc.Get("TermFindPrevious"), next = Loc.Get("TermFindNext"), close = Loc.Get("Close"),
                drop = Loc.Format("TermDropHere", Connection.Title) },
            fontSize = App.Store.Data.Settings.TerminalFontSize ?? 14,
            cursorStyle = App.Store.Data.Settings.TerminalCursor is "block" or "underline" ? App.Store.Data.Settings.TerminalCursor : "bar",
            cursorBlink = !App.Store.Data.Settings.TerminalCursorSteady,
            windowsKeys = !App.Store.Data.Settings.TerminalShellKeys,
        });
    }

    /// <summary>
    /// The terminal's colors in the app's theme, on the session stage's color (the window around it has the same): the
    /// One Half palettes, as in Windows Terminal, each made for its page (xterm's own yellow and white are unreadable on
    /// a light one, its blue on a dark one). The cursor and the selection in the app's accent.
    /// </summary>
    static object Theme(bool light)
    {
        var accent = (Application.Current.TryFindResource("AccentFillColorDefaultBrush") as System.Windows.Media.SolidColorBrush)?.Color
                     ?? System.Windows.Media.Color.FromRgb(0x2B, 0x8A, 0xF2);
        var (cursor, selection) = ($"#{accent.R:X2}{accent.G:X2}{accent.B:X2}", $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}59");
        return light
        ? new
        {
            background = "#F3F3F3", foreground = "#383A42", cursor, selectionBackground = selection,
            black = "#383A42", red = "#E45649", green = "#50A14F", yellow = "#C18301", blue = "#0184BC", magenta = "#A626A4", cyan = "#0997B3", white = "#A0A1A7",
            brightBlack = "#4F525D", brightRed = "#DF6C75", brightGreen = "#98C379", brightYellow = "#E4C07A", brightBlue = "#61AFEF",
            brightMagenta = "#C577DD", brightCyan = "#56B5C1", brightWhite = "#FFFFFF",
        }
        : new
        {
            background = "#1C1C1C", foreground = "#D4D7DD", cursor, selectionBackground = selection,
            black = "#3B4048", red = "#E06C75", green = "#98C379", yellow = "#E5C07B", blue = "#61AFEF", magenta = "#C678DD", cyan = "#56B6C2", white = "#DCDFE4",
            brightBlack = "#6B7385", brightRed = "#EA868F", brightGreen = "#ADD495", brightYellow = "#EDCF98", brightBlue = "#82C1F5",
            brightMagenta = "#D493E6", brightCyan = "#74C8D3", brightWhite = "#FFFFFF",
        };
    }

    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var message = JsonDocument.Parse(e.WebMessageAsJson);
        var root = message.RootElement;
        string? Text() => root.TryGetProperty("d", out var d) ? d.GetString() : null;
        switch (root.GetProperty("t").GetString())
        {
            case "ready":
                // Without a size when the page is not shown yet (the window opened minimized): the usual one until it is.
                if (root.TryGetProperty("c", out var columns)) _size = (columns.GetInt32(), root.GetProperty("r").GetInt32());
                _ready = true;
                Log.Info($"{Connection.Title}: the terminal is {_size.Columns}×{_size.Rows}");
                SendTheme();
                ShowFacts();
                _ = ConnectAsync();
                break;
            case "in" when _console is { } console && Text() is { } typed:
                try
                {
                    console.Input.Write(Encoding.UTF8.GetBytes(typed));
                    console.Input.Flush();
                }
                catch (IOException) { } // ssh has just ended: the bar below says so
                break;
            case "size":
                _size = (root.GetProperty("c").GetInt32(), root.GetProperty("r").GetInt32());
                _console?.Resize(_size.Columns, _size.Rows);
                ShowFacts();
                break;
            case "copy" when Text() is { Length: > 0 } selected:
                try { Clipboard.SetText(selected); }
                catch (System.Runtime.InteropServices.ExternalException) { } // another program holds the clipboard
                break;
            case "menu":
                ShowMenu(null);
                break;
            case "alt":
                _alternate = root.GetProperty("v").GetBoolean();
                break;
            case "sel":
                _hasSelection = root.GetProperty("v").GetBoolean();
                break;
            case "paste":
                Paste(root.TryGetProperty("before", out var before) ? before.GetString() : null);
                break;
            case "title":
                _shellTitle = _console != null ? Ssh.ShellTitle(Text()) : null;
                UpdateTitle();
                break;
            case "fullscreen":
                ToggleFullScreen();
                break;
            case "switch":
                App.Sessions.SwitchFrom(this, root.GetProperty("n").GetInt32());
                break;
            case "switcher":
                SessionSwitcher.Toggle(App.Sessions, this);
                break;
            case "font":
                // Kept for every terminal, as the user set it; the usual size is no setting at all.
                App.Store.Data.Settings.TerminalFontSize = root.GetProperty("n").GetInt32() is var size && size != 14 ? size : null;
                // Saved, and told to the other terminals, once the wheel has stopped: not at every step of it.
                _sizeSettled.Stop();
                _sizeSettled.Start();
                break;
            case "link" when Text() is { } url:
                LinkMenu.OpenHere(url); // web addresses only (Links.IsSafe)
                break;
            case "nerd":
                // Once: with it, a prompt's icons show without a Nerd Font installed; without it, only with one.
                if (!_fontSaid)
                {
                    _fontSaid = true;
                    if (root.GetProperty("n").GetInt32() > 0) Log.Info("SSH: the terminal's own font (Cascadia Mono NF) is loaded");
                    else Log.Warn("SSH: the terminal's own font did not load: a prompt's icons show only with a Nerd Font installed");
                }
                break;
            case "files":
                _ = SendFilesAsync([.. e.AdditionalObjects.OfType<CoreWebView2File>().Select(f => f.Path).Where(p => p.Length > 0)]);
                break;
        }
    }

    // ---------- What shows instead of the terminal ----------

    // The web view is another window's pixels: WPF cannot draw over it, so the status takes its place.
    void ShowStatus(string text, bool busy, SymbolRegular icon = SymbolRegular.ErrorCircle24)
    {
        // By the page itself once it is up, the web view staying visible: hidden, it does not know its size, and ssh
        // would be started with another than the terminal then has.
        if (_pageUp)
        {
            (Status.Visibility, View.Visibility) = (Visibility.Collapsed, Visibility.Visible);
            Post(new { status = new { text, busy, warning = icon == SymbolRegular.Warning24 } });
            return;
        }
        View.Visibility = Visibility.Hidden;
        Status.Show(text, busy, icon);
    }

    /// <summary>Where the connecting is at (reaching the server, its key, signing in), until ssh has something to show.</summary>
    void Stage(string text) => ShowStatus(text, busy: true, SymbolRegular.WindowConsole20);

    void ShowTerminal()
    {
        if (_waiting && _console != null) _connectedAt = DateTime.Now;
        _waiting = false;
        ShowFacts();
        Status.Visibility = Visibility.Collapsed;
        View.Visibility = Visibility.Visible;
        Post(new { status = (object?)null });
        if (!App.Store.Data.Settings.TerminalHintSeen) HintBar.Visibility = Visibility.Visible;
        Post(new { focus = true });
    }

    /// <summary>The bar under the terminal: why it ended (none when the status in the middle already says), and Reconnect.</summary>
    void Ended(string? title, string? detail, bool canReconnect, bool danger = false)
    {
        (EndedTitle.Text, EndedText.Text, EndedBar.Visibility) = (title ?? "", detail ?? "", Visibility.Visible);
        Post(new { ended = true }); // the terminal dims: what it shows is no longer live
        EndedTitle.Visibility = EndedIcon.Visibility = title is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        EndedText.Visibility = detail is { Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        EndedIcon.Symbol = danger ? SymbolRegular.ShieldError24 : SymbolRegular.Info24;
        EndedIcon.SetResourceReference(ForegroundProperty, danger ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush");
        ReconnectButton.Visibility = canReconnect ? Visibility.Visible : Visibility.Collapsed;
    }

    void HintOk_Click(object sender, RoutedEventArgs e)
    {
        App.Store.Data.Settings.TerminalHintSeen = true;
        SaveSettings();
        foreach (var t in App.Sessions.Terminals) t.HintBar.Visibility = Visibility.Collapsed;
        Post(new { focus = true });
    }

    // ---------- Before connecting (IConnecting): a VPN or command, the Azure VM started, the machine woken ----------

    string IConnecting.Message
    {
        set => ShowStatus(value, busy: true);
    }

    void IConnecting.Halt(string message)
    {
        ShowStatus(message, busy: false, SymbolRegular.Warning24);
        Ended(null, null, canReconnect: true);
    }

    (string? User, string? Domain, byte[]? Password) IConnecting.SignIn =>
        App.Store.Resolve(Connection).Credential is { } credential ? (credential.User, credential.Domain, Store.TrySecretOf(credential)) : (null, null, null);

    // ---------- ssh ----------

    async Task ConnectAsync()
    {
        if (!_ready || _connecting) return;
        _connecting = true;
        try
        {
            _retry?.Cancel(); // a countdown to this very thing
            RetryStopButton.Visibility = Visibility.Collapsed;
            // Reconnect from the title bar while it runs: the running ssh goes first (its end is then not reported).
            if (_console is { } running)
            {
                _console = null;
                running.Dispose();
            }
            (_connectedAt, _latency) = (null, null);
            ShowFacts();
            EndedBar.Visibility = Visibility.Collapsed;
            (_passwordGiven, _jumpPasswordGiven, _waiting) = (false, false, false);
            ShowStatus(Loc.Format("SshConnecting", Connection.Address), busy: true, SymbolRegular.WindowConsole20);
            if (!await App.Sessions.PrepareAsync(this, _closed.Token)) return; // said by Halt
            Start();
        }
        catch (OperationCanceledException) { } // the window was closed meanwhile
        finally { _connecting = false; }
    }

    void Start()
    {
        if (Ssh.Program() is not { } program)
        {
            ShowStatus(Loc.Get("SshMissing"), busy: false);
            return;
        }
        var user = User;
        if (!TryJump(out var jump, out var config))
        {
            ShowStatus(Loc.Get("SshJumpBad"), busy: false, SymbolRegular.Warning24);
            return;
        }
        var forwards = Ssh.Forwards(Connection.SshForwards) ?? []; // checked when saved
        _tunnels = forwards.Count / 2;
        if (Ssh.CommandLine(program, Connection.Host, Connection.Port, user, KeyFile, jump, forwards, config) is not { } command)
        {
            ShowStatus(Loc.Format("SshBadAddress", Connection.Address), busy: false);
            return;
        }
        Log.Info($"{Connection.Title}: ssh to {Connection.Address}{(user != null ? " as a saved account" : "")}{(KeyFile != null ? " with a key file" : "")}{(jump != null ? " through another connection" : "")}{(_tunnels > 0 ? $", {_tunnels} forwarded port(s)" : "")}");
        PseudoConsole console;
        try
        {
            console = PseudoConsole.Start(command, new Dictionary<string, string>
            {
                // ssh asks Sessionwright (this window's pipe) instead of the terminal: see SshAskPass.
                ["SSH_ASKPASS"] = Environment.ProcessPath!, ["SSH_ASKPASS_REQUIRE"] = "prefer", ["DISPLAY"] = "sessionwright",
                [SshAskPass.Variable] = _pipe, ["TERM"] = "xterm-256color",
            }, _size.Columns, _size.Rows);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException or EntryPointNotFoundException)
        {
            Log.Error(ex, $"{Connection.Title}: ssh could not be started");
            ShowStatus(Loc.Format("SshNotStarted", ex.Message), busy: false);
            Ended(null, null, canReconnect: true);
            return;
        }
        _console = console;
        (_shellTitle, _alternate) = (null, false);
        UpdateTitle();
        Post(new { ended = false });
        lock (_said) _said.Clear();
        _children.Add(console.ProcessId);
        if (_visit != null) History.Finish(_visit, VisitEnd.Ended); // a reconnect ended the ssh before
        _visit = History.Begin(Connection, user);
        _connectedAt = StartedAt = DateTime.Now;
        ShowFacts();
        _ = MeasureAsync();
        // Until ssh prints something (the server's greeting, a prompt, an error) there is nothing to see in a terminal:
        // the stage shows instead. A server that stays silent gets its terminal after a while all the same.
        Stage(Loc.Format("SshConnecting", Connection.Address));
        _waiting = true;
        _ = Task.Delay(TimeSpan.FromSeconds(30), _closed.Token).ContinueWith(_ =>
        {
            if (_waiting && _console == console) ShowTerminal();
        }, _closed.Token, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
        Post(new { o = Convert.ToBase64String("\u001bc"u8) }); // a clean screen: what an earlier ssh said is gone with it
        _ = Task.Run(() => Pump(console));
        _ = WatchAsync(console);
    }

    /// <summary>What ssh prints, on to the page. Bytes as they come: the page puts split characters together.</summary>
    void Pump(PseudoConsole console)
    {
        var buffer = new byte[8192];
        try
        {
            for (int read; (read = console.Output.Read(buffer, 0, buffer.Length)) > 0;)
            {
                var text = Encoding.UTF8.GetString(buffer, 0, read);
                lock (_said)
                {
                    _said.Append(text);
                    if (_said.Length > 6000) _said.Remove(0, _said.Length - 4000);
                }
                var output = Convert.ToBase64String(buffer, 0, read);
                Dispatcher.BeginInvoke(() =>
                {
                    Post(new { o = output });
                    if (_waiting && _console == console && Ssh.Visible(text)) ShowTerminal();
                    if (!IsActive && _console == console) HasActivity = true;
                });
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { } // the console was closed
    }

    async Task WatchAsync(PseudoConsole console)
    {
        var code = await console.Exit;
        if (_closed.IsCancellationRequested || _console != console) return;
        await Task.Delay(150); // its last lines on the way to the page
        if (_waiting) ShowTerminal(); // it ended without a word: the bar below says so under an empty terminal
        Log.Info($"{Connection.Title}: ssh ended with code {code}");
        // A session that was there for a while: whatever ends it now starts a new count of tries.
        var lasted = _connectedAt is { } since && DateTime.Now - since > TimeSpan.FromSeconds(20);
        if (lasted) _retries = 0;
        _console = null;
        console.Dispose();
        (_connectedAt, _latency) = (null, null);
        ShowFacts();
        _shellTitle = null; // the shell is gone, and its name for itself with it
        UpdateTitle();
        string said;
        lock (_said) said = _said.ToString();
        var why = Ssh.Explain(said, code);
        if (_visit != null)
        {
            History.Finish(_visit, why switch { SshEnd.Ended => VisitEnd.Ended, SshEnd.Lost => VisitEnd.Disconnected, _ => VisitEnd.Failed },
                why switch { SshEnd.Ended => null, SshEnd.Failed => Loc.Format("TunnelEndedCode", code), _ => Loc.Get($"SshEnd{why}Title") });
            _visit = null;
        }
        _toKeep = null; // it did not last: not kept
        // Refused with the saved password: asked for at the next try, not sent once more.
        if (why == SshEnd.Denied && _passwordGiven) _savedRefused = true;
        // A session left with "exit": its window goes with it when the user chose so.
        if (why == SshEnd.Ended && App.Store.Data.Settings.TerminalCloseOnExit)
        {
            Close();
            return;
        }
        if (why == SshEnd.Ended) Ended(Loc.Get("SshEnded"), null, canReconnect: true);
        else if (why == SshEnd.Failed) Ended(Loc.Format("SshEndedCode", code), null, canReconnect: true);
        else Ended(Loc.Get($"SshEnd{why}Title"), Loc.Get($"SshEnd{why}"), canReconnect: why != SshEnd.KeyChanged, danger: why == SshEnd.KeyChanged);
        // A connection lost under a session (the network went, the PC slept) is tried again by itself, a few times and
        // further apart; while it tries, a server that is not there yet is no reason to stop.
        var again = why == SshEnd.Lost && (lasted || _retries > 0) || _retries > 0 && why is SshEnd.Refused or SshEnd.TimedOut or SshEnd.NoHost;
        if (again && _retries < MaxRetries && !App.Store.Data.Settings.TerminalNoAutoReconnect) _ = RetryAsync();
        else _retries = 0;
    }

    async Task RetryAsync()
    {
        _retry?.Cancel();
        var cancel = _retry = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        var attempt = ++_retries;
        RetryStopButton.Visibility = Visibility.Visible;
        try
        {
            for (var left = new[] { 5, 10, 20, 30, 30 }[attempt - 1]; left > 0; left--)
            {
                (EndedText.Text, EndedText.Visibility) = (Loc.Format("SshRetryIn", left, attempt, MaxRetries), Visibility.Visible);
                await Task.Delay(1000, cancel.Token);
            }
        }
        catch (OperationCanceledException) { return; } // stopped, reconnected by hand, or the window closed
        Log.Info($"{Connection.Title}: the connection was lost; trying again by itself ({attempt} of {MaxRetries})");
        if (_console == null) _ = ConnectAsync();
    }

    void RetryStop_Click(object sender, RoutedEventArgs e)
    {
        _retry?.Cancel();
        _retries = 0;
        RetryStopButton.Visibility = Visibility.Collapsed;
        EndedText.Text = Loc.Get("SshEndLost");
    }

    void Reconnect_Click(object sender, RoutedEventArgs e)
    {
        // While ssh runs, a new one ends it and what runs in it: asked first, the button being one click from Full screen.
        if (_console != null && !App.Store.Data.Settings.SkipSessionConfirmations
            && !Dialog.Confirm(this, Loc.Format("SshConfirmReconnect", Connection.Title), Loc.Get("Reconnect"), DialogKind.Warning)) return;
        _retries = 0; // by hand: a new count
        _ = ConnectAsync();
    }

    void FullScreen_Click(object sender, RoutedEventArgs e) => ToggleFullScreen();

    // ---------- The line under the terminal: since when, its size, how far the server ----------

    DateTime? _connectedAt;
    int? _latency;
    /// <summary>When its ssh was last started; null before the first.</summary>
    internal DateTime? StartedAt { get; private set; }

    void ShowFacts()
    {
        // Not while the stage of connecting still shows: it is connected once ssh has something to show.
        StateText.Text = _connectedAt is { } at && !_waiting ? Loc.Format("ConnectedSince", at.ToString("t")) : "";
        FactsText.Text = (_tunnels > 0 && _connectedAt != null && !_waiting ? Loc.Format("SshTunnels", _tunnels) + "  ·  " : "")
            + $"{_size.Columns}×{_size.Rows}" + (_latency is { } ms ? $"  ·  {ms} ms" : "");
    }

    /// <summary>The time to the server's port now and every half minute while this ssh runs.</summary>
    async Task MeasureAsync()
    {
        var console = _console;
        try
        {
            while (console != null && _console == console)
            {
                var ms = await RdpSession.MeasureRttAsync(Connection.Host, Connection.Port);
                if (_console != console) return;
                _latency = ms;
                ShowFacts();
                await Task.Delay(Timings.LatencyProbe, _closed.Token);
            }
        }
        catch (OperationCanceledException) { } // the window was closed
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// What ssh asked through its helper. A server not seen before: its fingerprint in a window of its own, the user's
    /// yes or no. The account's password on this connection's own host: the saved one, once; refused or missing, it is
    /// asked for, and may be saved. Anything else (a jump host's password, a key's passphrase, a code): asked for. Null
    /// declines.
    /// </summary>
    string? Answer(string question)
    {
        // Still signing in: "connected since" counts from the last answer, not from the start of ssh.
        _connectedAt = null;
        ShowFacts();
        var aboutKey = question.Contains("(yes/no", StringComparison.OrdinalIgnoreCase);
        Log.Info($"{Connection.Title}: ssh asks {(aboutKey ? "about a server's key" : "for a password or passphrase")}");
        if (_waiting) Stage(Loc.Get(aboutKey ? "SshStageKey" : "SshStageSignIn"));
        var answer = AnswerTo(question);
        if (_waiting && answer != null) Stage(Loc.Get("SshStageSignIn"));
        if (answer != null && _console != null) _connectedAt = DateTime.Now;
        ShowFacts();
        return answer;
    }

    string? AnswerTo(string question)
    {
        if (question.Contains("(yes/no", StringComparison.OrdinalIgnoreCase))
        {
            var trusted = Ssh.ParseHostKey(question) is { } key
                ? HostKeyPrompt.Ask(this, key)
                : Dialog.Confirm(this, question.Trim(), Loc.Get("SshTrustHost"), DialogKind.Warning); // worded another way: as it is
            return trusted ? "yes" : "no";
        }
        // This connection's own account on its own host: another account there (a server gone through on the same
        // machine, one from ssh's own settings) is not given this one's password.
        var own = Ssh.AsksPasswordOf(question, Connection.Host) && (User is not { Length: > 0 } me || Ssh.AsksAbout(question, me));
        // The connection gone through asks for its password: its own saved one, once, and for its own account.
        if (Jump is { } via && !own && !_jumpPasswordGiven && Ssh.AsksPasswordOf(question, via.Host)
            && (UserOf(via) is not { Length: > 0 } viaUser || Ssh.AsksAbout(question, viaUser))
            && App.Store.Resolve(via).Credential is { HasPassword: true } viaCredential)
        {
            _jumpPasswordGiven = true;
            try { return Store.Unprotect(Store.SecretOf(viaCredential)!); }
            catch (System.Security.Cryptography.CryptographicException ex)
            {
                Log.Info($"{Connection.Title}: the saved password of the connection gone through could not be used ({ex.GetType().Name})");
            }
        }
        var credential = App.Store.Resolve(Connection).Credential;
        if (own && !_passwordGiven && !_savedRefused && credential is { HasPassword: true })
        {
            _passwordGiven = true;
            try { return Store.Unprotect(Store.SecretOf(credential)!); }
            catch (System.Security.Cryptography.CryptographicException ex) // not readable here, or the master password declined: asked for
            {
                Log.Info($"{Connection.Title}: the saved password could not be used ({ex.GetType().Name})");
            }
        }
        _toKeep = null; // asked again: what was typed before was not it
        // Kept where the connection's account is the user's to change: its own credential, or a new one for a saved
        // connection of theirs. Not a jump host's password or a passphrase: they are not this connection's.
        var user = Ssh.AccountAsked(question);
        var canKeep = own && (credential != null || user != null && !Connection.Shared && App.Store.Data.Connections.Contains(Connection));
        if (!canKeep)
            return PasswordPrompt.Ask(this, question.Trim(), confirm: false, button: Loc.Get("Connect"), minLength: 0, label: Loc.Get("Password"));
        var message = Loc.Format(_savedRefused || _passwordGiven ? "SshPasswordAgain" : "SshPasswordFor", user ?? credential!.FullUser, Connection.Address);
        if (PasswordPrompt.AskToKeep(this, message, Loc.Get("Connect"), Loc.Get("Password"), Loc.Get("SshPasswordKeep")) is not var (password, keep)) return null;
        if (keep)
        {
            _toKeep = password;
            _ = KeepLaterAsync(password, user, _console);
        }
        return password;
    }

    /// <summary>
    /// Saves a typed password once the sign-in went through: ssh still runs a while later and has not asked again. A wrong
    /// one saved at once would be sent, and refused, at every connect.
    /// </summary>
    async Task KeepLaterAsync(string password, string? user, PseudoConsole? console)
    {
        try { await Task.Delay(5000, _closed.Token); }
        catch (OperationCanceledException) { return; }
        if (_toKeep != password || console == null || _console != console) return;
        _toKeep = null;
        var credential = App.Store.Resolve(Connection).Credential;
        if (credential == null && user != null)
        {
            credential = App.Store.FindOrCreateCredential(user, null);
            if (credential != null) Connection.CredentialId = credential.Id;
        }
        if (credential == null) return;
        credential.SetPassword(password);
        _savedRefused = false;
        try { App.Store.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"The password was not saved: {ex.Message}"); }
        Log.Info($"{Connection.Title}: the password typed for the terminal is saved in its credential");
        UpdateTitle();
    }

    // ---------- The menu: the right button in the terminal, and More in the title bar ----------

    void More_Click(object sender, RoutedEventArgs e) => ShowMenu(MoreButton);

    /// <summary>
    /// Clears what the terminal shows, but for the line the cursor is in. ssh's console keeps a screen of its own and
    /// draws all of it again whenever the size changes: cleared here alone, the text came back with the next change of
    /// the text's size. Made one row high for a moment, the console lets go of every line but the cursor's.
    /// </summary>
    async Task ClearAsync()
    {
        // A full-screen program (vim, top) draws its own screen: nothing of the terminal's to clear, and the resize
        // below would only make it draw twice.
        if (_alternate && _console != null) return;
        Post(new { cmd = "clear" });
        if (_console is not { } console) return;
        console.Resize(_size.Columns, 1);
        try { await Task.Delay(120, _closed.Token); }
        catch (OperationCanceledException) { return; }
        if (_console == console) console.Resize(_size.Columns, _size.Rows);
    }

    /// <summary>Under <paramref name="button"/>, or at the pointer when it came from the terminal.</summary>
    void ShowMenu(FrameworkElement? button)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        if (button != null)
        {
            // A click on the button while its menu is open only closes the menu (else it opened again at once).
            button.IsHitTestVisible = false;
            menu.Closed += (_, _) => button.IsHitTestVisible = true;
            (Window.GetWindow(button) as FullScreenBar)?.Hold(menu);
        }
        (menu.PlacementTarget, menu.Placement) = button != null
            ? (button, System.Windows.Controls.Primitives.PlacementMode.Bottom)
            : (this, System.Windows.Controls.Primitives.PlacementMode.MousePoint);
        void Add(string text, SymbolRegular icon, Action run, string? keys = null, bool enabled = true)
        {
            var item = new System.Windows.Controls.MenuItem { Header = text, Icon = new SymbolIcon { Symbol = icon }, InputGestureText = keys ?? "", IsEnabled = enabled };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Add(Loc.Get("TermCopy"), SymbolRegular.Copy24, () => Post(new { cmd = "copy" }), "Ctrl+C", _hasSelection);
        Add(Loc.Get("TermPaste"), SymbolRegular.ClipboardPaste24, () => Paste(), "Ctrl+V");
        Add(Loc.Get("TermSelectAll"), SymbolRegular.SelectAllOn24, () => Post(new { cmd = "selectAll" }), "Ctrl+Shift+A");
        Add(Loc.Get("TermFind"), SymbolRegular.Search24, () =>
        {
            View.Focus(); // the menu may have been opened from the title bar: the box in the page needs the keys
            Post(new { cmd = "find" });
        }, "Ctrl+Shift+F");
        Add(Loc.Get("TermClear"), SymbolRegular.Eraser24, () => _ = ClearAsync());
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(Loc.Get("TermSendFiles"), SymbolRegular.ArrowUpload24, ChooseFiles, enabled: _console != null);
        Add(Loc.Get("TermDownload"), SymbolRegular.ArrowDownload24, ChooseDownload, enabled: _console != null);
        Add(Loc.Get("FilesTitle"), SymbolRegular.FolderOpen24, ToggleFiles);
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(Loc.Get("TermLarger"), SymbolRegular.ZoomIn24, () => Post(new { cmd = "size", n = 1 }), "Ctrl++");
        Add(Loc.Get("TermSmaller"), SymbolRegular.ZoomOut24, () => Post(new { cmd = "size", n = -1 }), "Ctrl+-");
        Add(Loc.Get("TermUsualSize"), SymbolRegular.TextFontSize24, () => Post(new { cmd = "size", n = 0 }), "Ctrl+0");
        menu.Items.Add(new System.Windows.Controls.Separator());
        Add(Loc.Get("Reconnect"), SymbolRegular.ArrowClockwise24, () => Reconnect_Click(this, new RoutedEventArgs()));
        Add(Loc.Get("SshFullScreenTip"), SymbolRegular.FullScreenMaximize24, ToggleFullScreen);
        Add(Loc.Get("MiniView"), SymbolRegular.PictureInPicture24, () => MiniView.Toggle(this));
        menu.Closed += (_, _) => Post(new { focus = true }); // the keyboard back to the terminal
        menu.IsOpen = true;
    }

    /// <param name="before">Sent first when it is pasted: what takes the selection it replaces away.</param>
    void Paste(string? before = null)
    {
        string text;
        try
        {
            if (!Clipboard.ContainsText()) return;
            text = Clipboard.GetText();
        }
        catch (System.Runtime.InteropServices.ExternalException) { return; } // another program holds the clipboard
        // Lines pasted into a shell run as they arrive: shown first, and pasted only when the user means it.
        if (!App.Store.Data.Settings.TerminalPasteWithoutAsking && Ssh.PasteLines(text) is { Count: > 1 } lines
            && !Dialog.Confirm(this, Loc.Format("TermPasteLines", lines.Count, Ssh.PastePreview(lines)), Loc.Get("TermPaste"), DialogKind.Warning))
        {
            Post(new { focus = true });
            return;
        }
        Post(new { p = text, before });
    }

    static void SaveSettings()
    {
        try { App.Store.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"The terminal's settings were not saved: {ex.Message}"); }
    }

    void ChooseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = Loc.Get("TermSendFiles") };
        if (dialog.ShowDialog(this) == true) _ = SendFilesAsync(dialog.FileNames);
    }

    /// <summary>A file or folder of the server's, by its path there, to a folder here (Downloads to begin with).</summary>
    void ChooseDownload()
    {
        if (PathPrompt.Ask(this, Loc.Format("TermDownloadTitle", Connection.Title)) is not { Length: > 0 } path) return;
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("TermDownloadTo") };
        if (Directory.Exists(downloads)) dialog.InitialDirectory = downloads;
        if (dialog.ShowDialog(this) != true) return;
        Download(path, dialog.FolderName);
    }

    /// <summary>What is at <paramref name="path"/> on the server into <paramref name="folder"/> here, with scp.</summary>
    void Download(string path, string folder)
    {
        // scp replaces what is there without a word: asked first.
        var name = path.TrimEnd('/', '\\').Split('/', '\\')[^1];
        if (name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && (File.Exists(Path.Combine(folder, name)) || Directory.Exists(Path.Combine(folder, name)))
            && !Dialog.Confirm(this, Loc.Format("TermDownloadReplace", name, folder), Loc.Get("TermDownloadReplaceButton"), DialogKind.Warning)) return;
        _ = CopyAsync((jump, config) => Ssh.ScpDownloadArguments(Connection.Host, Connection.Port, User, path, folder, KeyFile, jump, config), "downloading from the server",
            Loc.Format("ScpGettingTitle", Connection.Title), Loc.Format("ScpGotTitle", Connection.Title), folder, Loc.Format("ScpNotGotTitle", Connection.Title));
    }

    // ---------- Files dropped on the terminal ----------

    /// <summary>
    /// Copies files and folders to the account's home folder on the server with scp.exe, which signs in as ssh does
    /// (the same keys, the saved password through this window). Said when done, and when not, with scp's own words.
    /// </summary>
    /// <remarks>Into <paramref name="folder"/> there instead, when given (the file panel's).</remarks>
    Task SendFilesAsync(IReadOnlyList<string> files, string? folder = null) => files.Count == 0 ? Task.CompletedTask
        : CopyAsync((jump, config) => Ssh.ScpArguments(Connection.Host, Connection.Port, User, files, KeyFile, jump, config, folder), $"copying {files.Count} item(s) to the server",
            Loc.Format("ScpSendingTitle", files.Count, Connection.Title), Loc.Format("ScpDoneTitle", files.Count, Connection.Title),
            folder != null ? Loc.Format("ScpDoneIn", folder) : Loc.Get("ScpDone"), Loc.Format("ScpFailedTitle", Connection.Title));

    /// <summary>One run of scp, either way: its arguments from <paramref name="build"/> (given where to go through), its meter in the panel, its end said (a good one only with a <paramref name="doneTitle"/>). True when all was copied.</summary>
    async Task<bool> CopyAsync(Func<string?, string?, List<string>?> build, string what, string title, string? doneTitle, string doneText, string failedTitle)
    {
        // One at a time: they share the panel that shows how far it is, and the saved passwords' turn.
        if (_copying)
        {
            Notification.Problem(this, failedTitle, Loc.Get("ScpBusy"));
            return false;
        }
        var scp = Ssh.Program("scp.exe");
        if (scp == null || !TryJump(out var jump, out var config) || build(jump, config) is not { } arguments)
        {
            Notification.Problem(this, failedTitle, Loc.Get(scp == null ? "SshMissing" : "ScpBadTarget"));
            return false;
        }
        Log.Info($"{Connection.Title}: {what} with scp");
        _copying = true;
        Post(new { send = new { text = title, percent = (int?)null } });
        (_passwordGiven, _jumpPasswordGiven) = (false, false); // scp signs in anew: the saved passwords once more
        string errors;
        int code;
        try
        {
            // In a console of its own, never shown: only there does scp say how far each file is. It has nobody to ask in
            // it: every question goes to this window (see SshAskPass).
            using var console = PseudoConsole.Start(string.Join(' ', new[] { scp }.Concat(arguments).Select(Ssh.Quote)), new Dictionary<string, string>
            {
                ["SSH_ASKPASS"] = Environment.ProcessPath!, ["SSH_ASKPASS_REQUIRE"] = "force", ["DISPLAY"] = "sessionwright", [SshAskPass.Variable] = _pipe,
            }, 200, 30);
            _children.Add(console.ProcessId);
            var said = new StringBuilder();
            var reading = Task.Run(() =>
            {
                var buffer = new byte[4096];
                try
                {
                    for (int read; (read = console.Output.Read(buffer, 0, buffer.Length)) > 0;)
                    {
                        var text = Encoding.UTF8.GetString(buffer, 0, read);
                        lock (said)
                        {
                            said.Append(text);
                            if (said.Length > 8000) said.Remove(0, said.Length - 6000);
                        }
                        if (Ssh.ScpProgress(text) is { } now)
                            Dispatcher.BeginInvoke(() => Post(new { send = new { text = $"{title}  ·  {now.Name}", percent = (int?)now.Percent } }));
                    }
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException) { } // the console was closed
            });
            code = await console.Exit.WaitAsync(_closed.Token);
            await Task.Delay(150, _closed.Token); // its last words on the way
            console.Dispose();
            await Task.WhenAny(reading, Task.Delay(1000, _closed.Token));
            lock (said) errors = Ssh.ScpError(said.ToString());
        }
        catch (OperationCanceledException) { return false; } // the window was closed
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException or EntryPointNotFoundException or IOException)
        {
            (errors, code) = (ex.Message, -1);
        }
        finally
        {
            _copying = false;
            Post(new { send = (object?)null });
        }
        Log.Info($"{Connection.Title}: scp ended with code {code}");
        if (code != 0) Notification.Problem(this, failedTitle, errors.Length > 0 ? errors : Loc.Format("SshEndedCode", code));
        else if (doneTitle != null) Notification.Show(this, SymbolRegular.CheckmarkCircle24, doneTitle, doneText, TimeSpan.FromSeconds(8));
        return code == 0;
    }


    // ---------- Full screen (F11) ----------

    (WindowState State, Rect Bounds, ResizeMode Resize)? _windowed;
    (System.Drawing.Rectangle Monitor, double Scale) _wentFullOn; // where it was when it went full screen
    System.Drawing.Rectangle? _backTo; // where to leave full screen to, in pixels, once it was moved to another monitor
    FullScreenBar? _bar; // the bar a full-screen session has, here for a terminal

    /// <summary>The bar at the top edge of the monitor the terminal covers: the same one as over a full-screen session.</summary>
    void ShowBar()
    {
        if (_bar == null)
        {
            _bar = new FullScreenBar { Owner = this };
            _bar.MinimizeClicked += () => WindowState = WindowState.Minimized;
            _bar.RestoreClicked += ToggleFullScreen;
            _bar.CloseClicked += Close;
            _bar.SessionChosen += s => App.Sessions.Show(s);
            _bar.MoreClicked += ShowMenu;
            _bar.Dropped += MoveToMonitor;
            _bar.FocusReturned += () =>
            {
                Activate();
                View.Focus();
                Post(new { focus = true });
            };
        }
        _bar.Update(this);
        _bar.Dock(System.Windows.Forms.Screen.FromHandle(Native.Handle(this)).Bounds, center: true);
    }

    /// <summary>The bar was dropped on a monitor: the full-screen terminal goes there, as a session does.</summary>
    void MoveToMonitor(System.Drawing.Rectangle monitor)
    {
        if (_windowed == null || monitor == System.Windows.Forms.Screen.FromHandle(Native.Handle(this)).Bounds) return;
        Native.SetBounds(this, monitor); // in pixels: the monitor may have another scale
        // Out of full screen it shows on this monitor: as far from its corner as it was from the first one's, and within it.
        if (_windowed is { } before)
        {
            var (from, scale) = _wentFullOn;
            int width = Math.Min((int)(before.Bounds.Width * scale), monitor.Width), height = Math.Min((int)(before.Bounds.Height * scale), monitor.Height);
            var x = Math.Clamp((int)(before.Bounds.Left * scale) - from.Left, 0, monitor.Width - width);
            var y = Math.Clamp((int)(before.Bounds.Top * scale) - from.Top, 0, monitor.Height - height);
            _backTo = monitor == from ? null : new System.Drawing.Rectangle(monitor.Left + x, monitor.Top + y, width, height);
        }
        _bar?.Dock(monitor, center: false);
        Post(new { focus = true });
    }

    /// <summary>The whole monitor the window is on, without the title bar; F11 again puts it back as it was.</summary>
    void ToggleFullScreen()
    {
        if (_windowed is { } before)
        {
            _windowed = null;
            (Bar.Visibility, ResizeMode, WindowCornerPreference) = (Visibility.Visible, before.Resize, WindowCornerPreference.Round);
            StatusBar.Visibility = EnvStrip.Visibility = Visibility.Visible;
            // Moved to another monitor meanwhile: the window comes back on that one, where it was on its own.
            if (_backTo is { } there) Native.SetBounds(this, there);
            else (Left, Top, Width, Height) = (before.Bounds.Left, before.Bounds.Top, before.Bounds.Width, before.Bounds.Height);
            _backTo = null;
            WindowState = before.State;
        }
        else
        {
            var screen = System.Windows.Forms.Screen.FromHandle(Native.Handle(this)).Bounds;
            var scale = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
            _windowed = (WindowState, RestoreBounds, ResizeMode);
            (_wentFullOn, _backTo) = ((screen, scale), null);
            WindowState = WindowState.Normal;
            (Bar.Visibility, ResizeMode, WindowCornerPreference) = (Visibility.Collapsed, ResizeMode.NoResize, WindowCornerPreference.DoNotRound);
            StatusBar.Visibility = EnvStrip.Visibility = Visibility.Collapsed; // the whole monitor is the terminal's
            (Left, Top, Width, Height) = (screen.Left / scale, screen.Top / scale, screen.Width / scale, screen.Height / scale);
        }
        if (_windowed != null) ShowBar();
        else _bar?.Hide();
        Post(new { focus = true });
    }
}

/// <summary>
/// What the preparation before a connect (a VPN or command, the Azure VM started, the machine woken: see
/// <see cref="SessionManager.PrepareAsync"/>) needs of what is being connected: a remote desktop session or a terminal.
/// </summary>
public interface IConnecting
{
    Connection Connection { get; }
    /// <summary>What goes on, shown while waiting.</summary>
    string Message { set; }
    /// <summary>It will not connect, and why.</summary>
    void Halt(string message);
    void Close();
    /// <summary>The account it signs in with, its password still protected: a VPN without one of its own uses the same.</summary>
    (string? User, string? Domain, byte[]? Password) SignIn { get; }
}

/// <summary>Why an ssh ended: on its own, or for one of the reasons it names.</summary>
public enum SshEnd { Ended, Failed, Denied, KeyChanged, NotTrusted, NoHost, Refused, TimedOut, Lost, ForwardFailed }

/// <summary>Windows' own OpenSSH client and the command line for it.</summary>
static class Ssh
{
    /// <summary>ssh.exe (or scp.exe): the one that comes with Windows, else the first on the PATH; null when there is none.</summary>
    public static string? Program(string name = "ssh.exe")
    {
        var folders = new[] { Path.Combine(Environment.SystemDirectory, "OpenSSH") }
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        foreach (var folder in folders)
        {
            try
            {
                if (Path.Combine(folder, name) is var exe && File.Exists(exe)) return exe;
            }
            catch (ArgumentException) { } // a malformed PATH entry
        }
        return null;
    }

    /// <summary>
    /// "ssh -p port [-l user] -- host". Null when the host is no host name or address: it comes from the data (an import,
    /// a team's list), and "--" alone would not stop a name with spaces from being more than one argument.
    /// </summary>
    /// <summary>
    /// scp's arguments for copying <paramref name="files"/> (folders too: -r) to the home folder of the account on the
    /// server: "-P port -r -- file… [user@]host:". Null when the host is no host name or address.
    /// </summary>
    internal static List<string>? ScpArguments(string host, int port, string? user, IReadOnlyList<string> files, string? keyFile = null, string? jump = null,
        string? config = null, string? folder = null) =>
        ScpServer(host, port, user) is { } server && (folder == null || !folder.Any(char.IsControl))
            ? [.. ScpOptions(port, keyFile, jump, config), "-r", "--", .. files, server + (folder == null ? "" : folder.TrimEnd('/') + "/")] : null;

    /// <summary>The same for the way back: what is at <paramref name="path"/> on the server (a folder too) into <paramref name="folder"/> here.</summary>
    internal static List<string>? ScpDownloadArguments(string host, int port, string? user, string path, string folder, string? keyFile = null, string? jump = null,
        string? config = null) =>
        ScpServer(host, port, user) is { } server && path.Trim() is { Length: > 0 } from && !from.Any(char.IsControl)
            ? [.. ScpOptions(port, keyFile, jump, config), "-r", "--", server + from, folder] : null;

    /// <summary>"[user@]host:" as scp names the server's side; null when the host is no host name or address, or the user cannot be written so.</summary>
    static string? ScpServer(string host, int port, string? user)
    {
        if (!Store.TryParseAddress(host, out var parsed, out _) || parsed != host.Trim().Trim('[', ']') || port is < 1 or > 65535) return null;
        if (user != null && user.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch) || ch is '"' or ':' or '@')) return null;
        return (string.IsNullOrWhiteSpace(user) ? "" : user + "@") + (parsed.Contains(':') ? $"[{parsed}]" : parsed) + ":";
    }

    static string[] ScpOptions(int port, string? keyFile, string? jump, string? config) =>
    [
        .. config != null ? new[] { "-F", config } : [],
        "-P", port.ToString(System.Globalization.CultureInfo.InvariantCulture),
        .. keyFile != null ? new[] { "-i", keyFile, "-o", "IdentitiesOnly=yes" } : [], .. jump != null ? new[] { "-J", jump } : [],
    ];

    /// <summary>
    /// The server to go through, as ssh's -J takes it: "[user@]host:port". Null when the host is no host name or address
    /// or the user cannot be written so (a space, a comma, which would start another server of the chain).
    /// </summary>
    internal static string? JumpArgument(string host, int port, string? user)
    {
        if (!Store.TryParseAddress(host, out var parsed, out _) || parsed != host.Trim().Trim('[', ']') || port is < 1 or > 65535) return null;
        if (user != null && user.Any(ch => char.IsControl(ch) || char.IsWhiteSpace(ch) || ch is '"' or ':' or '@' or ',')) return null;
        return (string.IsNullOrWhiteSpace(user) ? "" : user + "@") + (parsed.Contains(':') ? $"[{parsed}]" : parsed) + ":" + port;
    }

    /// <summary>The user's and the PC's own ssh settings, where they are: a config file given to ssh replaces both.</summary>
    internal static List<string> OwnConfigs() =>
    [
        .. new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ssh", "ssh_config"),
        }.Where(File.Exists),
    ];

    /// <summary>
    /// A config file for one ssh: the server gone through (as that account, when one is named) signs in with
    /// <paramref name="keyFile"/> and no other key; then everything of <paramref name="includes"/>, for every host.
    /// </summary>
    internal static string JumpConfig(string host, string? user, string keyFile, IEnumerable<string> includes)
    {
        static string Quoted(string path) => "\"" + path.Replace('\\', '/') + "\"";
        var text = new StringBuilder("# Written by Sessionwright for one terminal, at every connect: the key of the server it goes through.\n");
        // A backslash (a domain's) doubled: ssh reads one as the start of an escape.
        text.Append(string.IsNullOrWhiteSpace(user) ? $"Host {host.Trim().Trim('[', ']')}\n" : $"Match host {host.Trim().Trim('[', ']')} user {user.Replace(@"\", @"\\")}\n");
        text.Append($"    IdentityFile {Quoted(keyFile)}\n    IdentitiesOnly yes\n");
        // After it, and for every host again: ssh's own settings, which the file given with -F would else replace.
        var own = includes.ToList();
        if (own.Count > 0) text.Append("Match all\n");
        foreach (var file in own) text.Append($"    Include {Quoted(file)}\n");
        return text.ToString();
    }

    const string HostOrAddress = @"(?:[A-Za-z0-9_.\-*]+|\[[0-9A-Fa-f:.]+\])";

    /// <summary>
    /// The ports to forward, as ssh's arguments ("-L", "5433:db:5432", …), from one a line: L or R with
    /// "[bind:]port:host:port", D with "[bind:]port". Null when a line is not understood; empty lines are none.
    /// </summary>
    internal static List<string>? Forwards(string? lines)
    {
        var arguments = new List<string>();
        foreach (var line in (lines ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var m = Regex.Match(line, @"^-?(?<kind>[LRDlrd])\s*(?<spec>\S+)$", RegexOptions.CultureInvariant);
            if (!m.Success) return null;
            var (kind, spec) = (m.Groups["kind"].Value.ToUpperInvariant(), m.Groups["spec"].Value);
            var shape = kind == "D" ? $@"^(?:{HostOrAddress}:)?(?<p>\d{{1,5}})$" : $@"^(?:{HostOrAddress}:)?(?<p>\d{{1,5}}):{HostOrAddress}:(?<q>\d{{1,5}})$";
            var parts = Regex.Match(spec, shape, RegexOptions.CultureInvariant);
            if (!parts.Success || new[] { parts.Groups["p"], parts.Groups["q"] }.Any(g => g.Success && int.Parse(g.Value) is < 1 or > 65535)) return null;
            arguments.AddRange(["-" + kind, spec]);
        }
        return arguments;
    }

    /// <summary>
    /// ssh asks for the password of an account on <paramref name="host"/> ("user@host's password:", or "(user@host)
    /// Password:" when the server asks itself). Another host's question, a jump host's from ~/.ssh/config, is not it: the
    /// connection's saved password is not that machine's.
    /// </summary>
    internal static bool AsksPasswordOf(string question, string host) =>
        host.Trim().Trim('[', ']') is { Length: > 0 } name
        && Regex.IsMatch(question, $@"@{Regex.Escape(name)}['\)].*password:\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>
    /// A password question names <paramref name="account"/> ("account@host's password:", "(account@host) Password:"): by
    /// its whole name, which may have a space or a domain in it, and not as the end of a longer one.
    /// </summary>
    internal static bool AsksAbout(string question, string account) =>
        Regex.IsMatch(question, $@"(^|[\s(]){Regex.Escape(account.TrimEnd('\\'))}@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The account a password question is about ("user@host's password:"), or null.</summary>
    internal static string? AccountAsked(string question) =>
        Regex.Match(question, @"\(?([^@\s(']+)@", RegexOptions.CultureInvariant) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>
    /// OpenSSH's question about a server it has not seen ("The authenticity of host 'h (1.2.3.4)' can't be established.
    /// ED25519 key fingerprint is SHA256:…"), taken apart; null when it is worded another way.
    /// </summary>
    internal static HostKeyQuestion? ParseHostKey(string question)
    {
        var host = Regex.Match(question, @"host '([^']+)'", RegexOptions.CultureInvariant);
        var key = Regex.Match(question, @"(\S+) key fingerprint is (\S+?)\.?(\s|$)", RegexOptions.CultureInvariant);
        return host.Success && key.Success ? new HostKeyQuestion(host.Groups[1].Value, key.Groups[1].Value, key.Groups[2].Value) : null;
    }

    /// <summary>Why ssh ended, from its exit code and what it printed last (its own English words).</summary>
    internal static SshEnd Explain(string output, int code)
    {
        if (code == 0) return SshEnd.Ended;
        // ssh's own last lines, worded as ssh words them: what ran in the session printed above them, and may have said
        // "Permission denied" or "closed" about something of its own.
        var last = Lines(output).TakeLast(8).ToList();
        bool Said(string pattern) => last.Any(l => Regex.IsMatch(l, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        // The shell ended by itself and ssh hands on the status of its last command: an end like any other.
        if (Said(@"^Connection to .+ closed\.$")) return SshEnd.Ended;
        return Said("Host key verification failed") ? output.Contains("REMOTE HOST IDENTIFICATION HAS CHANGED", StringComparison.OrdinalIgnoreCase) ? SshEnd.KeyChanged : SshEnd.NotTrusted
            : Said(@"^.+@.+: Permission denied \(") || Said("Too many authentication failures") ? SshEnd.Denied
            : Said("^ssh: Could not resolve hostname") ? SshEnd.NoHost
            : Said("^ssh: connect to host .+: Connection refused") ? SshEnd.Refused
            : Said("^ssh: connect to host .+: .*(timed out|No route to host|Network is unreachable)") || Said("^Connection timed out") ? SshEnd.TimedOut
            : Said("Could not request local forwarding") || Said("remote port forwarding failed") || Said("cannot listen to port")
              || Said(@"^bind .+: Address already in use") ? SshEnd.ForwardFailed
            : Said("Connection reset") || Said("closed by remote host") || Said("Broken pipe") || Said("^Timeout, server .+ not responding") ? SshEnd.Lost
            : SshEnd.Failed;
    }

    /// <summary>One argument of a command line, quoted as Windows programs take theirs apart (CommandLineToArgvW).</summary>
    internal static string Quote(string argument)
    {
        if (argument.Length > 0 && !argument.Any(c => char.IsWhiteSpace(c) || c == '"')) return argument;
        var quoted = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }
            // Backslashes count as themselves except before a quote, where each needs one more, and the quote one too.
            quoted.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        return quoted.Append('\\', slashes * 2).Append('"').ToString();
    }

    const string Sequences = @"\x1b\][^\x07\x1b]*(?:\x07|\x1b\\)?|\x1b\[[0-?]*[ -/]*[@-~]|\x1b[ -/]*[0-~]";

    static IEnumerable<string> Lines(string output) =>
        Regex.Replace(output, Sequences, "").Split('\r', '\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    static readonly Regex Meter = new(@"^(?<name>.+?)\s+(?<percent>\d{1,3})%(\s|$)", RegexOptions.Compiled);

    /// <summary>How far scp says a file is ("report.pdf   45%  512KB  1.2MB/s  00:01 ETA"), from what it last printed; null when it says nothing of the kind.</summary>
    internal static (string Name, int Percent)? ScpProgress(string output) =>
        Lines(output).Select(l => Meter.Match(l)).LastOrDefault(m => m.Success) is { } m
            ? (m.Groups["name"].Value, Math.Min(100, int.Parse(m.Groups["percent"].Value))) : null;

    /// <summary>
    /// Why scp failed: its last words that are not its meter, without its own path in front of them, and rather the
    /// reason ("Permission denied") than the "failed to upload" that follows it.
    /// </summary>
    internal static string ScpError(string output)
    {
        var said = Lines(output).Where(l => !Meter.IsMatch(l)).Select(l => Regex.Replace(l, @"^.*?\bscp(\.exe)?: ", "", RegexOptions.IgnoreCase)).ToList();
        return said.LastOrDefault(l => !l.StartsWith("failed to upload", StringComparison.OrdinalIgnoreCase)) ?? said.LastOrDefault() ?? "";
    }

    /// <summary>
    /// Whether what a console printed has anything to read in it: its own first words are only control sequences (clear
    /// the screen, the title), which show nothing.
    /// </summary>
    internal static bool Visible(string output) =>
        Regex.Replace(output, Sequences, "").Any(c => !char.IsWhiteSpace(c) && !char.IsControl(c));

    /// <summary>
    /// What the shell calls itself, fit for a window's title: one line without control characters, not too long; null
    /// when it says nothing, or when it is only the console's own first title (the path of ssh.exe).
    /// </summary>
    internal static string? ShellTitle(string? raw)
    {
        var title = new string([.. (raw ?? "").Where(c => !char.IsControl(c))]).Trim();
        if (title.Length == 0 || title.Contains("ssh.exe", StringComparison.OrdinalIgnoreCase)) return null;
        return title.Length > 70 ? title[..70] + "…" : title;
    }

    /// <summary>The lines a pasted text has for a shell: what ends in a line break runs, a last line without one waits.</summary>
    internal static List<string> PasteLines(string text) =>
        [.. text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n').Split('\n')];

    /// <summary>The first lines of a paste, each cut short, for the question before it: enough to recognize it.</summary>
    internal static string PastePreview(IReadOnlyList<string> lines)
    {
        var shown = lines.Take(6).Select(l => l.Length > 90 ? l[..90] + "…" : l);
        return string.Join("\n", shown) + (lines.Count > 6 ? "\n…" : "");
    }

    /// <summary>
    /// The key file a connection names, as ssh takes it: %VARIABLES% and a leading ~ filled in, quotes around it dropped;
    /// null when none is named.
    /// </summary>
    internal static string? KeyPath(string? named)
    {
        var path = new string([.. (named ?? "").Where(c => !char.IsControl(c) && c != '"')]).Trim();
        if (path.Length == 0) return null;
        if (path == "~" || path.StartsWith("~/") || path.StartsWith("~\\"))
            path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
        return Environment.ExpandEnvironmentVariables(path);
    }

    internal static string? CommandLine(string program, string host, int port, string? user, string? keyFile = null, string? jump = null,
        IReadOnlyList<string>? forwards = null, string? config = null)
    {
        if (!Store.TryParseAddress(host, out var parsed, out _) || parsed != host.Trim().Trim('[', ']') || port is < 1 or > 65535) return null;
        if (user != null && user.Any(ch => char.IsControl(ch) || ch == '"')) return null;
        // An idle session is kept from being dropped by a firewall on the way, and a lost one is noticed.
        var command = new StringBuilder($"\"{program}\"{(config != null ? $" -F {Quote(config)}" : "")} -p {port} -o ServerAliveInterval=30");
        // This key and no other: with many keys in the agent a server gives up before the right one is tried.
        if (keyFile != null) command.Append($" -i {Quote(keyFile)} -o IdentitiesOnly=yes");
        if (jump != null) command.Append($" -J {Quote(jump)}");
        // A port that cannot be opened (taken already) ends the connection with ssh's reason: it would else go on
        // without it, and the count under the terminal would name a forward that is not there.
        if (forwards is { Count: > 0 }) command.Append(" -o ExitOnForwardFailure=yes");
        foreach (var argument in forwards ?? []) command.Append(' ').Append(Quote(argument));
        if (!string.IsNullOrWhiteSpace(user)) command.Append($" -l \"{user.TrimEnd('\\')}\"");
        return command.Append($" -- {parsed}").ToString();
    }
}
