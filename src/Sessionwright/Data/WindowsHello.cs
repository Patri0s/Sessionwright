using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using Windows.Foundation;
using Windows.Foundation.Metadata;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;
using Windows.UI;

namespace Sessionwright;

/// <summary>
/// Windows Hello (fingerprint, face or PIN) as a key: Hello's own key pair of Sessionwright signs a text, and the
/// signature (RSA PKCS#1, the same for the same text) is hashed into a key. Nobody gets that key without Hello's
/// prompt, not even a program of the same account; the key it opens is in <see cref="MasterPassword"/>.
/// </summary>
static class WindowsHello
{
    const string Name = "Sessionwright";
    static bool? _available;

    /// <summary>Hello is set up for this account (a PIN at least).</summary>
    public static bool Available => _available ??= Try(() => Wait(KeyCredentialManager.IsSupportedAsync()), false);

    static (byte[] Text, bool Create, Task<byte[]?> Task)? _asking;

    /// <summary>The key for <paramref name="text"/>, after Hello's prompt; null when cancelled or Hello failed.</summary>
    public static byte[]? Key(byte[] text, bool create)
    {
        // The wait below keeps the dispatcher running, so a connection reading a sealed password can ask again while the
        // prompt is up. A second request of its own failed at once and showed the master password over the fingerprint:
        // it waits for the prompt that is up instead. One that cannot answer it (another text, or one that may not create
        // the key pair this one has to) still waits for it first, then asks: one prompt at a time.
        if (_asking is not { } asking || !asking.Text.AsSpan().SequenceEqual(text) || asking.Task.IsCompleted || create && !asking.Create)
        {
            if (_asking is { } pending && !pending.Task.IsCompleted) Try(() => Wait(pending.Task), null);
            _asking = asking = (text, create, KeyAsync(text, create));
        }
        try { return Try(() => Wait(asking.Task), null); }
        finally { if (asking.Task.IsCompleted && _asking?.Task == asking.Task) _asking = null; }
    }

    static async Task<byte[]?> KeyAsync(byte[] text, bool create)
    {
        var over = PromptWindow(); // before the first await: the window it was asked from, on its thread
        if (over != 0)
        {
            try { return await KeyAsync(text, create, over); }
            // Closed meanwhile, or not to Windows' liking: asked where Windows puts it, as before.
            catch (Exception ex) { Log.Info($"Windows Hello over the window: {ex.Message}"); }
        }
        return await KeyAsync(text, create, 0);
    }

    static async Task<byte[]?> KeyAsync(byte[] text, bool create, nint over)
    {
        var opened = await KeyCredentialManager.OpenAsync(Name);
        if (opened.Status == KeyCredentialStatus.NotFound && create)
            opened = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) && over != 0
                ? await KeyCredentialManager.RequestCreateForWindowAsync(new WindowId((ulong)over), Name, KeyCredentialCreationOption.FailIfExists)
                : await KeyCredentialManager.RequestCreateAsync(Name, KeyCredentialCreationOption.FailIfExists);
        if (opened.Status != KeyCredentialStatus.Success)
        {
            Log.Info($"Windows Hello: {opened.Status}");
            return null;
        }
        var data = CryptographicBuffer.CreateFromByteArray(text);
        var signed = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) && over != 0
            ? await opened.Credential.RequestSignForWindowAsync(new WindowId((ulong)over), data)
            : await opened.Credential.RequestSignAsync(data);
        if (signed.Status != KeyCredentialStatus.Success)
        {
            Log.Info($"Windows Hello: {signed.Status}");
            return null;
        }
        CryptographicBuffer.CopyToByteArray(signed.Result, out var signature);
        return SHA256.HashData(signature);
    }

    /// <summary>
    /// The window Hello's prompt belongs to, so that it opens on its screen: the one in use, else the main window. 0
    /// when none is on screen (a link that starts the app) or Windows has no such prompt (before Windows 11 24H2): the
    /// prompt then opens where Windows puts it.
    /// </summary>
    static nint PromptWindow()
    {
        if (!ApiInformation.IsMethodPresent("Windows.Security.Credentials.KeyCredential", "RequestSignForWindowAsync")) return 0;
        var window = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;
        return window is { IsVisible: true } && window.WindowState != WindowState.Minimized
            ? new WindowInteropHelper(window).Handle : 0; // a WindowId is made of it
    }

    /// <summary>Sessionwright's key pair out of Hello (uninstalling with the data).</summary>
    public static void Delete() => Try(() => Wait(KeyCredentialManager.DeleteAsync(Name).AsTask().ContinueWith(_ => true)), false);

    static T Try<T>(Func<T> act, T failed)
    {
        // The edge of the OS: Hello off by policy, its service stopped, an older Windows; the master password stays the way in.
        try { return act(); }
        catch (Exception ex) { Log.Info($"Windows Hello: {ex.Message}"); return failed; }
    }

    static T Wait<T>(IAsyncOperation<T> op) => Wait(op.AsTask());

    // Hello's prompt is its own window: this one keeps painting while it is up, as under a dialog.
    static T Wait<T>(Task<T> task) => Pump.Wait(task);
}
