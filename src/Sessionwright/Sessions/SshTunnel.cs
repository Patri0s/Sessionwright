using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Windows;

namespace Sessionwright;

/// <summary>
/// A remote desktop reached through an SSH connection: Windows' ssh forwards a free port of this PC (127.0.0.1 only) to
/// the server's RDP port, and the session connects to that port. It lasts as long as the session's connect does; a
/// reconnect opens a new one. ssh asks its questions (a new server's key, a password, a passphrase) through
/// <see cref="SshAskPass"/>, answered here as a terminal answers them.
/// </summary>
sealed class SshTunnel : IDisposable
{
    readonly Process _ssh;
    readonly CancellationTokenSource _closed = new();
    readonly StringBuilder _said = new();
    readonly Connection _via;
    readonly Func<Window?> _owner;
    readonly string? _config; // written for the connection it goes through, gone with the tunnel
    bool _passwordGiven, _jumpPasswordGiven;

    /// <summary>The port on 127.0.0.1 the session connects to.</summary>
    public int Port { get; }

    SshTunnel(Process ssh, int port, Connection via, Func<Window?> owner, string? config) => (_ssh, Port, _via, _owner, _config) = (ssh, port, via, owner, config);

    /// <summary>
    /// Starts ssh to <paramref name="via"/> with the forward to <paramref name="target"/>'s RDP port and waits until the
    /// port is open. Throws <see cref="TunnelException"/> with what to tell the user when it is not.
    /// </summary>
    public static async Task<SshTunnel> OpenAsync(Connection target, Connection via, Func<Window?> owner, CancellationToken cancel)
    {
        if (Ssh.Program() is not { } program) throw new TunnelException(Loc.Get("SshMissing"));
        if (!Store.TryParseAddress(target.Host, out var host, out _)) throw new TunnelException(Loc.Format("SshBadAddress", target.Address));
        var port = FreePort();
        var to = host.Contains(':') ? $"[{host}]" : host;
        // -N: no shell, only the forward. ExitOnForwardFailure (added for any forward): a port taken meanwhile ends ssh
        // with its reason instead of a session that connects to nothing.
        string[] forward = ["-N", "-L", $"127.0.0.1:{port}:{to}:{target.Port}"];
        var pipe = "sessionwright-tunnel-" + Guid.NewGuid().ToString("N");
        // The SSH connection may itself go through another: as its terminal does.
        if (!SshWindow.TryJumpOf(via, pipe, out var jump, out var config))
            throw new TunnelException(Loc.Get("SshJumpBad"));
        if (Ssh.CommandLine(program, via.Host, via.Port, SshWindow.UserOf(via), Ssh.KeyPath(via.SshKeyFile), jump, forward, config) is not { } command)
        {
            Delete(config);
            throw new TunnelException(Loc.Get("TunnelBadVia"));
        }
        var (exe, arguments) = BeforeConnecting.Split(command);
        var start = new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        // No terminal to ask in: every question goes to Sessionwright (force), on this tunnel's own pipe.
        (start.Environment["SSH_ASKPASS"], start.Environment["SSH_ASKPASS_REQUIRE"], start.Environment["DISPLAY"], start.Environment[SshAskPass.Variable]) =
            (Environment.ProcessPath!, "force", "sessionwright", pipe);
        Process ssh;
        try { ssh = Process.Start(start) ?? throw new TunnelException(Loc.Get("TunnelBadVia")); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Delete(config);
            throw new TunnelException(Loc.Format("SshNotStarted", ex.Message));
        }
        catch (TunnelException)
        {
            Delete(config);
            throw;
        }
        var tunnel = new SshTunnel(ssh, port, via, owner, config);
        ssh.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (tunnel._said) tunnel._said.AppendLine(e.Data);
        };
        ssh.BeginErrorReadLine();
        ssh.BeginOutputReadLine();
        int[] children = [ssh.Id];
        _ = SshAskPass.ServeAsync(pipe, tunnel.Answer, () => children, tunnel._closed.Token);
        Log.Info($"{target.Title}: tunnel through {via.Title} to {target.Address} on 127.0.0.1:{port}");
        try
        {
            await tunnel.WaitOpenAsync(cancel);
            return tunnel;
        }
        catch
        {
            tunnel.Dispose();
            throw;
        }
    }

    /// <summary>Until ssh listens on the port: ended meanwhile, it says why; a while without either, it is given up.</summary>
    async Task WaitOpenAsync(CancellationToken cancel)
    {
        // Long enough for a password or a new server's key to be answered by the user.
        var deadline = DateTime.Now + TimeSpan.FromMinutes(3);
        while (!Listening(Port))
        {
            if (_ssh.HasExited)
            {
                await Task.Delay(150, CancellationToken.None); // its last lines
                string said;
                lock (_said) said = _said.ToString();
                var why = Ssh.Explain(said, _ssh.ExitCode);
                Log.Info($"{_via.Title}: the tunnel's ssh ended with code {_ssh.ExitCode} ({why})");
                throw new TunnelException(Loc.Format("TunnelFailed", _via.Title,
                    why is SshEnd.Failed or SshEnd.Ended ? Loc.Format("TunnelEndedCode", _ssh.ExitCode) : Loc.Get($"SshEnd{why}Title")));
            }
            if (DateTime.Now > deadline) throw new TunnelException(Loc.Format("TunnelFailed", _via.Title, Loc.Get("SshEndTimedOutTitle")));
            await Task.Delay(250, cancel);
        }
    }

    /// <summary>What ssh asked, answered as a terminal answers: the key of a server not seen before by the user, the account's saved password once, anything else asked for.</summary>
    string? Answer(string question)
    {
        var owner = _owner();
        if (question.Contains("(yes/no", StringComparison.OrdinalIgnoreCase))
        {
            var trusted = Ssh.ParseHostKey(question) is { } key && owner != null
                ? HostKeyPrompt.Ask(owner, key)
                : Dialog.Confirm(owner, question.Trim(), Loc.Get("SshTrustHost"), DialogKind.Warning);
            return trusted ? "yes" : "no";
        }
        // The SSH connection's own account on its own host: its saved password, once (refused, it is asked for).
        var own = Ssh.AsksPasswordOf(question, _via.Host) && (SshWindow.UserOf(_via) is not { Length: > 0 } user || Ssh.AsksAbout(question, user));
        if (own && !_passwordGiven && Saved(_via) is { } password)
        {
            _passwordGiven = true;
            return password;
        }
        // The one it goes through asks: that one's saved password, once, for its own account.
        if (!own && !_jumpPasswordGiven && SshWindow.JumpOf(_via) is { } jump && Ssh.AsksPasswordOf(question, jump.Host)
            && (SshWindow.UserOf(jump) is not { Length: > 0 } jumpUser || Ssh.AsksAbout(question, jumpUser)) && Saved(jump) is { } jumpPassword)
        {
            _jumpPasswordGiven = true;
            return jumpPassword;
        }
        return PasswordPrompt.Ask(owner, question.Trim(), confirm: false, button: Loc.Get("Connect"), minLength: 0, label: Loc.Get("Password"));
    }

    static string? Saved(Connection c)
    {
        if (App.Store.Resolve(c).Credential is not { HasPassword: true } credential) return null;
        try { return Store.Unprotect(Store.SecretOf(credential)!); }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            Log.Info($"{c.Title}: the saved password could not be used for the tunnel ({ex.GetType().Name})");
            return null;
        }
    }

    static void Delete(string? file)
    {
        try { if (file != null) File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // left behind: it names a key file, no secret
    }

    /// <summary>A port of 127.0.0.1 nothing listens on now (the system's pick).</summary>
    static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    // Asked of the system, not by connecting: a test connection would make ssh open a channel to the server.
    static bool Listening(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port && IPAddress.IsLoopback(e.Address));

    // ponytail: a crash of Sessionwright leaves this ssh running (its port only on 127.0.0.1); a job object that ends
    // its processes with Sessionwright's if that ever matters.
    public void Dispose()
    {
        _closed.Cancel();
        try
        {
            if (!_ssh.HasExited) _ssh.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } // ended meanwhile
        _ssh.Dispose();
        Delete(_config);
    }
}

/// <summary>The tunnel did not open; the message says why, for the session's status screen.</summary>
sealed class TunnelException(string message) : Exception(message);
