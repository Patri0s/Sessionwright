using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Sessionwright;

/// <summary>
/// AllMonitors = full screen spanning several monitors, each one a remote monitor (mstsc /multimon): all of them, or
/// those chosen in <see cref="RdpOptions.Monitors"/> (mstsc's "selectedmonitors").
/// </summary>
public enum ResolutionMode { FitWindow, Fullscreen, Fixed, AllMonitors }

/// <summary>Power state of an Azure virtual machine (the "PowerState/..." status codes).</summary>
public enum VmPowerState { Unknown, Starting, Running, Stopping, Stopped, Deallocating, Deallocated }

/// <summary>On which days the Azure VMs of a connection (or a group's connections) are started ahead of work.</summary>
public enum AutoStartDays { Off, Weekdays, Daily }

/// <summary>Starting Azure VMs ahead of work (Sessionwright's own schedule, see AzureAutoStart).</summary>
/// <summary>What runs before connecting when the server does not answer yet: a VPN, a tunnel, a script.</summary>
public class BeforeConnect
{
    /// <summary>A program and its arguments ({name}, {host}, {port}, {vm} filled in); "" = none (switches off a group's).</summary>
    public string Command { get; set; } = "";
    /// <summary>A VPN set up in Windows to connect instead of running a command; "" = none.</summary>
    public string Vpn { get; set; } = "";
    /// <summary>The credential the VPN signs in with; null = the connection's own (the same account).</summary>
    public Guid? VpnCredentialId { get; set; }
    /// <summary>How long to wait after running it for the server's RDP port to answer.</summary>
    public int WaitMinutes { get; set; } = 3;

    /// <summary>Something to do: a VPN or a command (not "nothing", which switches a group's off).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsSet => !string.IsNullOrEmpty(Vpn) || Command.Length > 0;

    public BeforeConnect Clone() => (BeforeConnect)MemberwiseClone();
}

public class VmAutoStart
{
    public AutoStartDays Days { get; set; } = AutoStartDays.Weekdays;
    /// <summary>Local time, "HH:mm".</summary>
    public string Time { get; set; } = "08:00";

    public bool Includes(DayOfWeek day) =>
        Days == AutoStartDays.Daily || Days == AutoStartDays.Weekdays && day is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    public VmAutoStart Clone() => (VmAutoStart)MemberwiseClone();

    public override string ToString() => Days switch
    {
        AutoStartDays.Weekdays => Loc.Format("AutoStartWeekdaysAt", Time),
        AutoStartDays.Daily => Loc.Format("AutoStartDailyAt", Time),
        _ => Loc.Get("AutoStartOff"),
    };
}

/// <summary>The Azure virtual machine behind a connection: Sessionwright shows its state and starts it before connecting.</summary>
public class AzureVmLink
{
    /// <summary>The signed-in account (user name) that reaches it.</summary>
    public string Account { get; set; } = "";
    public string TenantId { get; set; } = "";
    public string SubscriptionId { get; set; } = "";
    public string ResourceGroup { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Auto-shutdown postponed by Sessionwright: its usual daily time ("HHmm"), put back after <see cref="ShutdownRestoreAfter"/> (UTC).</summary>
    public string? ShutdownOriginal { get; set; }
    public DateTime? ShutdownRestoreAfter { get; set; }
    /// <summary>The shutdown at <see cref="ShutdownRestoreAfter"/> is skipped: the schedule is off until then.</summary>
    public bool ShutdownSkipped { get; set; }
    /// <summary>The day Sessionwright last started it by its auto-start (at most once a day).</summary>
    public DateTime? AutoStartedOn { get; set; }

    public AzureVmLink Clone() => (AzureVmLink)MemberwiseClone();
}

/// <summary>An Azure account Sessionwright is signed in to; the tokens are in the encrypted MSAL cache, never here.</summary>
public class AzureAccount
{
    public string Username { get; set; } = "";
    /// <summary>Home tenant.</summary>
    public string TenantId { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string TenantText => Loc.Format("AzureTenantId", TenantId);
    /// <summary>Serialized Azure.Identity AuthenticationRecord (no secrets): which cached account to use.</summary>
    public string Record { get; set; } = "";
}

// Values match IMsRdpClientSecuredSettings.AudioRedirectionMode.
public enum AudioMode { Local, Remote, None }

public class RdpOptions
{
    public ResolutionMode Resolution { get; set; }
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public int ColorDepth { get; set; } = 32;
    public bool RedirectClipboard { get; set; } = true;
    public bool RedirectDrives { get; set; }
    public bool RedirectPrinters { get; set; }
    public bool RedirectSmartCards { get; set; }
    public AudioMode Audio { get; set; }
    public bool AdminSession { get; set; }
    /// <summary>Windows shortcuts (Win, Alt+Tab) go to the remote session while it has focus.</summary>
    public bool RemoteShortcuts { get; set; } = true;
    public string? Gateway { get; set; }
    /// <summary>
    /// With <see cref="ResolutionMode.AllMonitors"/>: the monitors the full screen uses, by device name ("\\.\DISPLAY2");
    /// null = all of them. Names of monitors that are not plugged in are skipped (none left: all).
    /// </summary>
    public List<string>? Monitors { get; set; }

