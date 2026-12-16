using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace Sessionwright;

public partial class CredentialPrompt : FluentWindow
{
    /// <summary>Library credential the user picked, or null for manual entry.</summary>
    public Credential? Credential { get; private set; }
    public string User { get; private set; } = "";
    public string? Domain { get; private set; }
    public string Password { get; private set; } = "";
    public bool SaveCredential { get; private set; }
    public bool SaveConnection { get; private set; }

    readonly Credential? _unreadable;
    bool _saveByDefault;
    bool _inVault;
    readonly string? _error;

    /// <param name="secretUnreadable">The preselected credential's password could not be decrypted (DPAPI, other account):
    /// say so and offer to save the one typed now in its place.</param>
    /// <param name="error">Why it could not be read, when that is not the usual (a vault that said no).</param>
    public CredentialPrompt(Connection connection, Credential? preselected, bool connectionIsStored, bool secretUnreadable = false, string? error = null)
    {
        _error = error;
        InitializeComponent();
        Native.HideUntilRendered(this);
        Title = Bar.Title = Loc.Format("ConnectToTitle", connection.Title);
        AddressText.Text = connection.Address;
        SaveConnectionBox.Visibility = connectionIsStored ? Visibility.Collapsed : Visibility.Visible;
        _unreadable = secretUnreadable ? preselected : null;
        PasswordBox.PasswordChanged += (_, _) =>
        {
            ErrorText.Text = "";
            UpdateSaveBox();
        };
        UserBox.TextChanged += (_, _) => ErrorText.Text = "";

        CredentialBox.ItemsSource = App.Store.Data.Credentials
            .OrderBy(x => x.Name, Store.NaturalOrder)
            .Select(x => new Choice(x, x.ToString()))
            .Prepend(new Choice(null, Loc.Get("ManualCredential")))
            .ToList();
        Choice.Select(CredentialBox, preselected);

        Loaded += (_, _) => (UserBox.IsEnabled && UserBox.Text.Length == 0 ? (Control)UserBox : PasswordBox).Focus();
    }

    void CredentialBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var c = Choice.Get(CredentialBox) as Credential;
        var unreadable = c != null && c == _unreadable;
        // A library credential without a user name still needs one to connect.
        UserBox.IsEnabled = c == null || string.IsNullOrEmpty(c.User);
        UserBox.Text = c?.FullUser ?? ""; // DOMAIN\user in the one box: a second box for the domain said the same thing twice
        PasswordBox.Password = "";
        PasswordBox.PlaceholderText = c?.HasPassword == true && !unreadable ? Loc.Get("SavedPassword") : "";
        SaveCredentialBox.Content = Loc.Get(c == null ? "SaveToLibrary" : "SavePasswordInCredential");
        // A vault's credential keeps its password in the vault: one typed here is for this connect only.
        _inVault = c?.VaultSecret != null;
        _saveByDefault = c != null && !_inVault && (c.Secret == null || unreadable);
        ErrorText.Text = unreadable ? _error ?? Loc.Get("SecretUnreadableHint") : "";
        UpdateSaveBox();
    }

    // An empty password is never saved, so the box only counts once one is typed; then it starts at its default.
    void UpdateSaveBox()
    {
        var empty = PasswordBox.Password.Length == 0;
        if (empty || !SaveCredentialBox.IsEnabled) SaveCredentialBox.IsChecked = !empty && _saveByDefault;
        SaveCredentialBox.IsEnabled = !empty && !_inVault;
    }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        Credential = Choice.Get(CredentialBox) as Credential;
        var typed = UserBox.Text.Trim();
        var slash = typed.IndexOf('\\');
        (User, Domain) = slash > 0 && slash < typed.Length - 1 ? (typed[(slash + 1)..], typed[..slash]) : (typed, null);
        Password = PasswordBox.Password;
        if (User.Length == 0)
        {
            UserBox.Focus();
            ErrorText.Text = Loc.Get("UserRequired");
            return;
        }
        if (Password.Length == 0 && Credential is { HasPassword: true } saved)
        {
            try { Password = Store.Unprotect(Store.SecretOf(saved)!); }
            catch (CryptographicException ex)
            {
                PasswordBox.Focus();
                ErrorText.Text = saved.VaultSecret != null ? ex.Message : Loc.Get("SecretUnreadable");
                return;
            }
        }
        SaveCredential = SaveCredentialBox.IsChecked == true;
        SaveConnection = SaveConnectionBox.IsChecked == true;
        DialogResult = true;
    }
}
