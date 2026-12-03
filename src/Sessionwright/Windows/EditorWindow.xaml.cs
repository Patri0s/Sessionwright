using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Wpf.Ui.Controls;

namespace Sessionwright;

public partial class EditorWindow : FluentWindow
{
    bool _notesLocked, _askingForNotes;
    readonly Node _node;
    string? _color;
    AzureVmLink? _vm;
    static Store Store => App.Store;

    // Environment colors: production red, test orange, and so on (the meaning is up to the user). Equally strong, so
    // each reads on the dark and the light theme; any other color through the picker at the end.
    static readonly (string? Hex, string Key)[] Palette =
    [
        (null, "ColorNone"), ("#E5534B", "ColorRed"), ("#E8833A", "ColorOrange"), ("#D29922", "ColorYellow"), ("#8CBF26", "ColorLime"),
        ("#2EA043", "ColorGreen"), ("#1B998B", "ColorTeal"), ("#39A9DB", "ColorCyan"), ("#3B82F6", "ColorBlue"), ("#6E6CF0", "ColorIndigo"),
        ("#A371F7", "ColorPurple"), ("#DB61A2", "ColorPink"), ("#A1745A", "ColorBrown"), ("#8B949E", "ColorGray"),
    ];

    RadioButton? _customSwatch;