    public RdpOptions Clone() => (RdpOptions)MemberwiseClone();
}

public abstract partial class Node : ObservableObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private bool _expanded = true;
    public Guid? ParentId { get; set; }
    /// <summary>Position among the siblings of its kind (drag and drop); null = not placed yet, sorted by name after the rest.</summary>
    public double? Order { get; set; }
    /// <summary>null = inherit from parent group.</summary>
    public Guid? CredentialId { get; set; }
    /// <summary>null = inherit from parent group, then from global settings.</summary>
    public RdpOptions? Rdp { get; set; }
    /// <summary>Starting the Azure VMs ahead of work; null = as its group.</summary>
    public VmAutoStart? AutoStart { get; set; }
    /// <summary>Its sessions shut the Azure VM down once disconnected (deallocated); null = as its group.</summary>
    public bool? ShutDownVmAfter { get; set; }
    /// <summary>Run before connecting when the server does not answer; null = as its group.</summary>
    public BeforeConnect? BeforeConnect { get; set; }
    [ObservableProperty] private string? _notes;
    /// <summary>
    /// The notes sealed with the master password (see <see cref="MasterPassword"/>), as they are in the file when the
    /// user chose that; in memory only until the master password is entered, then <see cref="Notes"/> has them.
    /// </summary>
    public byte[]? SealedNotes
    {
        get => _sealedNotes;
        set
        {
            _sealedNotes = value;
            OnPropertyChanged(nameof(NotesLocked));
        }
    }
    byte[]? _sealedNotes;
    /// <summary>It has notes that wait for the master password: a lock in the tree where the notes mark would be.</summary>
    [JsonIgnore] public bool NotesLocked => _sealedNotes != null;
    /// <summary>Web addresses to open from it (a group's go for the connections in it too); null = none of its own.</summary>
    public List<NodeLink>? Links { get; set; }
    /// <summary>Environment color ("#RRGGBB"), e.g. red for production; null = inherit from parent group.</summary>
    [ObservableProperty] private string? _color;
    /// <summary>
    /// Comes from a shared list (see <see cref="SharedLists"/>): read-only, and never written to the user's data file.
    /// </summary>
    [JsonIgnore] public bool Shared { get; set; }
    /// <summary>Part of a multiple selection in the tree (Ctrl / Shift + click).</summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _isMarked;
    /// <summary>Own color, else the nearest group's (set by the window on refresh).</summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private string? _effectiveColor;

    public override string ToString() => Name;

    /// <summary>What a screen reader announces for its row: the name with what the row otherwise only shows (icons, the status dot).</summary>
    [JsonIgnore] public virtual string Spoken => $"{Name}, {Loc.Get("SpokenGroup")}";

    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(Spoken));
}

