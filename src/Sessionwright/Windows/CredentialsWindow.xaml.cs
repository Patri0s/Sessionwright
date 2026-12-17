using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace Sessionwright;

public partial class CredentialsWindow : FluentWindow
{
    static Store Store => App.Store;
    public ObservableCollection<Credential> Credentials => Store.Data.Credentials;

    public CredentialsWindow(Credential? select = null)
    {
        InitializeComponent();
        Native.HideUntilRendered(this);
        DataContext = this;
        Title = Bar.Title = Loc.Get("Credentials");
        List.SelectedItem = select ?? Credentials.FirstOrDefault();
        UpdateForm();
        Closing += (_, _) =>
        {
            if (Current is { } c) Commit(c);
            RemoveEmpty();
        };
        // Credentials are edited in place; persist on close (MainWindow refresh also saves).
        Closed += (_, _) => Save();
    }

    // A typed password counts as it is (an empty box keeps the stored one); a credential always has a name.
    void Commit(Credential c)
    {
        // A saved password stays when a password manager is chosen: going back to "Saved here" finds it again.
        c.VaultSecret = ExternalVaults.Compose(Source, VaultBox.Text, FileBox.Text);
        if (c.VaultSecret == null && PasswordBox.Password.Length > 0) c.SetPassword(PasswordBox.Password);
        if (string.IsNullOrWhiteSpace(c.Name)) c.Name = string.IsNullOrWhiteSpace(c.User) ? Loc.Get("NewCredential") : c.User;
    }

    // Added but never filled in: dropped, unless something already points to it.
    void RemoveEmpty()
    {
        foreach (var c in Credentials.Where(c => (string.IsNullOrWhiteSpace(c.Name) || c.Name == Loc.Get("NewCredential"))
                                                 && string.IsNullOrWhiteSpace(c.User) && !c.HasPassword && Usage(c) == 0).ToList())
            Credentials.Remove(c);
    }

    void Save()
    {
        try
        {
            Store.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error(ex, "Saving credentials failed");
            Dialog.Show(IsLoaded ? this : Owner, Loc.Format("SaveFailed", ex.Message), DialogKind.Error);
        }
    }

    Credential? Current => List.SelectedItem as Credential;

