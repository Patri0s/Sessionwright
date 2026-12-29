using System.Runtime.InteropServices;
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
        // Made before the first await: over the window it was asked from, on its thread. Asked once, whatever comes of it:
        // a second try after a failure would be a second prompt in a row; the master password stays the way in.
        var window = PromptWindow();
        var place = window != 0 ? Try(() => Place(window), null) : null;
        // Windows disables the prompt's owner, which is the empty window: the one under it is disabled here, so that it is
        // not closed or used meanwhile. (EnableWindow tells whether it was disabled before: then it stays so.)
        var disabled = place != null && !EnableWindow(window, false);
        try { return await KeyAsync(text, create, place); }
        finally
        {
            if (disabled) EnableWindow(window, true); // first: the focus goes back to it when the empty one goes
            place?.Dispose();
        }
    }

    static async Task<byte[]?> KeyAsync(byte[] text, bool create, HwndSource? place)
    {
        // Looked at before each prompt: gone with its window meanwhile, the prompt opens where Windows puts it.
        nint Over() => place is { IsDisposed: false } ? place.Handle : 0;
        var opened = await KeyCredentialManager.OpenAsync(Name);
        if (opened.Status == KeyCredentialStatus.NotFound && create)
        {
            Log.Info("Windows Hello: asked to make the key pair");
            opened = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) && Over() is var owner and not 0
                ? await KeyCredentialManager.RequestCreateForWindowAsync(new WindowId((ulong)owner), Name, KeyCredentialCreationOption.FailIfExists)
                : await KeyCredentialManager.RequestCreateAsync(Name, KeyCredentialCreationOption.FailIfExists);
        }
        if (opened.Status != KeyCredentialStatus.Success)
        {
            Log.Info($"Windows Hello: {opened.Status}");
            return null;
        }
        var over = Over();
        Log.Info(over != 0 ? "Windows Hello: asked over the window" : "Windows Hello: asked where Windows puts it");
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
    /// The window Hello is asked from: the one in use, else the main window. 0 when none is on screen (a link that starts
    /// the app) or Windows has no such prompt (before Windows 11 24H2): the prompt then opens where Windows puts it.
    /// </summary>
    static nint PromptWindow()
    {
        if (!ApiInformation.IsMethodPresent("Windows.Security.Credentials.KeyCredential", "RequestSignForWindowAsync")) return 0;
        var window = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;
        return window is { IsVisible: true } && window.WindowState != WindowState.Minimized ? Native.Handle(window) : 0;
    }

    /// <summary>
    /// The prompt's owner. Windows centres the prompt on it and lets nobody move it, so it is an empty window over the
    /// whole screen that <paramref name="over"/> is on: the middle of that screen, wherever the window is on it.
    /// </summary>
    internal static HwndSource Place(nint over)
    {
        var area = System.Windows.Forms.Screen.FromHandle(over).WorkingArea;
        var place = new HwndSource(new HwndSourceParameters("Sessionwright", area.Width, area.Height)
        {
            PositionX = area.X, PositionY = area.Y, ParentWindow = over, // above it, and the prompt above both
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP
            ExtendedWindowStyle = 0x08000000 | 0x80 | 0x20, // NOACTIVATE, TOOLWINDOW, TRANSPARENT: clicks go through it
            UsesPerPixelOpacity = true, // with nothing in it: not seen
        });
        ShowWindow(place.Handle, 8 /* SW_SHOWNA */); // the prompt is not tied to a hidden one
        // Rescaled on the way to a screen with another scale: the prompt would be off the middle.
        if (Native.Bounds(place.Handle) != area) SetWindowPos(place.Handle, 0, area.X, area.Y, area.Width, area.Height, 0x0004 | 0x0010 /* NOZORDER, NOACTIVATE */);
        return place;
    }

    [DllImport("user32.dll")] static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] static extern bool EnableWindow(nint h, bool enable);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);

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