public partial class Group : Node
{
    /// <summary>A team's list shown under this group: a file path or an https address of an export; null = none.</summary>
    public string? SharedList { get; set; }
    /// <summary>For the list's mark in the tree.</summary>
    [JsonIgnore] public bool HasSharedList => !string.IsNullOrWhiteSpace(SharedList);
    /// <summary>For the sync's mark in the tree.</summary>
    [JsonIgnore] public bool HasAzureSync => AzureSync != null;
    /// <summary>When the group was last brought in step with Azure and how that went; said on the mark.</summary>
    [JsonIgnore] public string SyncTip
    {
        get => _syncTip ?? Loc.Get("AzureSyncMark");
        set => SetProperty(ref _syncTip, value);
    }
    string? _syncTip;
    /// <summary>What the user set on the shared list's items (favorites, last use, window places).</summary>
    public List<SharedItemState>? SharedState { get; set; }
    /// <summary>The list's items are in memory (from its source or its copy on this PC): their state may be saved.</summary>
    [JsonIgnore] public bool SharedLoaded { get; set; }
    /// <summary>Its connections are kept in step with the VMs of an Azure subscription; null = an ordinary group.</summary>
    public AzureSyncRule? AzureSync { get; set; }
    [JsonIgnore] public ObservableCollection<Node> Children { get; } = [];
    /// <summary>The connections under it in the tree, in its subgroups too (only those the tree's filter keeps); shown when folded.</summary>
    [JsonIgnore] public int ConnectionCount => Children.Sum(n => n is Group g ? g.ConnectionCount : 1);
    [JsonIgnore] public override string Spoken => $"{Name}, {Loc.Get("SpokenGroup")}, {Loc.Format("SpokenCount", ConnectionCount)}";

    /// <summary>After the tree was built anew: the count and what is announced follow.</summary>
    public void Recount()
    {
        OnPropertyChanged(nameof(ConnectionCount));
        OnPropertyChanged(nameof(Spoken));
    }
}

/// <summary>How a connection is made: a remote desktop, or a terminal over SSH.</summary>
public enum ConnectionProtocol { Rdp, Ssh }