    static bool SameColor(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static string? PaletteName(string? hex) => Palette.FirstOrDefault(p => p.Hex != null && SameColor(p.Hex, hex)).Key is { } key ? Loc.Get(key) : null;

    public EditorWindow(Node node, bool isNew)
    {
        InitializeComponent();
        Native.HideUntilRendered(this);
        Dialog.FitToScreen(this);
        _node = node;
        var isConnection = node is Connection;
        Title = Bar.Title = Loc.Get((isNew, isConnection) switch
        {
            (true, true) => "NewConnection",
            (true, false) => "NewGroup",
            (false, true) => "EditConnection",
            _ => "EditGroup",
        });
        ConnectionFields.Visibility = TagsFields.Visibility = VmFields.Visibility = isConnection ? Visibility.Visible : Visibility.Collapsed;
        AzureTabHint.Visibility = isConnection ? Visibility.Collapsed : Visibility.Visible; // a group's apply to its connections with a VM

        SourceFields.Visibility = isConnection ? Visibility.Collapsed : Visibility.Visible;
        // Azure shows for those who use it: an account in Settings, or something of Azure's already set on this item.
        var azure = Store.Data.Settings.AzureAccounts.Count > 0 || node is Connection { AzureVm: not null } or Group { AzureSync: not null }
                    || node.AutoStart != null || node.ShutDownVmAfter != null;
        if (!azure) Tabs.Items.Remove(AzureTab);
        SourceBox.ItemsSource = new[] { new Choice("own", Loc.Get("GroupSourceOwn")), new Choice("azure", Loc.Get("GroupSourceAzure")), new Choice("shared", Loc.Get("GroupSourceShared")) }
            .Where(c => azure || (string)c.Value! != "azure").ToList();
        Choice.Select(SourceBox, node is Group { SharedList: not null } ? "shared" : node is Group { AzureSync: not null } ? "azure" : "own");
        ShowSource();
        SharedListBox.Text = (node as Group)?.SharedList ?? "";
        if (node is Group group) LoadSync(group.AzureSync);

        NameBox.Text = node.Name;
        // Sealed with the master password and that not entered: the notes are not there to show, or to overwrite.
        if (node.SealedNotes != null && !MasterPassword.TryOpenNotes(App.Store.Data)) LockNotes();
        NotesBox.GotKeyboardFocus += NotesBox_GotKeyboardFocus;
        NotesBox.Text = node.Notes ?? "";
        foreach (var link in node.Links ?? []) AddLinkRow(link);
        // The template previews follow the connection's name and host as they are typed.
        NameBox.TextChanged += (_, _) => UpdateLinkPreviews();
        HostBox.TextChanged += (_, _) => UpdateLinkPreviews();
        if (node is Connection c)
        {
            HostBox.Text = c.Host;
            PortBox.Text = c.Port.ToString();
            ProtocolBox.ItemsSource = new List<Choice> { new(ConnectionProtocol.Rdp, "RDP"), new(ConnectionProtocol.Ssh, "SSH") };
            Choice.Select(ProtocolBox, c.Protocol);
            SshUserBox.Text = c.SshUser ?? "";
            SshKeyBox.Text = c.SshKeyFile ?? "";
            // Through which other SSH connection, if any: one that is gone meanwhile reads as none.
            SshJumpBox.ItemsSource = new[] { new Choice(Guid.Empty, Loc.Get("SshJumpNone")) }.Concat(Store.Data.Connections
                .Where(o => o.Protocol == ConnectionProtocol.Ssh && o != c).OrderBy(o => o.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(o => new Choice(o.Id, $"{o.Title}  ({o.Address})"))).ToList();
            Choice.Select(SshJumpBox, c.SshJumpId ?? Guid.Empty);
            if (SshJumpBox.SelectedIndex < 0) SshJumpBox.SelectedIndex = 0;
            SshForwardsBox.Text = (c.SshForwards ?? "").Replace("\n", Environment.NewLine);
            ShowProtocolFields();
            TagsBox.Text = c.Tags ?? "";
            MacBox.Text = c.Mac ?? "";
            _vm = c.AzureVm?.Clone();
        }
        ShowVm();

        var parents = Store.Data.Groups
            .Where(g => Store.CanMove(node, g))
            .Select(g => new Choice(g, string.Join(" / ", Store.Ancestors(g).Reverse().Select(a => a.Name).Append(g.Name))))
            .OrderBy(x => x.Text, Store.NaturalOrder)
            .Prepend(new Choice(null, Loc.Get("RootGroup")))
            .ToList();
        ParentBox.ItemsSource = parents;
        ParentBox.SelectedItem = parents.FirstOrDefault(p => (p.Value as Group)?.Id == node.ParentId) ?? parents[0];

        LoadCredentials(Store.Data.Credentials.FirstOrDefault(x => x.Id == node.CredentialId));

        AutoStartBox.ItemsSource = new[]
        {
            new Choice(null, Loc.Get("AutoStartInherit")),
            new Choice(AutoStartDays.Off, Loc.Get("AutoStartOff")),
            new Choice(AutoStartDays.Weekdays, Loc.Get("AutoStartWeekdays")),
            new Choice(AutoStartDays.Daily, Loc.Get("AutoStartDaily")),
        };
        Choice.Select(AutoStartBox, node.AutoStart?.Days);
        AutoStartTimeBox.Text = node.AutoStart?.Time ?? "08:00";

        ShutDownAfterBox.ItemsSource = new[]
        {
            new Choice(null, Loc.Get("AutoStartInherit")),
            new Choice(true, Loc.Get("ShutDownAfterYes")),
            new Choice(false, Loc.Get("ShutDownAfterNo")),
        };
        Choice.Select(ShutDownAfterBox, node.ShutDownVmAfter);

        BeforeConnectBox.ItemsSource = new[]
        {
            new Choice(null, Loc.Get("AutoStartInherit")),
            new Choice(VpnMode, Loc.Get("BeforeConnectVpn")),
            new Choice(CommandMode, Loc.Get("BeforeConnectRun")),
            new Choice(NoneMode, Loc.Get("BeforeConnectNone")),
        };
        Choice.Select(BeforeConnectBox, node.BeforeConnect switch
        {
            null => null,
            { Vpn.Length: > 0 } => VpnMode,
            { Command.Length: > 0 } => CommandMode,
            _ => NoneMode,
        });
        VpnBox.ItemsSource = WindowsVpn.Entries().Select(v => v.Name).ToList();
        VpnBox.Text = node.BeforeConnect?.Vpn ?? "";
        VpnCredentialBox.ItemsSource = Store.Data.Credentials.OrderBy(x => x.Name, Store.NaturalOrder)
            .Select(x => new Choice(x.Id, x.ToString())).Prepend(new Choice(null, Loc.Get("VpnSameAsConnection"))).ToList();
        Choice.Select(VpnCredentialBox, node.BeforeConnect?.VpnCredentialId);
        BeforeConnectCommandBox.Text = node.BeforeConnect?.Command ?? "";
        BeforeConnectWaitBox.Text = (node.BeforeConnect?.WaitMinutes ?? new BeforeConnect().WaitMinutes).ToString(System.Globalization.CultureInfo.CurrentCulture);

        InheritBox.IsChecked = node.Rdp == null;
        var inherited = Store.Ancestors(node).Select(g => g.Rdp).FirstOrDefault(r => r != null) ?? Store.Data.Settings.Rdp;
        Options.Load(node.Rdp ?? inherited);
        Options.IsEnabled = node.Rdp != null;

        _color = node.Color;
        BuildPalette();
        UpdateInherited();

        Loaded += (_, _) =>
        {
            FitToTabs();
            (isConnection ? HostBox : NameBox).Focus();
            _loaded = Snapshot();
        };
        // Esc, Cancel or the close button with something changed: asked first, a filled-in form is not lost to one key.
        Closing += (_, e) =>
        {
            if (DialogResult == true || _loaded == null || Snapshot() == _loaded) return;
            e.Cancel = !Dialog.Confirm(this, Loc.Get("ConfirmDiscard"), Loc.Get("Discard"), DialogKind.Warning, cancelText: Loc.Get("KeepEditing"));
        };
    }

    string? _loaded;

    /// <summary>Everything the form holds, as text: differs from the one taken on load once anything was changed.</summary>
    void LockNotes() => (_notesLocked, NotesBox.IsEnabled, NotesBox.PlaceholderText) = (true, false, Loc.Get("NotesLocked"));

    // With notes encrypted, one typed without the key could only be saved in plain: asked once the notes are entered,
    // not at every open of the editor. The guard: the prompt hands the focus back while it is still being answered.
    void NotesBox_GotKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        if (_notesLocked || _askingForNotes || App.Store.Data.Settings.Master is not { Notes: true } master) return;
        _askingForNotes = true;
        try { if (!MasterPassword.Ensure(master)) LockNotes(); }
        finally { _askingForNotes = false; }
    }

    // The other protocol's usual port, unless the user gave one of their own.
    void ProtocolBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (e.RemovedItems is [Choice { Value: ConnectionProtocol was }] && Choice.Get(ProtocolBox) is ConnectionProtocol now
            && PortBox.Text.Trim() == Connection.DefaultPort(was).ToString())
            PortBox.Text = Connection.DefaultPort(now).ToString();
        ShowProtocolFields();
    }

