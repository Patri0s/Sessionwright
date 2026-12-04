using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Sessionwright;

/// <summary>A file or folder of the server's, as its folder lists it.</summary>
public sealed record SftpEntry(string Name, string Path, bool IsFolder, bool IsLink, long? Size, DateTime? Modified)
{
    public string SizeText => IsFolder || Size is not { } bytes ? "" : Sftp.Size(bytes);
    public string ModifiedText => Modified?.ToString("g") ?? "";
}

/// <summary>The server said no to a request (no such folder, no permission), in its own words.</summary>
public sealed class SftpException(string message) : Exception(message);

/// <summary>
/// Folders of the server read over the SFTP protocol (version 3, its listing only), through Windows' ssh: "ssh -s host
/// sftp" signs in once, as the terminal does, and stays open while the window's file panel is. sftp.exe cannot be used
/// so: with its output not on a console it keeps all of it until it ends. The copying itself is scp's (see SshWindow).
/// </summary>
sealed class Sftp : IDisposable
{
    readonly Process _ssh;
    readonly Stream _in, _out;
    readonly SemaphoreSlim _one = new(1, 1); // one request and its answer at a time
    uint _id;

    Sftp(Process ssh) => (_ssh, _in, _out) = (ssh, ssh.StandardInput.BaseStream, ssh.StandardOutput.BaseStream);

    public int ProcessId => _ssh.Id;