public partial class Connection : Node
{
    [ObservableProperty] private string _host = "";
    [ObservableProperty] private int _port = 3389;
    /// <summary>Remote desktop unless said otherwise: left out of the file then, as before there was a choice.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Address))]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    private ConnectionProtocol _protocol;
    /// <summary>
    /// The account an SSH connection signs in with when it has no credential (signing in with a key needs a name, not
    /// a password); null = this PC's user name, as ssh takes it.
    /// </summary>
    public string? SshUser { get; set; }
    /// <summary>The private key file an SSH connection signs in with (ssh -i); null = the keys ssh finds itself.</summary>
    public string? SshKeyFile { get; set; }
    /// <summary>
    /// The SSH connection this one goes through: a terminal's jump host (ssh -J), a remote desktop's tunnel (see
    /// <see cref="SshTunnel"/>); null = directly.
    /// </summary>
    public Guid? SshJumpId { get; set; }
    /// <summary>Ports forwarded while its ssh runs, one a line as ssh names them: "L 5433:db:5432", "R 8080:localhost:3000", "D 1080".</summary>
    public string? SshForwards { get; set; }
    /// <summary>The port its protocol uses when none is given, which the address then leaves out.</summary>
    public static int DefaultPort(ConnectionProtocol protocol) => protocol == ConnectionProtocol.Ssh ? 22 : 3389;
    [ObservableProperty] private bool _favorite;
    /// <summary>Place in the favorites as the user arranged them (dragged); equal places go by name.</summary>
    public int FavoriteOrder { get; set; }
    public DateTime? LastUsed { get; set; }
    public string? Tags { get; set; }
    /// <summary>
    /// The network card's address ("00-11-22-33-44-55") of a machine that is not in Azure: connecting wakes it when
    /// it is off (see <see cref="WakeOnLan"/>); null = it is not woken.
    /// </summary>
    public string? Mac { get; set; }
    [ObservableProperty]
    [property: JsonIgnore]
    private bool? _online;
    /// <summary>A session of this connection is open.</summary>
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _isOpen;
    /// <summary>
    /// Since when a session of it was left logged on: disconnected, not signed out, so its programs may still run on the
    /// server. Known only from this app's own sessions; null after a sign-out.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLeftRunning), nameof(LeftRunningTip))]
    private DateTime? _leftRunningAt;
    /// <summary>
    /// Made by its group's Azure sync, which may then update its address; cleared once the user readdresses it.
    /// </summary>
    public bool Synced { get; set; }
    /// <summary>Optional Azure virtual machine behind it.</summary>
    public AzureVmLink? AzureVm { get; set; }
    /// <summary>Last known power state of <see cref="AzureVm"/> (refreshed with the host probe).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VmStatusLine))]
    [property: JsonIgnore]
    private VmPowerState? _vmState;
    /// <summary>Next auto-shutdown of <see cref="AzureVm"/> (UTC) while it runs; null when it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VmShutdownText), nameof(VmShutdownTip), nameof(VmRunningTip), nameof(VmShutdownSkipped), nameof(VmShutdownWhen), nameof(VmStatusLine))]
    [property: JsonIgnore]
    private DateTime? _vmShutdownAt;
    /// <summary>The account may not change the auto-shutdown schedule (no Microsoft.DevTestLab/schedules/write): no postpone / skip.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VmShutdownTip))]
    [property: JsonIgnore]
    private bool _vmShutdownReadOnly;
    [JsonIgnore] public bool VmShutdownSkipped => AzureVm?.ShutdownSkipped == true;
    // Today: the time alone; another day (after a skip) with its weekday.
    [JsonIgnore] public string? VmShutdownText => VmShutdownAt?.ToLocalTime() is { } at
        ? at.Date == DateTime.Today ? at.ToString("t") : $"{at:ddd} {at:t}" : null;
    /// <summary>The shutdown with its preposition, for sentences: "o 17:00", "w sob. 17:00".</summary>
    [JsonIgnore] public string? VmShutdownWhen => VmShutdownAt?.ToLocalTime() is not { } at ? null
        : Loc.Format(at.Date == DateTime.Today ? "AtTime" : at.DayOfWeek == DayOfWeek.Tuesday ? "OnTuesday" : "OnDay", VmShutdownText);
    [JsonIgnore] public string? VmShutdownTip => VmShutdownSkipped
        ? VmShutdownText is { } t ? Loc.Format("AzureShutdownTipSkipped", t) : null
        : VmShutdownWhen is { } when ? Loc.Format(VmShutdownReadOnly ? "AzureShutdownTipReadOnly" : "AzureShutdownTip", when) : null;
    /// <summary>The machine card's line on the home page: "running · shuts down at 17:00".</summary>
    [JsonIgnore] public string VmStatusLine => AzureVms.Describe(VmState)
        + (VmState is VmPowerState.Running && VmShutdownWhen is { } w ? " · " + Loc.Format("HomeVmShutsDown", w) : "");
    [JsonIgnore] public string VmRunningTip => VmShutdownWhen is { } w ? Loc.Format("VmTipRunningUntil", w) : Loc.Get("VmTipRunning");
    /// <summary>Where its session window was last closed: it opens there again.</summary>
    public WindowPlacement? Placement { get; set; }

    [JsonIgnore] public string Address => Port == DefaultPort(Protocol) ? Host : $"{Host}:{Port}";
    [JsonIgnore] public string? AzureTip => AzureVm is { } vm ? Loc.Format("AzureLinkedTip", vm.Name, vm.ResourceGroup) : null;
    [JsonIgnore] public string Title => string.IsNullOrWhiteSpace(Name) ? Host : Name;

    public override string ToString() => Title;