    void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var c in e.RemovedItems.OfType<Credential>()) Commit(c);
        UpdateForm();
    }

    void UpdateForm()
    {
        Form.IsEnabled = DeleteButton.IsEnabled = Current != null;
        EmptyState.Visibility = Credentials.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PasswordBox.Password = "";
        // A stored password is never shown: the box says it is there, and a button takes it away.
        PasswordBox.PlaceholderText = Current?.Secret != null ? Loc.Get("PasswordKept") : "";
        RemovePasswordButton.Visibility = Current?.Secret != null ? Visibility.Visible : Visibility.Collapsed;
        var (kind, item, file) = ExternalVaults.Parse(Current?.VaultSecret);
        _loading = true;
        SourceBox.SelectedIndex = (int)kind;
        (VaultBox.Text, FileBox.Text) = (item, file);
        _loading = false;
        UpdateVaultState();
        if (kind == VaultKind.Azure && !AzureVms.IsVaultSecret(item)) VaultState.Text = Loc.Get("VaultSecretInvalid");
        UsageText.Text = Current == null ? "" : Loc.Format("UsedBy", Usage(Current));
        // What protects the passwords now: Windows for this account, or the user's master password.
        ProtectionNote.Text = Loc.Get(App.Store.Data.Settings.Master != null ? "MasterNote" : "DpapiNote");
    }

    // Also as the account a VPN signs in with before connecting: a credential used only there is not unused.
    static int Usage(Credential c) =>
        Store.Data.Groups.Cast<Node>().Concat(Store.Data.Connections).Count(n => n.CredentialId == c.Id || n.BeforeConnect?.VpnCredentialId == c.Id);

    void Add_Click(object sender, RoutedEventArgs e)
    {
        var c = new Credential { Name = Loc.Get("NewCredential") };
        Credentials.Add(c);
        List.SelectedItem = c;
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } c) return;
        if (!Dialog.Confirm(this, Loc.Format("ConfirmDeleteCredential", c.Name, Usage(c)), Loc.Get("Delete"), DialogKind.Warning, danger: true)) return;
        var users = Store.Data.Groups.Cast<Node>().Concat(Store.Data.Connections).Where(n => n.CredentialId == c.Id).ToList();
        var vpns = Store.Data.Groups.Cast<Node>().Concat(Store.Data.Connections).Select(n => n.BeforeConnect).OfType<BeforeConnect>()
            .Where(b => b.VpnCredentialId == c.Id).ToList();
        Store.DeleteCredential(c);
        List.SelectedItem = Credentials.FirstOrDefault();
        // For a while it can come back, with everything that used it (unless that got another credential meanwhile).
        Notification.Show(this, SymbolRegular.Delete24, Loc.Format("DeletedOne", c.Name), "", TimeSpan.FromSeconds(20), (Loc.Get("Undo"), () =>
        {
            if (!Credentials.Contains(c)) Credentials.Add(c);
            foreach (var n in users.Where(n => n.CredentialId == null)) n.CredentialId = c.Id;
            foreach (var b in vpns.Where(b => b.VpnCredentialId == null)) b.VpnCredentialId = c.Id;
            if (IsVisible) List.SelectedItem = c;
            Save();
        }));
    }

    // Saved on leaving the box, like the fields next to it: a button to press after typing was easy to miss.
    void PasswordBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (Current is not { } c || PasswordBox.Password.Length == 0) return;
        c.SetPassword(PasswordBox.Password);
        Save();
        UpdateForm();
    }

    VaultKind Source => (VaultKind)Math.Max(0, SourceBox.SelectedIndex);
    bool _loading;

    // The form follows the source: a password typed here, or what names it in a password manager.
    void UpdateVaultState()
    {
        var source = Source;
        PasswordLabel.Visibility = PasswordRow.Visibility = source == VaultKind.None ? Visibility.Visible : Visibility.Collapsed;
        VaultPanel.Visibility = source == VaultKind.None ? Visibility.Collapsed : Visibility.Visible;
        FilePanel.Visibility = source == VaultKind.KeePass ? Visibility.Visible : Visibility.Collapsed;
        VaultLabel.Text = source switch
        {
            VaultKind.Azure => Loc.Get("VaultSecret"),
            VaultKind.Bitwarden => Loc.Get("BitwardenItem"),
            _ => Loc.Get("KeePassEntry"),
        };
        VaultBox.PlaceholderText = source switch
        {
            VaultKind.Azure => Loc.Get("VaultSecretPlaceholder"),
            VaultKind.Bitwarden => Loc.Get("BitwardenItemPlaceholder"),
            _ => Loc.Get("KeePassEntryPlaceholder"),
        };
        System.Windows.Automation.AutomationProperties.SetName(VaultBox, VaultLabel.Text);
        VaultState.Text = "";
        PasswordState.Text = Current == null ? "" : source switch
        {
            VaultKind.None => Loc.Get(Current.Secret != null ? "PasswordStored" : "PasswordNotStored"),
            VaultKind.Azure => Loc.Get("PasswordInVault"),
            _ => Loc.Format("PasswordInManager", source),
        } + (source != VaultKind.None && Current.Secret != null ? " " + Loc.Get("PasswordAlsoKept") : "");
    }

    void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Current is not { } c) return;
        UpdateVaultState();
        if (VaultBox.Text.Length > 0) Save(c); // another source for what is typed already
    }

    void VaultBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (Current is { } c) Save(c);
    }

    // The form is not read back from the credential: a source and file chosen before the entry is typed stay chosen.
    void Save(Credential c)
    {
        Commit(c);
        Save();
        UpdateVaultState();
        if (Source == VaultKind.Azure && c.VaultSecret is { } address && !AzureVms.IsVaultSecret(address)) VaultState.Text = Loc.Get("VaultSecretInvalid");
    }

    void BrowseFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = Loc.Get("KeePassFile"), CheckFileExists = true, Filter = "KeePass (*.kdbx)|*.kdbx|*.*|*.*" };
        if (dialog.ShowDialog(this) != true || Current is not { } c) return;
        FileBox.Text = dialog.FileName;
        Save(c);
    }

    // Read once now: a missing role, a typo or a wrong entry shows here, not at connect time. It may ask to unlock.
    void VaultCheck_Click(object sender, RoutedEventArgs e)
    {
        if (ExternalVaults.Compose(Source, VaultBox.Text, FileBox.Text) is not { } reference) return;
        VaultCheckButton.IsEnabled = false;
        VaultState.Text = "…";
        try
        {
            ExternalVaults.ReadProtected(reference, fresh: true); // what connects next reads this, not a minute-old copy
            VaultState.Text = Loc.Get("VaultCheckOk");
        }
        catch (System.Security.Cryptography.CryptographicException ex) { VaultState.Text = ex.Message; }
        finally { VaultCheckButton.IsEnabled = true; }
    }

    // Without a stored password Sessionwright asks for it on every connection.
    void RemovePassword_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } c) return;
        c.SetPassword(null);
        Save();
        UpdateForm();
    }
}