    // A terminal has no remote desktop settings: their tab goes, and the field for its own account comes. The SSH tab
    // stays for a remote desktop, for the connection it is tunnelled through, without the ports a terminal forwards.
    void ShowProtocolFields()
    {
        var ssh = Choice.Get(ProtocolBox) is ConnectionProtocol.Ssh;
        SshFields.Visibility = ssh ? Visibility.Visible : Visibility.Collapsed;
        RdpTab.Visibility = ssh ? Visibility.Collapsed : Visibility.Visible;
        SshForwardsFields.Visibility = ssh ? Visibility.Visible : Visibility.Collapsed;
        SshJumpHintText.Text = Loc.Get(ssh ? "SshJumpHint" : "TunnelHint");
    }

    string Snapshot() => string.Join("\u001f", NameBox.Text, HostBox.Text, PortBox.Text, ProtocolBox.SelectedIndex, SshUserBox.Text, SshKeyBox.Text, SshJumpBox.SelectedIndex, SshForwardsBox.Text, TagsBox.Text, MacBox.Text, NotesBox.Text,
        string.Join("\u001e", _links.Select(r => $"{r.Name.Text}\u001d{r.Url.Text}")),
        (Choice.Get(ParentBox) as Group)?.Id, (Choice.Get(CredentialBox) as Credential)?.Id,
        Choice.Get(AutoStartBox), AutoStartTimeBox.Text, Choice.Get(ShutDownAfterBox), InheritBox.IsChecked, _color,
        Choice.Get(BeforeConnectBox), BeforeConnectCommandBox.Text, BeforeConnectWaitBox.Text, VpnBox.Text, Choice.Get(VpnCredentialBox),
        (Choice.Get(SyncSubscriptionBox) as AzureSyncRule)?.SubscriptionId, SyncGroupBox.Text, SyncTagBox.Text, Choice.Get(SyncAddressBox),
        SharedListBox.Text, Choice.Get(SourceBox),
        InheritBox.IsChecked == true ? "" : System.Text.Json.JsonSerializer.Serialize(Options.Read()),
        _vm is { } vm ? Machines.Key(vm) : "");

    void LoadCredentials(Credential? selected)
    {
        var items = Store.Data.Credentials
            .OrderBy(x => x.Name, Store.NaturalOrder)
            .Select(x => new Choice(x, x.ToString()))
            .Prepend(new Choice(null, Loc.Get("InheritCredential")))
            .ToList();
        CredentialBox.ItemsSource = items;
        Choice.Select(CredentialBox, selected);
    }