    [JsonIgnore] public override string Spoken => string.Join(", ", new[]
    {
        Title, Name.Length > 0 ? Address : null,
        IsOpen ? Loc.Get("SessionOpen") : LeftRunningTip,
        VmState != null ? AzureVms.Describe(VmState) : Online is { } online ? Loc.Get(online ? "Reachable" : "Unreachable") : null,
        Favorite ? Loc.Get("Favorite") : null,
    }.Where(part => !string.IsNullOrEmpty(part)));

    [JsonIgnore] public bool HasLeftRunning => LeftRunningAt != null;
    [JsonIgnore] public string? LeftRunningTip => LeftRunningAt is { } at ? Loc.Format("LeftRunningTip", Loc.Ago(at, DateTime.Now)) : null;

    /// <summary>The tooltip's "… ago" is relative: called periodically to keep it current.</summary>
    public void RefreshAge() => OnPropertyChanged(nameof(LeftRunningTip));

    // Title and Address are derived, so views bound to them (tabs, cards, full-screen bar) refresh on rename/edit.
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Name) or nameof(Host)) OnPropertyChanged(nameof(Title));
        if (e.PropertyName is nameof(Host) or nameof(Port)) OnPropertyChanged(nameof(Address));
        if (e.PropertyName is nameof(Host) or nameof(Port) or nameof(IsOpen) or nameof(LeftRunningAt) or nameof(LeftRunningTip) or nameof(VmState)
            or nameof(Online) or nameof(Favorite)) OnPropertyChanged(nameof(Spoken));
    }
}

public partial class Credential : ObservableObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [ObservableProperty] private string _name = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FullUser))] private string _user = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FullUser))] private string? _domain;
    /// <summary>Password encrypted with DPAPI (current Windows user).</summary>
    public byte[]? Secret { get; set; }
    /// <summary>
    /// The password is read from this password manager entry at each use instead (see <see cref="ExternalVaults"/>); null =
    /// none. Never taken from an imported file: the file would choose both the host and whose password it gets.
    /// </summary>
    [ObservableProperty] private string? _vaultSecret;

    /// <summary>It gives a password without asking: a saved one or one in a vault.</summary>
    [JsonIgnore] public bool HasPassword => Secret != null || VaultSecret != null;

    [JsonIgnore] public string FullUser => string.IsNullOrEmpty(Domain) ? User : $@"{Domain}\{User}";
    public override string ToString() => $"{Name} ({FullUser})";

    /// <summary>Empty password = no secret: Sessionwright asks for it when connecting.</summary>
    public void SetPassword(string? password) => Secret = string.IsNullOrEmpty(password) ? null : Store.Protect(password);
}

