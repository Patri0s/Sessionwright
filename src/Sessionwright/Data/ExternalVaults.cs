using System.Collections.Concurrent;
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

    // Read from the workers of remote actions too (a sessions list of several hosts at once).
    static volatile string? _bitwardenSession;
    static readonly ConcurrentDictionary<string, byte[]> KeePassKeys = new(StringComparer.OrdinalIgnoreCase); // under DPAPI
    static readonly ConcurrentDictionary<string, (byte[] Secret, DateTime At)> Recent = new();

    /// <summary>Reading it now would ask for a password (a vault not unlocked in this run).</summary>
    public static bool Locked(string? reference) => Parse(reference) switch
    {
        { Kind: VaultKind.Bitwarden } => _bitwardenSession == null,
        { Kind: VaultKind.KeePass, File: var file } => !KeePassKeys.ContainsKey(file),
        _ => false,
    };

    /// <summary>
    /// <see cref="Read"/> under DPAPI, reused for a minute: a sessions list of many hosts sharing the credential reads
    /// the vault once, not once per host (a CLI start, a key derivation, a round trip to Azure each).
    /// </summary>
    public static byte[] ReadProtected(string reference, bool fresh = false)
    {
        if (!fresh && Recent.TryGetValue(reference, out var recent) && DateTime.UtcNow - recent.At < TimeSpan.FromMinutes(1)) return recent.Secret;
        var secret = Store.Protect(Read(reference));
        Recent[reference] = (secret, DateTime.UtcNow);
        return secret;
    }

    /// <summary>
    /// The password the reference names, read now. Failing, a CryptographicException that says why; the unlock prompt cancelled,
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
            errors = Why(code, output, errors);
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
            var password = Ask(Loc.Get("BitwardenUnlock"), error) ?? throw NotUnlocked();
            // Through the environment, not the command line: other programs of this account can read a command line.
            var (code, output, errors) = Run(exe, ["unlock", "--passwordenv", "SESSIONWRIGHT_BW", "--raw", "--nointeraction"], null,
                ("SESSIONWRIGHT_BW", password));
            if (code == 0 && output.Trim() is { Length: > 0 } session)
            {
                Run(exe, ["sync", "--nointeraction"], null, ("BW_SESSION", session)); // fresh items; offline, the cached ones do
                return session;
            }
            error = Why(code, output, errors);
            if (error.Contains("not logged in", StringComparison.OrdinalIgnoreCase)) throw Failed("Bitwarden", Loc.Get("BitwardenLogin"));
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
                : Ask(Loc.Format("KeePassUnlock", Path.GetFileName(file)), error) ?? throw NotUnlocked();
            var (code, output, errors) = KeePassRun(exe, ["show", "-q", "-s", "-a", "Password", file, entry], password);
            if (code == 0)
            {
                KeePassKeys[file] = Store.Protect(password);
                return output.TrimEnd('\r', '\n');
            }
            errors = Why(code, output, errors);
            // Not started or no answer (a database on a share that is gone): opening it again would only wait as long.
            if (code == -1) throw Failed("KeePass", errors);
            // Told apart by opening it alone, not by the message: keepassxc-cli speaks the system's language.
            if (KeePassRun(exe, ["ls", "-q", file], password).Code == 0)
            {
                KeePassKeys[file] = Store.Protect(password);
                throw Failed("KeePass", errors); // the password is right: the entry is not there
            }
            KeePassKeys.TryRemove(file, out _);
            error = errors;
        }
    }

    // The password through standard input, never on the command line; one line of UTF-8, which keepassxc-cli's QTextStream reads.
    // ponytail: KeePassXC before 2.8 (Qt 5) read it in the system code page: a password with letters beyond ASCII fails there.
    static (int Code, string Output, string Errors) KeePassRun(string exe, string[] arguments, string password) =>
        Run(exe, arguments, password + "\n");

    /// <summary>What a CLI said went wrong: its errors, else what it wrote, else its exit code.</summary>
    static string Why(int code, string output, string errors) =>
        errors.Trim() is { Length: > 0 } e ? e : output.Trim() is { Length: > 0 } o ? o : Loc.Format("VaultExitCode", code);

    static System.Security.Cryptography.CryptographicException Failed(string vault, string why)
    {
        Log.Info($"{vault}: {why.Trim()}");
        return new(Loc.Format("VaultReadFailed", vault, why.Trim()));
    }

    // Not asked from a worker: unlocking is the user's, when connecting or with Check.
    static MasterLockedException NotUnlocked() =>
        new(Loc.Get(Application.Current.Dispatcher.CheckAccess() ? "VaultLocked" : "VaultLockedInPassing"));

    // Asked on the UI thread only: from a remote action's worker (in passing) it counts as not unlocked.
    static string? Ask(string message, string? error) => !Application.Current.Dispatcher.CheckAccess() ? null :
        PasswordPrompt.Ask(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow,
            message, confirm: false, error, Loc.Get("VaultUnlock"), minLength: 0, Loc.Get("Password"));

    static string? Find(string name, params string[] more) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => dir.Trim('"'))
            // A relative entry (".") would be the current folder's: whatever lies there would get the master password.
            .Where(dir => { try { return Path.IsPathFullyQualified(dir); } catch (ArgumentException) { return false; } })
            .Select(dir => { try { return Path.Combine(dir, name); } catch (ArgumentException) { return ""; } })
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
