using System.Diagnostics;
using System.IO;
using System.Windows;
using Wpf.Ui.Controls;

namespace Sessionwright;

public partial class SettingsWindow : FluentWindow
{
    static AppSettings Settings => App.Store.Data.Settings;
    readonly System.Collections.ObjectModel.ObservableCollection<AzureAccount> _azure = new(Settings.AzureAccounts);

    public SettingsWindow()
    {
        InitializeComponent();
        Native.HideUntilRendered(this);
        Dialog.FitToScreen(this);
        Title = Bar.Title = Loc.Get("Settings");

        LanguageBox.ItemsSource = new List<Choice> { new("", Loc.Get("FollowSystem")), new("en", "English"), new("pl", "Polski") };
        Choice.Select(LanguageBox, Settings.Language);
        ThemeBox.ItemsSource = new[] { "System", "Light", "Dark" }.Select(t => new Choice(t, Loc.Get($"Theme{t}"))).ToList();
        Choice.Select(ThemeBox, Settings.Theme);
        ProbeBox.IsChecked = Settings.ProbeHosts;
        CertificateBox.IsChecked = Settings.SkipCertificateWarning;
        AccentBox.IsChecked = Settings.UseSystemAccent;
        CompactBox.IsChecked = Settings.CompactList;
        SkipConfirmBox.IsChecked = Settings.SkipSessionConfirmations;
        // The terminal: the size the user may have set with Ctrl and the wheel is among the choices too.
        TermSizeBox.ItemsSource = new[] { 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24 }.Append(Settings.TerminalFontSize ?? 14).Distinct().Order()
            .Select(n => new Choice(n, n.ToString())).ToList();
        Choice.Select(TermSizeBox, Settings.TerminalFontSize ?? 14);
        TermCursorBox.ItemsSource = new[] { "bar", "block", "underline" }.Select(c => new Choice(c, Loc.Get($"TermCursor_{c}"))).ToList();
        Choice.Select(TermCursorBox, Settings.TerminalCursor is "block" or "underline" ? Settings.TerminalCursor : "bar");
        TermBlinkBox.IsChecked = !Settings.TerminalCursorSteady;
        TermPasteAskBox.IsChecked = !Settings.TerminalPasteWithoutAsking;
        TermCloseBox.IsChecked = Settings.TerminalCloseOnExit;
        TermRetryBox.IsChecked = !Settings.TerminalNoAutoReconnect;
        TermWindowsKeysBox.IsChecked = !Settings.TerminalShellKeys;
        HotkeyBox.Text = Settings.QuickConnectKey;
        TrayBox.IsChecked = Settings.RunInTray;
        ShortcutsPanel.Visibility = Updater.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
        DesktopShortcutBox.IsChecked = Shortcut.Exists(Shortcut.Place.Desktop);
        StartMenuShortcutBox.IsChecked = Shortcut.Exists(Shortcut.Place.StartMenu);
        AzureList.ItemsSource = _azure;
        VersionText.Text = Loc.Format("VersionInfo", Updater.CurrentVersion);
        FeedHint.Text = !Updater.IsInstalled ? Loc.Get("UpdatesNotInstalled")
            : Updater.Feed is { } feed ? Loc.Format("UpdatesFrom", feed) : Loc.Get("UpdateFeedMissing");
        CheckButton.IsEnabled = Updater.IsInstalled;
        Options.Load(Settings.Rdp);
        PathText.Text = App.Store.Path;
        ShowProtection();
        _apply.Tick += (_, _) => Apply();
        Loaded += (_, _) => _loaded = true;
        // Whatever was typed last (the timer may not have run yet) counts on close too.
        Closing += (_, _) => Apply();
    }

    // Changes apply by themselves, a moment after the last one (typing an address is many changes).
    readonly System.Windows.Threading.DispatcherTimer _apply = new() { Interval = TimeSpan.FromMilliseconds(400) };
    bool _loaded;

    void ShowProtection()
    {
        var on = Settings.Master != null;
        MasterState.Text = Loc.Get(on ? "MasterOn" : "MasterOff");
        MasterSetButton.Content = Loc.Get(on ? "MasterChange" : "MasterSet");
        MasterRemoveButton.Visibility = MasterOptions.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _showingProtection = true;
        MasterLockBox.IsChecked = Settings.Master?.LockWithWindows == true;
        MasterNotesBox.IsChecked = Settings.Master?.Notes == true;
        MasterHelloBox.IsChecked = Settings.Master is { } m && MasterPassword.HelloOn(m);
        MasterHelloBox.Visibility = WindowsHello.Available ? Visibility.Visible : Visibility.Collapsed;
        _showingProtection = false;
        PortablePanel.Visibility = Store.PortableRoot != null ? Visibility.Visible : Visibility.Collapsed;
        var beside = string.Equals(App.Store.Path, Store.PortableDataPath, StringComparison.OrdinalIgnoreCase);
        PortableButton.Visibility = beside ? Visibility.Collapsed : Visibility.Visible;
        PortableHint.Text = Loc.Get(beside ? "PortableOn" : "PortableHint");
    }