public class AppSettings
{
    /// <summary>"" = follow Windows, otherwise "en" / "pl".</summary>
    public string Language { get; set; } = "";
    /// <summary>System / Light / Dark.</summary>
    public string Theme { get; set; } = "System";
    public bool ProbeHosts { get; set; } = true;
    /// <summary>Connect without checking the server's identity: no warning for self-signed certificates.</summary>
    public bool SkipCertificateWarning { get; set; }
    /// <summary>Saved passwords are encrypted with a master password instead of DPAPI; null = Windows protects them.</summary>
    public MasterProtection? Master { get; set; }
    /// <summary>The accent (buttons, selection, icons) follows Windows; off: the blue of the app icon.</summary>
    public bool UseSystemAccent { get; set; } = true;
    /// <summary>The connection list shows one line per row, without the address under the name, and lower rows.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CompactList { get; set; }
    public List<AzureAccount> AzureAccounts { get; set; } = [];
    /// <summary>Started with Windows into the tray; closing the window keeps it running (auto-start of VMs, quick connect).</summary>
    public bool RunInTray { get; set; }
    /// <summary>Global key that brings Sessionwright forward with the search ready ("Ctrl+Alt+F"); empty = off.</summary>
    public string QuickConnectKey { get; set; } = "Ctrl+Alt+F";
    /// <summary>Disconnect and sign out at once, without asking first.</summary>
    public bool SkipSessionConfirmations { get; set; }
    /// <summary>The size of a terminal's text as the user set it (Ctrl with the wheel); null = the usual one.</summary>
    public int? TerminalFontSize { get; set; }
    /// <summary>A terminal whose session was left with "exit" closes its window instead of offering Reconnect.</summary>
    public bool TerminalCloseOnExit { get; set; }
    /// <summary>The keys of a terminal were shown and the user said they read them: not shown again.</summary>
    public bool TerminalHintSeen { get; set; }
    /// <summary>The terminal's cursor: "block" or "underline"; null = a bar.</summary>
    public string? TerminalCursor { get; set; }
    /// <summary>The terminal's cursor does not blink.</summary>
    public bool TerminalCursorSteady { get; set; }
    /// <summary>Several lines are pasted into a terminal without being shown and asked about first.</summary>
    public bool TerminalPasteWithoutAsking { get; set; }
    /// <summary>A terminal whose connection was lost is not connected again by itself.</summary>
    public bool TerminalNoAutoReconnect { get; set; }
    /// <summary>Ctrl+A, Shift with the arrows and Ctrl+Backspace are the shell's, not edited as in Windows.</summary>
    public bool TerminalShellKeys { get; set; }
    public RdpOptions Rdp { get; set; } = new();
    /// <summary>Main window placement from the last session; null = default (centered).</summary>
    public WindowPlacement? MainPlacement { get; set; }
    public double SidebarWidth { get; set; } = 320;
    /// <summary>Width of the full-screen bar in DIPs, as last resized; 0 = default.</summary>
    public double FullScreenBarWidth { get; set; }
    /// <summary>Where the full-screen bar's center sits across its monitor (0 = left edge, 1 = right) as last dragged; null = centered.</summary>
    public double? FullScreenBarCenter { get; set; }
    /// <summary>Colors picked in the color picker, the latest first ("#RRGGBB").</summary>
    public List<string> RecentColors { get; set; } = [];
    /// <summary>Where the machines window was last closed: it opens there again.</summary>
    public WindowPlacement? MachinesPlacement { get; set; }
    /// <summary>The favorites section folded to its header.</summary>
    public bool FavoritesCollapsed { get; set; }
    /// <summary>Machines hidden in the machines window ("subscription/group/name", lower case).</summary>
    public List<string> HiddenVms { get; set; } = [];
    /// <summary>
    /// Machines without a connection whose auto-shutdown Sessionwright postponed or skipped: their links keep the usual time, so
    /// it is put back (AzureShutdown) also when they are in no connection.
    /// </summary>
    public List<AzureVmLink> PendingShutdowns { get; set; } = [];
    /// <summary>The script library (run on a connection's machine); null = the built-in scripts, never edited.</summary>
    public List<RemoteScript>? Scripts { get; set; }
    /// <summary>Where a session's small always-on-top view was last closed: the next one opens there, at that size.</summary>
    public WindowPlacement? MiniViewPlacement { get; set; }
    /// <summary>The day ("yyyy-MM-dd") of the latest "What's new" entry already shown; null = none yet.</summary>
    public string? NewsSeen { get; set; }
    /// <summary>The last closed session window: new session windows open with its size.</summary>
    public WindowPlacement? SessionPlacement { get; set; }
}

/// <summary>
/// Restored window bounds in physical pixels (as GetWindowPlacement reports them) plus the maximized state. Physical, not
/// DIPs: with per-monitor DPI a DIP position means something else on each monitor.
/// </summary>
public class WindowPlacement
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

public class AppData
{
    /// <summary>Format of the file (<see cref="Store.CurrentSchema"/>); 0 = written before it was versioned.</summary>
    public int SchemaVersion { get; set; }
    public ObservableCollection<Group> Groups { get; set; } = [];
    public ObservableCollection<Connection> Connections { get; set; } = [];
    public ObservableCollection<Credential> Credentials { get; set; } = [];
    public AppSettings Settings { get; set; } = new();
}