    /// <summary>Starts <paramref name="command"/> (an ssh with "-s … sftp") and greets the server; its questions go to the pipe <paramref name="askPipe"/>.</summary>
    public static async Task<Sftp> OpenAsync(string command, string askPipe, Action<int> started, CancellationToken cancel)
    {
        var (exe, arguments) = BeforeConnecting.Split(command);
        var start = new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8,
        };
        // No terminal to ask in: every question goes to the window (force), on its own pipe.
        (start.Environment["SSH_ASKPASS"], start.Environment["SSH_ASKPASS_REQUIRE"], start.Environment["DISPLAY"], start.Environment[SshAskPass.Variable]) =
            (Environment.ProcessPath!, "force", "sessionwright", askPipe);
        var ssh = Process.Start(start) ?? throw new SftpException(Loc.Get("SshMissing"));
        started(ssh.Id);
        var said = new StringBuilder();
        ssh.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (said) said.AppendLine(e.Data); };
        ssh.BeginErrorReadLine();
        var sftp = new Sftp(ssh);
        try
        {
            using (cancel.Register(sftp.Dispose))
            {
                var init = new Packet(1);
                init.UInt(3);
                await sftp.SendAsync(init);
                var (type, _) = await sftp.ReceiveAsync();
                if (type != 2) throw new SftpException(Loc.Get("FilesNoSftp"));
            }
            return sftp;
        }
        catch (SftpException)
        {
            sftp.Dispose(); // signed in, but no SFTP there: its ssh is not left running
            throw;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or EndOfStreamException)
        {
            // ssh ended before the server answered: its own words say why (refused, no such host, a password declined).
            sftp.Dispose();
            cancel.ThrowIfCancellationRequested();
            await Task.Delay(150, CancellationToken.None);
            string why;
            lock (said) why = said.ToString();
            throw new SftpException(Ssh.ScpError(why) is { Length: > 0 } words ? words : Loc.Get("FilesNoSftp"));
        }
    }

    /// <summary>The server's full path for <paramref name="path"/> ("." is the account's home folder).</summary>
    public async Task<string> FullPathAsync(string path)
    {
        var request = new Packet(16);
        request.Text(path);
        var answer = (await AskAsync(request, 104))!; // null only for the end of a listing
        answer.UInt(); // count
        return answer.Text();
    }

    /// <summary>What is in the folder <paramref name="path"/>: folders first, then by name; without "." and "..".</summary>
    public async Task<List<SftpEntry>> ListAsync(string path)
    {
        var open = new Packet(11);
        open.Text(path);
        var handle = (await AskAsync(open, 102))!.Bytes();
        var entries = new List<SftpEntry>();
        try
        {
            while (true)
            {
                var read = new Packet(12);
                read.Bytes(handle);
                if (await AskAsync(read, 104, endOk: true) is not { } names) break;
                for (var n = names.UInt(); n > 0; n--)
                {
                    var name = names.Text();
                    names.Text(); // the long name, as ls -l writes it
                    var (size, permissions, modified) = names.Attributes();
                    if (name is "." or "..") continue;
                    var kind = permissions & 0xF000;
                    entries.Add(new SftpEntry(name, Join(path, name), kind == 0x4000, kind == 0xA000, size, modified));
                }
            }
        }
        finally
        {
            var close = new Packet(4);
            close.Bytes(handle);
            try { await AskAsync(close, 101); }
            catch (SftpException) { } // read already: a handle the server would not close is its own
        }
        return [.. entries.OrderByDescending(e => e.IsFolder).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    internal static string Join(string folder, string name) => folder.EndsWith('/') ? folder + name : folder + "/" + name;

    /// <summary>The folder above <paramref name="path"/>; null at the top.</summary>
    internal static string? Parent(string path)
    {
        var trimmed = path.TrimEnd('/');
        if (trimmed.Length == 0) return null;
        var cut = trimmed.LastIndexOf('/');
        return cut < 0 ? null : cut == 0 ? "/" : trimmed[..cut];
    }

    internal static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) (value, unit) = (value / 1024, unit + 1);
        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
    }

    /// <summary>One request, its answer of <paramref name="expected"/> type; a status other than OK throws with the server's words (end of a listing: null when <paramref name="endOk"/>).</summary>
    async Task<Reader?> AskAsync(Packet request, byte expected, bool endOk = false)
    {
        await _one.WaitAsync();
        try
        {
            var id = ++_id;
            request.SetId(id);
            await SendAsync(request);
            var (type, answer) = await ReceiveAsync();
            if (answer.UInt() != id) throw new IOException("An answer to another request");
            if (type == expected) return answer;
            if (type != 101) throw new IOException($"An answer of type {type}");
            var code = answer.UInt();
            if (code == 1 && endOk) return null; // SSH_FX_EOF
            if (code == 0 && expected == 101) return answer;
            var message = answer.Remaining > 4 ? answer.Text() : "";
            throw new SftpException(code switch
            {
                2 => Loc.Get("FilesNotFound"),
                3 => Loc.Get("FilesDenied"),
                _ => message.Length > 0 ? message : Loc.Format("FilesError", code),
            });
        }
        finally { _one.Release(); }
    }

    async Task SendAsync(Packet p)
    {
        var bytes = p.ToArray();
        await _in.WriteAsync(bytes);
        await _in.FlushAsync();
    }

    async Task<(byte Type, Reader Body)> ReceiveAsync()
    {
        var head = new byte[4];
        await _out.ReadExactlyAsync(head);
        var length = BinaryPrimitives.ReadUInt32BigEndian(head);
        if (length is 0 or > 1 << 24) throw new IOException("Not an SFTP answer");
        var body = new byte[length];
        await _out.ReadExactlyAsync(body);
        return (body[0], new Reader(body, 1));
    }

    public void Dispose()
    {
        try { if (!_ssh.HasExited) _ssh.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } // ended meanwhile
        _ssh.Dispose();
    }

    /// <summary>A request: its type, room for its id, then what is written.</summary>
    sealed class Packet
    {
        readonly MemoryStream _body = new();
        readonly bool _hasId;

        public Packet(byte type)
        {
            _body.WriteByte(type);
            _hasId = type != 1; // INIT has a version where the others have an id
            if (_hasId) UInt(0);
        }

        public void SetId(uint id)
        {
            var bytes = _body.GetBuffer();
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(1), id);
        }

        public void UInt(uint value)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, value);
            _body.Write(b);
        }

        public void Bytes(byte[] value)
        {
            UInt((uint)value.Length);
            _body.Write(value);
        }

        public void Text(string value) => Bytes(Encoding.UTF8.GetBytes(value));

        public byte[] ToArray()
        {
            var body = _body.ToArray();
            var all = new byte[4 + body.Length];
            BinaryPrimitives.WriteUInt32BigEndian(all, (uint)body.Length);
            body.CopyTo(all, 4);
            return all;
        }
    }

    /// <summary>An answer, read from the front.</summary>
    internal sealed class Reader(byte[] data, int at)
    {
        int _at = at;
        public int Remaining => data.Length - _at;

        public uint UInt()
        {
            var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(_at, 4));
            _at += 4;
            return value;
        }

        ulong ULong()
        {
            var value = BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(_at, 8));
            _at += 8;
            return value;
        }

        public byte[] Bytes()
        {
            var length = (int)UInt();
            var value = data.AsSpan(_at, length).ToArray();
            _at += length;
            return value;
        }

        public string Text() => Encoding.UTF8.GetString(Bytes());

        /// <summary>A file's attributes: what the panel shows of them.</summary>
        public (long? Size, uint Permissions, DateTime? Modified) Attributes()
        {
            var flags = UInt();
            long? size = (flags & 1) != 0 ? (long)ULong() : null;
            if ((flags & 2) != 0) _at += 8; // owner and group
            var permissions = (flags & 4) != 0 ? UInt() : 0;
            DateTime? modified = null;
            if ((flags & 8) != 0)
            {
                UInt(); // last read
                modified = DateTimeOffset.FromUnixTimeSeconds(UInt()).LocalDateTime;
            }
            if ((flags & 0x80000000) != 0)
                for (var n = UInt(); n > 0; n--) (_, _) = (Bytes(), Bytes());
            return (size, permissions, modified);
        }
    }
}