    /// <summary>Sets or changes the master password; false when the user gave up.</summary>
    bool SetMaster()
    {
        // The current one first: a change must be able to read what it re-encrypts.
        if (Settings.Master != null && !MasterPassword.Unlocked && MasterPassword.Ask?.Invoke() != true) return false;
        var hello = Settings.Master is { } old && MasterPassword.HelloOn(old);
        if (PasswordPrompt.Ask(this, Loc.Get("MasterSetMessage"), confirm: true, button: Loc.Get("MasterSetButton"),
                minLength: MasterPassword.MinLength, label: Loc.Get("MasterPassword")) is not { } password
            || !MasterPassword.Set(App.Store.Data, password)) return false;
        if (hello) MasterPassword.UseHello(Settings.Master!); // Hello's key was the old password's: sealed again for the new one
        TrySave();
        Log.Info("Master password set");
        ShowProtection();
        return true;
    }

    void MasterSet_Click(object sender, RoutedEventArgs e) => SetMaster();

    void MoreInfo_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is UIElement more)
            more.Visibility = more.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    // Not with the other settings: sealing the notes, and writing them in plain again, both need the master password.
    bool _showingProtection; // the boxes are being set to what is saved, not changed by the user

    void MasterOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_showingProtection || Settings.Master is not { } master) return;
        if (sender == MasterNotesBox)
        {
            if (!MasterPassword.Ensure(master))
            {
                ShowProtection(); // the box back to what is saved
                return;
            }
            MasterPassword.OpenNotes(App.Store.Data);
            master.Notes = MasterNotesBox.IsChecked == true;
        }
        else if (sender == MasterHelloBox)
        {
            // Per PC, beside the remembered keys: nothing in the data file changes.
            if (MasterHelloBox.IsChecked != true) MasterPassword.StopHello(master);
            else if (!MasterPassword.Ensure(master) || !MasterPassword.UseHello(master)) ShowProtection();
            return;
        }
        else master.LockWithWindows = MasterLockBox.IsChecked == true;
        TrySave();
    }

    void MasterRemove_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialog.Confirm(this, Loc.Get("MasterRemoveConfirm"), Loc.Get("MasterRemove"), DialogKind.Warning)
            || !MasterPassword.Remove(App.Store.Data)) return;
        TrySave();
        Log.Info("Master password removed");
        ShowProtection();
    }

    /// <summary>
    /// A portable copy takes its data along: copied next to the program, where this copy looks first from then on
    /// (see <see cref="Store.DefaultPath"/>). With a master password only: DPAPI passwords would not open elsewhere.
    /// </summary>
    void PortableData_Click(object sender, RoutedEventArgs e)
    {
        if (Store.PortableDataPath is not { } target) return;
        if (App.Sessions.OpenCount > 0)
        {
            Dialog.Show(this, Loc.Get("PortableSessions"));
            return;
        }
        if (Settings.Master == null && !SetMaster()) return;
        var from = Path.GetDirectoryName(App.Store.Path)!;
        var to = Path.GetDirectoryName(target)!;
        if (!Dialog.Confirm(this, Loc.Format("PortableConfirm", to, from), Loc.Get("RestartNow")) || !RemotePower.MayDropPending(this)) return;
        // Every password sealed before it travels: one saved while the master password prompt was declined is still under
        // Windows' protection for this PC only, and would not open on the next one.
        if (Settings.Master is { } master && App.Store.Data.Credentials.Any(c => c.Secret != null && !MasterPassword.IsSealed(c.Secret))
            && !MasterPassword.Ensure(master)) return;
        try
        {
            Apply();
            App.Store.Save();
            Directory.CreateDirectory(to);
            // The copies of shared lists first, the data file last: it is what makes this copy use the folder.
            if (Directory.Exists(Path.Combine(from, "shared")))
            {
                Directory.CreateDirectory(Path.Combine(to, "shared"));
                foreach (var file in Directory.EnumerateFiles(Path.Combine(from, "shared"), "*.json"))
                    File.Copy(file, Path.Combine(to, "shared", Path.GetFileName(file)), overwrite: true);
            }
            File.Copy(App.Store.Path, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error(ex, "Moving the data next to the program");
            Dialog.Show(this, Loc.Format("PortableFailed", ex.Message), DialogKind.Error);
            return;
        }
        Log.Info($"Data copied next to the program: {to}");
        Process.Start(Environment.ProcessPath!, [App.RestartArgument, Environment.ProcessId.ToString()]);
        App.IsExiting = true;
        Application.Current.Shutdown();
    }

    // Not a stored setting: the shortcut itself is the state, so it is made or removed on the click.
    void Shortcut_Click(object sender, RoutedEventArgs e)
    {
        var box = (System.Windows.Controls.CheckBox)sender;
        var place = box == DesktopShortcutBox ? Shortcut.Place.Desktop : Shortcut.Place.StartMenu;
        if (!Shortcut.Set(place, box.IsChecked == true)) box.IsChecked = Shortcut.Exists(place);
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.GetDirectoryName(App.Store.Path)!;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(Log.File)) Process.Start(new ProcessStartInfo(Log.File) { UseShellExecute = true });
    }

    void ReportProblem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"Sessionwright-{Loc.Get("ReportFileName")}-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            Filter = Loc.Get("ReportFilter"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (File.Exists(dialog.FileName)) File.Delete(dialog.FileName); // the dialog already asked to replace it
            ProblemReport.Save(dialog.FileName);
            Log.Info($"Problem report saved to {dialog.FileName}");
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{dialog.FileName}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Log.Error(ex, "Problem report");
            Dialog.Show(this, Loc.Format("ReportFailed", ex.Message), DialogKind.Error);
        }
    }

    async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckButton.IsEnabled = false;
        CheckResult.Text = Loc.Get("CheckingForUpdates");
        try
        {
            CheckResult.Text = !Updater.IsEnabled ? Loc.Get("UpdateFeedMissing")
                : await Updater.CheckAsync() is { } update ? Loc.Format("UpdateAvailable", update.TargetFullRelease.Version)
                : Loc.Get("UpToDate");
        }
        finally { CheckButton.IsEnabled = true; }
    }

    void WhatsNew_Click(object sender, RoutedEventArgs e) => WhatsNewWindow.ShowAll(this);

    // A field, a list or a check box changed (not the section picked on the left, nor a plain button).
    void Field_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded || e.OriginalSource is System.Windows.Controls.TabControl
            || e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase and not System.Windows.Controls.Primitives.ToggleButton) return;
        _apply.Stop();
        _apply.Start();
    }

    /// <summary>
    /// Every setting as the window shows it now, saved and in effect at once (the theme too; what the main window owns
    /// - the tray icon, the quick-connect key - it takes up when this window closes). A value that cannot be used (a
    /// screen size out of range, a plain http feed) is said under the sections and left as it was.
    /// </summary>
    void Apply()
    {
        _apply.Stop();
        if (!_loaded || App.IsExiting) return;
        var error = "";
        if (Options.Read() is { } rdp) Settings.Rdp = rdp;
        else error = Loc.Get("InvalidSize");
        ErrorText.Text = error;

        var language = (string)Choice.Get(LanguageBox)!;
        var languageChanged = language != Settings.Language;
        var themeChanged = (string)Choice.Get(ThemeBox)! != Settings.Theme || (AccentBox.IsChecked == true) != Settings.UseSystemAccent;
        Settings.Language = language;
        Settings.Theme = (string)Choice.Get(ThemeBox)!;
        Settings.ProbeHosts = ProbeBox.IsChecked == true;
        Settings.SkipCertificateWarning = CertificateBox.IsChecked == true;
        Settings.UseSystemAccent = AccentBox.IsChecked == true;
        Settings.CompactList = CompactBox.IsChecked == true;
        Settings.SkipSessionConfirmations = SkipConfirmBox.IsChecked == true;
        Settings.TerminalFontSize = Choice.Get(TermSizeBox) is int size && size != 14 ? size : null;
        Settings.TerminalCursor = Choice.Get(TermCursorBox) is string cursor && cursor != "bar" ? cursor : null;
        Settings.TerminalCursorSteady = TermBlinkBox.IsChecked != true;
        Settings.TerminalPasteWithoutAsking = TermPasteAskBox.IsChecked != true;
        Settings.TerminalCloseOnExit = TermCloseBox.IsChecked == true;
        Settings.TerminalNoAutoReconnect = TermRetryBox.IsChecked != true;
        Settings.TerminalShellKeys = TermWindowsKeysBox.IsChecked != true;
        Settings.QuickConnectKey = HotkeyBox.Text;
        Settings.RunInTray = TrayBox.IsChecked == true;
        foreach (var gone in Settings.AzureAccounts.Except(_azure)) AzureVms.Forget(gone);
        Settings.AzureAccounts = [.. _azure];
        if (!TrySave()) return;
        if (themeChanged && Owner != null) App.ApplyTheme(Owner);
        if (Owner is MainWindow main) main.CompactList = Settings.CompactList;
        foreach (var terminal in App.Sessions.Terminals) terminal.SendTheme(); // open terminals take the size and the cursor at once

        if (!languageChanged) return;
        // A restart would drop open sessions without asking: with sessions, the language waits for a restart later.
        if (App.Sessions.OpenCount > 0) Dialog.Show(this, Loc.Get("RestartForLanguage"));
        else if (Dialog.Confirm(this, Loc.Get("RestartForLanguageNow"), Loc.Get("RestartNow"), cancelText: Loc.Get("Later")) && RemotePower.MayDropPending(this))
        {
            Process.Start(Environment.ProcessPath!, [App.RestartArgument, Environment.ProcessId.ToString()]);
            App.IsExiting = true;
            Application.Current.Shutdown();
        }
    }

    // The box takes the combination pressed in it; Tab alone still moves on.
    void HotkeyBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        var mods = System.Windows.Input.Keyboard.Modifiers;
        if (key == System.Windows.Input.Key.Tab && mods is System.Windows.Input.ModifierKeys.None or System.Windows.Input.ModifierKeys.Shift) return;
        e.Handled = true;
        if (key is System.Windows.Input.Key.LeftCtrl or System.Windows.Input.Key.RightCtrl or System.Windows.Input.Key.LeftAlt
            or System.Windows.Input.Key.RightAlt or System.Windows.Input.Key.LeftShift or System.Windows.Input.Key.RightShift
            or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin) return;
        if ((mods & (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Windows)) == 0)
        {
            HotkeyHint.Text = Loc.Get("QuickConnectKeyNeedsModifier");
            return;
        }
        try
        {
            HotkeyBox.Text = SessionKeys.FormatKey(new System.Windows.Input.KeyGesture(key, mods));
            HotkeyHint.Text = Loc.Get("QuickConnectKeyHint");
        }
        catch (NotSupportedException) { HotkeyHint.Text = Loc.Get("QuickConnectKeyNeedsModifier"); }
    }

    void HotkeyClear_Click(object sender, RoutedEventArgs e) => HotkeyBox.Text = ""; // a text change: applied like one

    void HotkeyBox_GotKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) => SessionKeys.SuspendQuickConnect(true);

    // Also when the window closes with the box focused (it loses the focus then).
    void HotkeyBox_LostKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) => SessionKeys.SuspendQuickConnect(false);

    // Signing in happens in the browser; the account is kept at once.
    async void AddAzureAccount_Click(object sender, RoutedEventArgs e)
    {
        AddAzureButton.IsEnabled = false;
        AzureStatus.Text = Loc.Get("AzureSignInBrowser");
        try
        {
            var account = await AzureVms.SignInAsync(Native.Handle(this));
            if (_azure.FirstOrDefault(a => string.Equals(a.Username, account.Username, StringComparison.OrdinalIgnoreCase)) is { } same)
                _azure.Remove(same); // signed in again: the new record replaces the old one
            _azure.Add(account);
            AzureVms.Forget(account);
            // Kept at once, also without Save: a sign-in done in the browser should not be lost by closing the window.
            Settings.AzureAccounts.RemoveAll(a => string.Equals(a.Username, account.Username, StringComparison.OrdinalIgnoreCase));
            Settings.AzureAccounts.Add(account);
            App.Store.Save();
            AzureStatus.Text = Loc.Format("AzureSignedIn", account.Username);
        }
        catch (Exception ex) when (ex is Azure.Identity.AuthenticationFailedException or OperationCanceledException)
        {
            Log.Error(ex, "Azure sign-in");
            AzureStatus.Text = Loc.Format("AzureSignInFailed", ex.Message);
        }
        finally { AddAzureButton.IsEnabled = true; }
    }

    void RemoveAzureAccount_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not AzureAccount account) return;
        _azure.Remove(account);
        Apply();
    }

    bool TrySave()
    {
        try
        {
            App.Store.Save();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error(ex, "Saving settings failed");
            Dialog.Show(this, Loc.Format("SaveFailed", ex.Message), DialogKind.Error);
            return false;
        }
    }
}
