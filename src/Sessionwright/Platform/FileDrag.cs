using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Automation;

namespace Sessionwright;

/// <summary>
/// A drag of one file or folder that is not on this PC yet, to Explorer or any program that takes files: it is fetched
/// only once it is dropped. Explorer asks for it on a thread of its own (IDataObjectAsyncCapability) and stays usable
/// meanwhile; WPF's own DataObject is sealed and cannot offer that.
/// </summary>
/// <remarks>
/// A StandardOleMarshalObject, so that other programs' calls come on the UI thread: it waits inside DoDragDrop then,
/// where COM still hands it calls, but a call on another thread that needs it would wait for ever.
/// </remarks>
/// <param name="path">Where the file will be once fetched.</param>
/// <param name="fetch">Fetches it there; false when it did not.</param>
/// <param name="taken">Explorer copied it from there: it is not needed any more. Not said for another program, which may work on it there.</param>
[ComVisible(true)]
sealed class FileDrag(string path, Func<Task<bool>> fetch, Action taken) : StandardOleMarshalObject, IDataObject, FileDrag.IDropSource, FileDrag.IDataObjectAsyncCapability
{
    const short Hdrop = 15; // CF_HDROP
    static readonly short Performed = (short)System.Windows.DataFormats.GetDataFormat("Performed DropEffect").Id;
    const int Ok = 0, Drop = 0x40100, Cancel = 0x40101, DefaultCursors = 0x40102; // DRAGDROP_S_…
    const int NotSupported = unchecked((int)0x80040003), BadFormat = unchecked((int)0x80040064), Fail = unchecked((int)0x80004005);
    const int LeftButton = 1, Copy = 1;

    bool _dropped, _onFolder, _extracting;
    Task<bool>? _fetching; // one for all who ask: a target may ask more than once

    /// <summary>Drags until the button is let go; the fetching may go on after it.</summary>
    public void Run() => _ = DoDragDrop(this, this, Copy, out _);

    // ---------- Where it waits ----------

    const string Folder = "Sessionwright-drag-";

    /// <summary>A folder in Temp for one drag, not made yet.</summary>
    public static string NewFolder() => Path.Combine(Path.GetTempPath(), Folder + Path.GetRandomFileName());