    // A private key: where OpenSSH keeps them, when that folder is there.
    void SshKeyBrowse_Click(object sender, RoutedEventArgs e)
    {
        var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Loc.Get("SshKeyFile"), CheckFileExists = true };
        if (System.IO.Directory.Exists(folder)) dialog.InitialDirectory = folder;
        if (dialog.ShowDialog(this) == true) SshKeyBox.Text = dialog.FileName;
    }

    void ManageCredentials_Click(object sender, RoutedEventArgs e)
    {
        var current = Choice.Get(CredentialBox) as Credential;
        new CredentialsWindow(current) { Owner = this }.ShowDialog();
        LoadCredentials(Store.Data.Credentials.Contains(current!) ? current : null);
    }

    void InheritBox_Changed(object sender, RoutedEventArgs e)
    {
        Options.IsEnabled = InheritBox.IsChecked != true;
        UpdateInherited();
    }

    void ParentBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateInherited();
    void CredentialBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateInherited();

    void AutoStartBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateInherited();
    void BeforeConnectBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateInherited();
    const string VpnMode = NodeForm.VpnMode, CommandMode = NodeForm.CommandMode, NoneMode = NodeForm.NoneMode;

    void BrowseSharedList_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = Loc.Get("ExportFilter") };
        if (dialog.ShowDialog(this) == true) SharedListBox.Text = dialog.FileName;
    }

    // ---------- Azure sync (a group's) ----------

    /// <summary>
    /// The subscriptions to choose from are those of the machines list (every signed-in account's), which takes a few
    /// seconds the first time: the saved rule's shows at once, the rest when the list is in.
    /// </summary>
    string Source => _node is Group ? Choice.Get(SourceBox) as string ?? "own" : "own";

    void ShowSource()
    {
        SyncFields.Visibility = Source == "azure" ? Visibility.Visible : Visibility.Collapsed;
        SharedFields.Visibility = Source == "shared" ? Visibility.Visible : Visibility.Collapsed;
    }

    void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSource();

    async void LoadSync(AzureSyncRule? rule)
    {
        SyncAddressBox.ItemsSource = new[] { new Choice(false, Loc.Get("AzureSyncPublic")), new Choice(true, Loc.Get("AzureSyncPrivate")) };
        Choice.Select(SyncAddressBox, rule?.PrivateAddress ?? false);
        SyncGroupBox.Text = rule?.ResourceGroup ?? "";
        SyncTagBox.Text = rule?.Tag ?? "";
        FillSubscriptions([], rule);
        if (Store.Data.Settings.AzureAccounts.Count == 0) return;
        // Asked of Azure directly (accounts, their directories, their subscriptions): quicker than the machines list
        // and complete without it.
        SetSyncStatus(Loc.Get("AzureSyncLoading"));
        var subscriptions = await AzureVms.SubscriptionsAsync();
        if (!IsLoaded && !IsVisible && _loaded != null) return; // closed meanwhile
        var unchanged = _loaded != null && Snapshot() == _loaded;
        FillSubscriptions(subscriptions, Choice.Get(SyncSubscriptionBox) as AzureSyncRule ?? rule);
        if (unchanged) _loaded = Snapshot(); // the list arriving is not an edit
        SetSyncStatus(subscriptions.Count == 0 ? Loc.Get("AzureSyncNoSubscriptions") : "");
    }

    void SetSyncStatus(string text)
    {
        SyncStatus.Text = text;
        SyncStatus.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void FillSubscriptions(List<AzureSyncRule> listed, AzureSyncRule? selected)
    {
        listed = [.. listed];
        if (selected != null && !listed.Any(s => string.Equals(s.SubscriptionId, selected.SubscriptionId, StringComparison.OrdinalIgnoreCase))) listed.Add(selected);
        SyncSubscriptionBox.ItemsSource = listed.OrderBy(s => s.SubscriptionName, Store.NaturalOrder)
            .Select(s => new Choice(s, s.SubscriptionName.Length > 0 ? s.SubscriptionName : s.SubscriptionId))
            .Prepend(new Choice(null, Loc.Get("AzureSyncOff"))).ToList();
        SyncSubscriptionBox.SelectedItem = SyncSubscriptionBox.Items.OfType<Choice>().FirstOrDefault(c => c.Value is AzureSyncRule s && selected != null
            && string.Equals(s.SubscriptionId, selected.SubscriptionId, StringComparison.OrdinalIgnoreCase)) ?? SyncSubscriptionBox.Items[0];
    }

    // The subscription's resource groups, asked of Azure when it is picked; typing a name works meanwhile and without.
    async void SyncSubscriptionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var subscription = Choice.Get(SyncSubscriptionBox) as AzureSyncRule;
        SyncDetails.Visibility = subscription != null ? Visibility.Visible : Visibility.Collapsed;
        if (subscription == null) return;
        List<string> groups;
        try { groups = await AzureVms.ResourceGroupsAsync(subscription); }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.Text.Json.JsonException or AzureSignInRequiredException or TaskCanceledException)
        {
            Log.Info($"Azure: resource groups of {subscription.SubscriptionName} unavailable: {ex.Message}");
            return;
        }
        if (Choice.Get(SyncSubscriptionBox) != subscription) return; // another one was picked meanwhile
        var unchanged = _loaded != null && Snapshot() == _loaded;
        var typed = SyncGroupBox.Text;
        SyncGroupBox.ItemsSource = groups.OrderBy(g => g, Store.NaturalOrder).ToList();
        SyncGroupBox.Text = typed;
        if (unchanged) _loaded = Snapshot();
    }

    AzureSyncRule? ReadSync()
    {
        if (Source != "azure" || Choice.Get(SyncSubscriptionBox) is not AzureSyncRule subscription) return null;
        var rule = subscription.Clone();
        (rule.ResourceGroup, rule.Tag, rule.PrivateAddress) = (SyncGroupBox.Text.Trim(), SyncTagBox.Text.Trim(), Choice.Get(SyncAddressBox) is true);
        return rule;
    }

    // Built once: picking a swatch only checks it (the group unchecks the others). Only the checked swatch is a tab
    // stop, the arrows move between them. A color from outside the palette has a swatch of its own before the "+".
    void BuildPalette()
    {
        foreach (var (hex, key) in Palette) ColorPanel.Children.Add(Swatch(hex, Loc.Get(key)));
        var add = new System.Windows.Controls.Button { Style = (Style)FindResource("AddSwatch"), ToolTip = Loc.Get("ColorCustomPick") };
        AutomationProperties.SetName(add, Loc.Get("ColorCustomPick"));
        add.Click += (_, _) => PickCustomColor();
        ColorPanel.Children.Add(add);
        if (_color != null && PaletteName(_color) == null) ShowCustom(_color);
        var swatches = ColorPanel.Children.OfType<RadioButton>().ToList();
        var stop = swatches.FirstOrDefault(s => s.IsChecked == true) ?? swatches[0];
        foreach (var s in swatches) s.IsTabStop = s == stop;
    }

    RadioButton Swatch(string? hex, string name)
    {
        var swatch = new RadioButton
        {
            Style = (Style)FindResource("Swatch"), GroupName = "EnvironmentColor", Tag = hex, IsChecked = SameColor(hex, _color),
        };
        Paint(swatch, hex, name);
        // "No color": a struck-through empty circle.
        if (hex == null)
        {
            var line = new Line { X1 = 6, Y1 = 16, X2 = 16, Y2 = 6, StrokeThickness = 1.5 };
            line.SetResourceReference(Shape.StrokeProperty, "TextFillColorSecondaryBrush");
            swatch.Content = new Canvas { Width = 22, Height = 22, Children = { line } };
        }
        swatch.Checked += (_, _) =>
        {
            foreach (var other in ColorPanel.Children.OfType<RadioButton>()) other.IsTabStop = other == swatch;
            _color = swatch.Tag as string;
            UpdateInherited();
        };
        return swatch;
    }

    static void Paint(RadioButton swatch, string? hex, string name)
    {
        swatch.Tag = hex;
        swatch.Background = hex == null ? Brushes.Transparent
            : (Brush)new HexBrushConverter().Convert(hex, typeof(Brush), null, System.Globalization.CultureInfo.InvariantCulture);
        swatch.ToolTip = name;
        AutomationProperties.SetName(swatch, name);
    }

    /// <summary>A color of the user's own: its swatch before the "+", checked.</summary>
    void ShowCustom(string hex)
    {
        var name = Loc.Format("ColorCustomNamed", hex);
        if (_customSwatch == null)
        {
            _customSwatch = Swatch(hex, name);
            ColorPanel.Children.Insert(ColorPanel.Children.Count - 1, _customSwatch);
        }
        else Paint(_customSwatch, hex, name);
        _customSwatch.IsChecked = false; // checked again below: the Checked handler takes the new color
        _customSwatch.IsChecked = true;
    }

    // The app's own color picker, from the color chosen now (the recent ones it keeps are saved with the connection).
    void PickCustomColor()
    {
        if (ColorPickerWindow.Pick(this, _color) is not { } hex) return;
        if (ColorPanel.Children.OfType<RadioButton>().FirstOrDefault(s => s != _customSwatch && SameColor(s.Tag as string, hex)) is { } same) same.IsChecked = true;
        else ShowCustom(hex);
    }

    /// <summary>Under each "inherit" choice: the value it gives and where it comes from (group or global settings).</summary>
    void UpdateInherited()
    {
        if (!IsInitialized || ParentBox.SelectedItem == null) return;
        var parent = Choice.Get(ParentBox) as Group;
        string From(Group? source, string what) => source == null ? what : Loc.Format("InheritedFrom", source.Name, what);

        var (colorSource, color) = Store.Inherited(parent, n => n.Color);
        var colorName = color == null ? null : PaletteName(color) ?? Loc.Format("ColorCustomNamed", color);
        ColorInherited.Text = _color != null ? "" : color == null ? Loc.Get("InheritedNoColor") : From(colorSource, colorName!);

        // The links of the groups above it, opened from it too.
        var groups = parent == null ? [] : new[] { parent }.Concat(Store.Ancestors(parent)).ToList();
        var inherited = groups.SelectMany(g => (g.Links ?? []).Select(l => $"{Links.NameOf(l)} ({g.Name})")).ToList();
        LinksInherited.Text = inherited.Count > 0 ? Loc.Format("LinksInheritedList", string.Join(", ", inherited)) : "";
        LinksInherited.Visibility = inherited.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var (credSource, credId) = Store.Inherited(parent, n => n.CredentialId?.ToString());
        var credential = Store.Data.Credentials.FirstOrDefault(c => c.Id.ToString() == credId);
        CredentialInherited.Text = Choice.Get(CredentialBox) != null ? ""
            : credential == null ? Loc.Get("InheritedNoCredential") : From(credSource, credential.ToString());

        var days = Choice.Get(AutoStartBox) as AutoStartDays?;
        AutoStartTimeBox.IsEnabled = days is AutoStartDays.Weekdays or AutoStartDays.Daily;
        var (startSource, start) = Store.Inherited(parent, n => n.AutoStart);
        AutoStartInherited.Text = string.Join(" ", new[]
        {
            days != null ? null : start == null ? Loc.Get("InheritedNoAutoStart") : From(startSource, start.ToString()),
            // It starts Azure VMs: a connection without one is not affected (a group's applies to the linked ones).
            _node is Connection && _vm == null && days is AutoStartDays.Weekdays or AutoStartDays.Daily ? Loc.Get("AutoStartNeedsVm") : null,
        }.OfType<string>());

        var (afterSource, after) = Store.Inherited(parent, n => n.ShutDownVmAfter?.ToString());
        ShutDownAfterInherited.Text = Choice.Get(ShutDownAfterBox) != null ? ""
            : after == null ? Loc.Get("InheritedNoShutDownAfter")
            : From(afterSource, Loc.Get(after == bool.TrueString ? "ShutDownAfterYes" : "ShutDownAfterNo"));

        var mode = Choice.Get(BeforeConnectBox) as string;
        BeforeConnectFields.Visibility = mode == CommandMode ? Visibility.Visible : Visibility.Collapsed;
        VpnFields.Visibility = mode == VpnMode ? Visibility.Visible : Visibility.Collapsed;
        BeforeConnectWaitPanel.Visibility = mode is CommandMode or VpnMode ? Visibility.Visible : Visibility.Collapsed;
        var (beforeSource, before) = Store.Inherited(parent, n => n.BeforeConnect);
        BeforeConnectInherited.Text = Choice.Get(BeforeConnectBox) != null ? ""
            : before is not { IsSet: true } ? Loc.Get("InheritedNoBeforeConnect")
            : From(beforeSource, string.IsNullOrEmpty(before.Vpn) ? before.Command : Loc.Format("VpnInherited", before.Vpn));

        var (rdpSource, rdp) = Store.Inherited(parent, n => n.Rdp);
        RdpInherited.Text = InheritBox.IsChecked != true ? "" : rdpSource == null ? Loc.Get("InheritedGlobal") : Loc.Format("InheritedFromGroup", rdpSource.Name);
        foreach (var caption in new[] { ColorInherited, CredentialInherited, RdpInherited, AutoStartInherited, ShutDownAfterInherited, BeforeConnectInherited })
            caption.Visibility = caption.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (InheritBox.IsChecked == true) Options.Load(rdp ?? Store.Data.Settings.Rdp); // what the connection will actually use
    }

    // Pasting "host:port" (multi-char insert) or leaving the field moves the port into the port box.
    // Not done per keystroke: typing "host:3" would otherwise split before the port is complete.
    void HostBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (e.Changes.Any(c => c.AddedLength > 1)) Dispatcher.BeginInvoke(SplitPort);
    }

    void HostBox_LostFocus(object sender, RoutedEventArgs e) => SplitPort();

    void SplitPort()
    {
        var text = HostBox.Text.Trim();
        if (!Store.TryParseAddress(text, out var host, out var port) || host == text.Trim('[', ']')) return;
        PortBox.Text = port.ToString();
        HostBox.Text = host;
        HostBox.CaretIndex = host.Length;
    }

    void Field_Changed(object sender, RoutedEventArgs e) => ErrorText.Text = "";

    /// <summary>
    /// As tall as its tallest tab, within the screen: no scroll bar where everything fits, for a new connection as for an
    /// edited one (a fixed height left one of them just over). Measured before the first frame (the window is cloaked).
    /// </summary>
