using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;

namespace Sessionwright;

public enum VaultKind { None, Azure, Bitwarden, KeePass }

/// <summary>
/// A credential's password kept in a password manager instead of in data.json (<see cref="Credential.VaultSecret"/>):
/// an Azure Key Vault secret's address, "bitwarden:item" (name or id, read with the Bitwarden CLI) or
/// "keepass:file|entry" (read with KeePassXC's CLI, which opens KeePass 2 databases as well). The password that unlocks
/// Bitwarden or a database is asked for once and kept for this run of Sessionwright only.
/// </summary>
static class ExternalVaults
{
    const string Bitwarden = "bitwarden:", KeePass = "keepass:";

    public static (VaultKind Kind, string Item, string File) Parse(string? reference) => reference switch
    {
        null or "" => (VaultKind.None, "", ""),
        _ when reference.StartsWith(Bitwarden, StringComparison.OrdinalIgnoreCase) => (VaultKind.Bitwarden, reference[Bitwarden.Length..], ""),
        _ when reference.StartsWith(KeePass, StringComparison.OrdinalIgnoreCase) && reference.IndexOf('|') is var bar and > 0 =>
            (VaultKind.KeePass, reference[(bar + 1)..], reference[KeePass.Length..bar]),
        _ => (VaultKind.Azure, reference, ""),
    };

    /// <summary>The reference to keep, or null when there is nothing to read (no item named).</summary>
    public static string? Compose(VaultKind kind, string item, string file)
    {
        item = item.Trim();
        file = file.Trim().Trim('"');
        if (item.Length == 0) return null;
        return kind switch
        {
            VaultKind.Azure => item,
            VaultKind.Bitwarden => Bitwarden + item,
            VaultKind.KeePass => KeePass + file + "|" + item, // "|" is never in a Windows path
            _ => null,
        };
    }

    static string? _bitwardenSession;
    static readonly Dictionary<string, byte[]> KeePassKeys = new(StringComparer.OrdinalIgnoreCase); // under DPAPI

    /// <summary>Reading it now would ask for a password (a vault not unlocked in this run).</summary>
    public static bool Locked(string? reference) => Parse(reference) switch
    {
        { Kind: VaultKind.Bitwarden } => _bitwardenSession == null,
        { Kind: VaultKind.KeePass, File: var file } => !KeePassKeys.ContainsKey(file),
        _ => false,
    };

    /// <summary>
    /// The password the reference names. Failing, a CryptographicException that says why; the unlock prompt cancelled,
    /// a <see cref="MasterLockedException"/>.
    /// </summary>
    public static string Read(string reference) => Parse(reference) switch
    {
        { Kind: VaultKind.Bitwarden, Item: var item } => ReadBitwarden(item),
        { Kind: VaultKind.KeePass, Item: var entry, File: var file } => ReadKeePass(file, entry),
        _ => AzureVms.VaultSecret(reference),
    };

    static string ReadBitwarden(string item)
    {
        var exe = Find("bw.exe") ?? throw Failed("Bitwarden", Loc.Get("BitwardenMissing"));
        for (var again = false; ; again = true)
        {
            _bitwardenSession ??= UnlockBitwarden(exe, again);
            var (code, output, errors) = Run(exe, ["get", "password", item, "--nointeraction"], null, ("BW_SESSION", _bitwardenSession));
            if (code == 0) return output.TrimEnd('\r', '\n');
            // Locked meanwhile (bw lock, another unlock): once more with a new session.
            if (!again && errors.Contains("locked", StringComparison.OrdinalIgnoreCase))
            {
                _bitwardenSession = null;
                continue;
            }
            throw Failed("Bitwarden", errors);
        }
    }

    static string UnlockBitwarden(string exe, bool again)
    {
        string? error = again ? Loc.Get("VaultPasswordWrong") : null;
        while (true)
        {
            var password = Ask(Loc.Get("BitwardenUnlock"), error) ?? throw new MasterLockedException(Loc.Get("VaultLocked"));
            // Through the environment, not the command line: other programs of this account can read a command line.
            var (code, output, errors) = Run(exe, ["unlock", "--passwordenv", "SESSIONWRIGHT_BW", "--raw", "--nointeraction"], null,
                ("SESSIONWRIGHT_BW", password));
            if (code == 0 && output.Trim() is { Length: > 0 } session)
            {
                Run(exe, ["sync", "--nointeraction"], null, ("BW_SESSION", session)); // fresh items; offline, the cached ones do
                return session;
            }
            if (errors.Contains("not logged in", StringComparison.OrdinalIgnoreCase)) throw Failed("Bitwarden", Loc.Get("BitwardenLogin"));
            error = errors.Trim();
        }
    }

    static string ReadKeePass(string file, string entry)
    {
        var exe = Find("keepassxc-cli.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KeePassXC", "keepassxc-cli.exe"))
                  ?? throw Failed("KeePass", Loc.Get("KeePassMissing"));
        if (!File.Exists(file)) throw Failed("KeePass", Loc.Format("KeePassNoFile", file));
        string? error = null;
        while (true)
        {
            var password = KeePassKeys.TryGetValue(file, out var key) ? Store.Unprotect(key)
                : Ask(Loc.Format("KeePassUnlock", Path.GetFileName(file)), error) ?? throw new MasterLockedException(Loc.Get("VaultLocked"));
            var (code, output, errors) = Run(exe, ["show", "-q", "-s", "-a", "Password", file, entry], password + "\n");
            if (code == 0)
            {
                KeePassKeys[file] = Store.Protect(password);
                return output.TrimEnd('\r', '\n');
            }
            // Opened, but no such entry: the password was right.
            if (errors.Contains("entry", StringComparison.OrdinalIgnoreCase)) throw Failed("KeePass", errors);
            KeePassKeys.Remove(file);
            error = errors.Trim();
        }
    }

    static System.Security.Cryptography.CryptographicException Failed(string vault, string why)
    {
        Log.Info($"{vault}: {why.Trim()}");
        return new(Loc.Format("VaultReadFailed", vault, why.Trim()));
    }

    // From whichever thread asks: the prompt is the UI thread's, over the window in front.
    static string? Ask(string message, string? error) => Application.Current.Dispatcher.Invoke(() =>
        PasswordPrompt.Ask(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow,
            message, confirm: false, error, Loc.Get("VaultUnlock"), minLength: 0, Loc.Get("Password")));

    static string? Find(string name, params string[] more) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => { try { return Path.Combine(dir.Trim('"'), name); } catch (ArgumentException) { return ""; } })
            .Concat(more).FirstOrDefault(File.Exists);

    /// <summary>Runs a CLI and waits (the window painting meanwhile); arguments go one by one, never through a shell.</summary>
    static (int Code, string Output, string Errors) Run(string exe, string[] arguments, string? input, params (string Name, string Value)[] environment) =>
        Pump.Wait(Task.Run(async () =>
        {
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
            };
            foreach (var a in arguments) start.ArgumentList.Add(a);
            foreach (var (name, value) in environment) start.Environment[name] = value;
            Process process;
            try { process = Process.Start(start)!; }
            catch (System.ComponentModel.Win32Exception ex) { return (-1, "", ex.Message); } // blocked by policy, damaged
            using var _ = process;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (input != null) await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return (-1, "", Loc.Get("VaultTimeout"));
            }
            return (process.ExitCode, await output, await errors);
        }));
}
