using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sessionwright;

/// <summary>How a use of a connection ended. Open: still going (or, read from the file, Sessionwright ended meanwhile).</summary>
public enum VisitEnd { Open, SignedOut, Disconnected, Ended, Failed }

/// <summary>One use of a connection: when, as whom, how long, and how it ended. No address and no password.</summary>
public class Visit
{
    public Guid ConnectionId { get; set; }
    /// <summary>The connection's name then: a connection deleted or renamed since still reads as it was.</summary>
    public string Name { get; set; } = "";
    public ConnectionProtocol Protocol { get; set; }
    public string? Account { get; set; }
    public DateTime Start { get; set; }
    public DateTime? End { get; set; }
    public VisitEnd How { get; set; }
    /// <summary>Why it failed or dropped, in the words the session showed.</summary>
    public string? Detail { get; set; }

    [JsonIgnore] public string When => Start.ToString("g");
    [JsonIgnore] public string Length => How == VisitEnd.Failed || End == null && How != VisitEnd.Open ? "" : History.Duration((End ?? DateTime.Now) - Start);
    [JsonIgnore] public string Result => Loc.Get(How switch
    {
        VisitEnd.Open => "VisitOpen",
        VisitEnd.SignedOut => "VisitSignedOut",
        VisitEnd.Disconnected => "VisitDisconnected",
        VisitEnd.Failed => "VisitFailed",
        _ => "VisitEnded",
    }) + (string.IsNullOrEmpty(Detail) ? "" : ": " + Detail);
}

/// <summary>
/// The connections' history: every session and terminal that signed in, and every connect that failed, newest last,
/// in history.json beside the data file (the latest <see cref="Kept"/>). Kept on this PC only.
/// </summary>
static class History
{
    public const int Kept = 1000;
    static List<Visit>? _visits;

    static string FilePath => Path.Combine(Path.GetDirectoryName(App.Store.Path)!, "history.json");

    /// <summary>Something was added or ended: an open history window shows it.</summary>
    public static event Action? Changed;

    public static IReadOnlyList<Visit> All => Load();

    static List<Visit> Load()
    {
        if (_visits != null) return _visits;
        try
        {
            _visits = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Visit>>(File.ReadAllText(FilePath)) ?? [] : [];
            // Open in the file: Sessionwright ended while it was, so when it ended is not known.
            foreach (var open in _visits.Where(v => v.How == VisitEnd.Open)) (open.How, open.Detail) = (VisitEnd.Ended, Loc.Get("VisitAppEnded"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"The history could not be read ({ex.Message}); a new one is started");
            _visits = [];
        }
        return _visits;
    }

    /// <summary>A session that signed in: open until <see cref="Finish"/>.</summary>
    public static Visit Begin(Connection c, string? account) => Add(new Visit
    {
        ConnectionId = c.Id, Name = c.Title, Protocol = c.Protocol, Account = string.IsNullOrEmpty(account) ? null : account, Start = DateTime.Now,
    });

    /// <summary>A connect that did not get to a sign-in.</summary>
    public static void Failed(Connection c, string? account, string reason) => Add(new Visit
    {
        ConnectionId = c.Id, Name = c.Title, Protocol = c.Protocol, Account = string.IsNullOrEmpty(account) ? null : account,
        Start = DateTime.Now, End = DateTime.Now, How = VisitEnd.Failed, Detail = FirstLine(reason),
    });

    public static void Finish(Visit v, VisitEnd how, string? detail = null)
    {
        if (v.How != VisitEnd.Open) return;
        (v.End, v.How, v.Detail) = (DateTime.Now, how, string.IsNullOrWhiteSpace(detail) ? null : FirstLine(detail));
        Save();
    }

    /// <summary>The last time <paramref name="c"/> was used (signed in), or null.</summary>
    public static Visit? Last(Connection c) => Load().LastOrDefault(v => v.ConnectionId == c.Id && v.How != VisitEnd.Failed);

    /// <summary>Forgets the history of one connection, or all of it.</summary>
    public static void Clear(Guid? connectionId)
    {
        Load().RemoveAll(v => connectionId == null || v.ConnectionId == connectionId);
        Save();
    }

    static Visit Add(Visit v)
    {
        var visits = Load();
        visits.Add(v);
        if (visits.Count > Kept) visits.RemoveRange(0, visits.Count - Kept);
        Save();
        return v;
    }

    static void Save()
    {
        try
        {
            // Beside it first: a write cut short (a crash, the power) leaves the history as it was, not unreadable.
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Load()));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The history was not saved: {ex.Message}");
        }
        Changed?.Invoke();
    }

    static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();

    /// <summary>"< 1 min", "42 min", "2 h 10 min".</summary>
    internal static string Duration(TimeSpan t) =>
        t < TimeSpan.FromMinutes(1) ? "< 1 min" : t < TimeSpan.FromHours(1) ? $"{(int)t.TotalMinutes} min" : $"{(int)t.TotalHours} h {t.Minutes} min";
}