void MoreInfo_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is UIElement more)
            more.Visibility = more.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    void FitToTabs()
    {
        var most = double.NaN;
        foreach (TabItem tab in Tabs.Items)
        {
            Tabs.SelectedItem = tab;
            UpdateLayout();
            if (tab.Content is ScrollViewer sv) most = double.IsNaN(most) ? sv.ExtentHeight - sv.ViewportHeight : Math.Max(most, sv.ExtentHeight - sv.ViewportHeight);
        }
        Tabs.SelectedIndex = 0;
        if (double.IsNaN(most)) return;
        var area = System.Windows.Forms.Screen.FromHandle(Native.Handle(this)).WorkingArea;
        var maxHeight = area.Height * 96.0 / Native.DpiOf(this) * 0.92;
        var height = Math.Clamp(ActualHeight + most, MinHeight, Math.Max(MinHeight, maxHeight));
        Top -= (height - ActualHeight) / 2; // stays centered over the main window
        Height = height;
    }

    // On the field's tab, once that tab's content is there. Focus first: leaving the host box splits "host:port", and
    // that edit would clear the message.
    void Fail(Control field, string message)
    {
        for (DependencyObject? d = field; d != null; d = LogicalTreeHelper.GetParent(d))
            if (d is TabItem tab)
            {
                Tabs.SelectedItem = tab;
                break;
            }
        Dispatcher.BeginInvoke(() =>
        {
            field.Focus();
            (field as TextBoxBase)?.SelectAll();
            ErrorText.Text = message;
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void ShowVm()
    {
        if (IsInitialized) Dispatcher.BeginInvoke(UpdateInherited); // the auto-start hint depends on it
        AzureVmText.Text = _vm == null ? Loc.Get("AzureVmNoneLinked") : $"{_vm.Name} · {_vm.ResourceGroup} · {_vm.Account}";
        AzureVmText.Foreground = (Brush)FindResource(_vm == null ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
        UnlinkVmButton.Visibility = _vm == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void ChooseVm_Click(object sender, RoutedEventArgs e)
    {
        if (VmPickerWindow.Pick(this, _vm, HostBox.Text.Trim()) is not { } vm) return;
        _vm = vm.Link;
        ShowVm();
    }

    void UnlinkVm_Click(object sender, RoutedEventArgs e)
    {
        _vm = null;
        ShowVm();
    }

    /// <summary>
    /// Reads the machine's MAC address from the local network, for Wake-on-LAN: there only while the machine is on and
    /// in the same local network as this PC. What it found, or that it found nothing, is said under the box.
    /// </summary>
    async void DetectMac_Click(object sender, RoutedEventArgs e)
    {
        if (!Store.TryParseAddress(HostBox.Text, out var host, out _))
        {
            Fail(HostBox, Loc.Format("InvalidAddress", HostBox.Text));
            return;
        }
        DetectMacButton.IsEnabled = false;
        try
        {
            var mac = await WakeOnLan.DetectAsync(host);
            if (mac != null) MacBox.Text = WakeOnLan.Format(mac);
            MacHint.Text = mac != null ? Loc.Get("MacHint") : Loc.Format("MacDetectFailed", host);
        }
        finally { DetectMacButton.IsEnabled = true; }
    }

    // ---------- Links ----------

    sealed record LinkRow(Wpf.Ui.Controls.TextBox Name, Wpf.Ui.Controls.TextBox Url, System.Windows.Controls.TextBlock Preview, Grid Row);
    readonly List<LinkRow> _links = [];

    void AddLink_Click(object sender, RoutedEventArgs e) => AddLinkRow(null).Url.Focus();

    // Name | address | remove; under the address, what a template becomes.
    LinkRow AddLinkRow(NodeLink? link)
    {
        var name = new Wpf.Ui.Controls.TextBox { PlaceholderText = Loc.Get("LinkName"), Text = link?.Name ?? "", Margin = new Thickness(0, 0, 8, 0) };
        var url = new Wpf.Ui.Controls.TextBox { PlaceholderText = Loc.Get("LinkUrlPlaceholder"), Text = link?.Url ?? "" };
        AutomationProperties.SetName(name, Loc.Get("LinkName"));
        AutomationProperties.SetName(url, Loc.Get("LinkUrl"));
        var remove = new Wpf.Ui.Controls.Button
        {
            Style = (Style)FindResource("IconButton"), Icon = new SymbolIcon { Symbol = SymbolRegular.Delete24 }, ToolTip = Loc.Get("LinkRemove"),
            Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
        };
        var preview = new System.Windows.Controls.TextBlock { Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(url, 1);
        Grid.SetColumn(remove, 2);
        Grid.SetRow(preview, 1);
        Grid.SetColumn(preview, 1);
        grid.Children.Add(name);
        grid.Children.Add(url);
        grid.Children.Add(remove);
        grid.Children.Add(preview);
        var row = new LinkRow(name, url, preview, grid);
        url.TextChanged += (_, _) => UpdateLinkPreview(row);
        remove.Click += (_, _) =>
        {
            LinksPanel.Children.Remove(grid);
            _links.Remove(row);
        };
        _links.Add(row);
        LinksPanel.Children.Add(grid);
        UpdateLinkPreview(row);
        return row;
    }

    void UpdateLinkPreviews()
    {
        foreach (var row in _links) UpdateLinkPreview(row);
    }

    // A template: in a connection what it becomes for it, in a group that it is filled in for each of its connections.
    void UpdateLinkPreview(LinkRow row)
    {
        var url = row.Url.Text.Trim();
        var template = Links.HasPlaceholders(url);
        row.Preview.Visibility = template ? Visibility.Visible : Visibility.Collapsed;
        if (!template) return;
        row.Preview.Text = _node is Connection
            ? "→ " + Links.Expand(url, new Connection { Name = NameBox.Text.Trim(), Host = HostBox.Text.Trim(), AzureVm = _vm })
            : Loc.Get("LinkTemplateForEach");
    }

    /// <summary>The form as plain values: <see cref="NodeEdit"/> checks and writes them, with no window involved.</summary>
    NodeForm ReadForm()
    {
        var ownRdp = InheritBox.IsChecked != true;
        var rdp = ownRdp ? Options.Read() : null;
        return new NodeForm
        {
            Name = NameBox.Text, Host = HostBox.Text, Port = PortBox.Text, Protocol = Choice.Get(ProtocolBox) as ConnectionProtocol? ?? default, SshUser = SshUserBox.Text, SshKeyFile = SshKeyBox.Text, SshJumpId = Choice.Get(SshJumpBox) is Guid via && via != Guid.Empty ? via : null, SshForwards = SshForwardsBox.Text, Tags = TagsBox.Text, Mac = MacBox.Text, Notes = NotesBox.Text, NotesLocked = _notesLocked,
            Links = [.. _links.Select(r => (r.Name.Text, r.Url.Text))],
            ParentId = (Choice.Get(ParentBox) as Group)?.Id, CredentialId = (Choice.Get(CredentialBox) as Credential)?.Id, Color = _color,
            Rdp = rdp, RdpInvalid = ownRdp && rdp == null,
            AutoStart = Choice.Get(AutoStartBox) as AutoStartDays?, AutoStartTime = AutoStartTimeBox.Text, ShutDownVmAfter = Choice.Get(ShutDownAfterBox) as bool?,
            BeforeMode = Choice.Get(BeforeConnectBox) as string, Vpn = VpnBox.Text, VpnCredentialId = Choice.Get(VpnCredentialBox) as Guid?,
            Command = BeforeConnectCommandBox.Text, WaitMinutes = BeforeConnectWaitBox.Text,
            Source = Source, SharedList = SharedListBox.Text, Sync = ReadSync(), Vm = _vm,
        };
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        if (NodeEdit.Save(Store, _node, ReadForm()) is not { } error)
        {
            DialogResult = true;
            return;
        }
        // The field the error is about is shown (its tab opened) and focused.
        Fail(error.Field switch
        {
            NodeField.Name => NameBox,
            NodeField.Host => HostBox,
            NodeField.Port => PortBox,
            NodeField.Mac => MacBox,
            NodeField.Link => _links[error.Index].Url,
            NodeField.RdpSize => Options.InvalidSizeBox,
            NodeField.AutoStartTime => AutoStartTimeBox,
            NodeField.Vpn => VpnBox,
            NodeField.Command => BeforeConnectCommandBox,
            NodeField.WaitMinutes => BeforeConnectWaitBox,
            NodeField.SshForwards => SshForwardsBox,
            _ => SharedListBox,
        }, error.Message);
    }
}