    /// <summary>Deletes a drag's folder; tried for a while, as an scp just stopped may still hold a file in it.</summary>
    public static async Task DeleteAsync(string folder)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 10)
                {
                    Log.Info($"A dragged file stays in Temp for now: {ex.Message}");
                    return;
                }
            }
            await Task.Delay(500).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// At start-up: the folders other programs were given and those a crash left, once nothing in them was written for a
    /// week. Not sooner: the file may be open in an editor, with changes that are nowhere else.
    /// </summary>
    public static void DeleteOld()
    {
        try
        {
            foreach (var folder in new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories(Folder + "*"))
            {
                if (folder.EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Append(folder).Max(f => f.LastWriteTimeUtc) < DateTime.UtcNow.AddDays(-7))
                    folder.Delete(recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info($"Old dragged files: {ex.Message}"); }
    }

    // ---------- What is dragged ----------

    public void GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        medium = default;
        if (QueryGetData(ref format) != Ok) throw new COMException(null, BadFormat);
        // Over a target it only says the name; fetched for the one it is dropped on. A folder of Explorer's asks for
        // the name once more in the drop itself, and hangs until it has it: fetched only when its thread asks.
        if (_dropped && (_extracting || !_onFolder) && !Pump.Wait(_fetching ??= fetch())) throw new COMException(null, Fail);
        medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = FileList(path) };
    }

    /// <summary>A DROPFILES with one path, in memory the receiver frees.</summary>
    static nint FileList(string path)
    {
        const int header = 20; // offset of the names, point, "in the frame", "names are Unicode"
        var bytes = new byte[header + (path.Length + 2) * 2];
        bytes[0] = header;
        bytes[16] = 1;
        Encoding.Unicode.GetBytes(path, 0, path.Length, bytes, header);
        var memory = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        return memory;
    }

    public int QueryGetData(ref FORMATETC format) => format.cfFormat == Hdrop && (format.tymed & TYMED.TYMED_HGLOBAL) != 0 ? Ok : BadFormat;

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET) throw new NotImplementedException();
        FORMATETC[] formats = [new() { cfFormat = Hdrop, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL }];
        Marshal.ThrowExceptionForHR(SHCreateStdEnumFmtEtc(1, formats, out var list));
        return list;
    }

    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new NotImplementedException();
    public int GetCanonicalFormatEtc(ref FORMATETC format, out FORMATETC same)
    {
        same = default;
        return 0x40130; // DATA_S_SAMEFORMATETC
    }

    public void SetData(ref FORMATETC format, ref STGMEDIUM medium, bool release)
    {
        // How Explorer says it is done: it does not call EndOperation for files.
        if (format.cfFormat == Performed && _extracting) taken();
        throw new NotImplementedException(); // not kept: the medium stays the caller's
    }

    public int DAdvise(ref FORMATETC format, ADVF flags, IAdviseSink sink, out int connection)
    {
        connection = 0;
        return NotSupported;
    }
    public void DUnadvise(int connection) => throw new COMException(null, NotSupported);
    public int EnumDAdvise(out IEnumSTATDATA? list)
    {
        list = null;
        return NotSupported;
    }

    // ---------- The drag ----------

    int IDropSource.QueryContinueDrag(bool escape, int keys)
    {
        if (escape) return Cancel;
        if ((keys & LeftButton) != 0) return Ok;
        (_dropped, _onFolder) = (true, OverFolder());
        return Drop;
    }

    int IDropSource.GiveFeedback(int effect) => DefaultCursors;

    /// <summary>
    /// The mouse is over a folder shown by Explorer (a window, the desktop), which copies on a thread of its own. Not over
    /// an item in it: that may be a program or a shortcut, started with the file as soon as it is dropped.
    /// </summary>
    // ponytail: a folder's icon counts as such an item, so Explorer waits for the download there; telling it from a program needs the shell's own item.
    static bool OverFolder()
    {
        var at = System.Windows.Forms.Cursor.Position;
        GetWindowThreadProcessId(WindowFromPoint(at), out var id);
        using var process = System.Diagnostics.Process.GetProcessById(id);
        if (!process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            for (var element = AutomationElement.FromPoint(new System.Windows.Point(at.X, at.Y)); element != null; element = TreeWalker.ControlViewWalker.GetParent(element))
                if (element.Current.ControlType == ControlType.ListItem) return false;
            return true;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException) { return false; } // not known: fetched in the drop, which any target can take
    }

    // ---------- Explorer's own thread ----------

    int IDataObjectAsyncCapability.SetAsyncMode(bool on) => Ok;
    int IDataObjectAsyncCapability.GetAsyncMode(out bool on)
    {
        on = true;
        return Ok;
    }
    int IDataObjectAsyncCapability.StartOperation(nint reserved)
    {
        _extracting = true;
        return Ok;
    }
    int IDataObjectAsyncCapability.InOperation(out bool now)
    {
        now = _extracting;
        return Ok;
    }
    int IDataObjectAsyncCapability.EndOperation(int result, nint reserved, int effects)
    {
        _extracting = false;
        taken();
        return Ok;
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("00000121-0000-0000-C000-000000000046")]
    interface IDropSource
    {
        [PreserveSig] int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)] bool escape, int keys);
        [PreserveSig] int GiveFeedback(int effect);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4")]
    interface IDataObjectAsyncCapability
    {
        [PreserveSig] int SetAsyncMode([MarshalAs(UnmanagedType.Bool)] bool on);
        [PreserveSig] int GetAsyncMode([MarshalAs(UnmanagedType.Bool)] out bool on);
        [PreserveSig] int StartOperation(nint reserved);
        [PreserveSig] int InOperation([MarshalAs(UnmanagedType.Bool)] out bool now);
        [PreserveSig] int EndOperation(int result, nint reserved, int effects);
    }

    [DllImport("user32.dll")]
    static extern nint WindowFromPoint(System.Drawing.Point at);

    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(nint window, out int process);

    [DllImport("ole32.dll")]
    static extern int DoDragDrop(IDataObject data, IDropSource source, int allowed, out int effect);

    [DllImport("shell32.dll")]
    static extern int SHCreateStdEnumFmtEtc(uint count, [MarshalAs(UnmanagedType.LPArray)] FORMATETC[] formats, out IEnumFORMATETC list);
}
