using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Sessionwright;

/// <summary>
/// The server's files beside the terminal: its folders read over SFTP (<see cref="Sftp"/>, one sign-in while the panel
/// is open), the copying both ways scp's, as for files dropped on the terminal. Files dropped on the panel go to the
/// folder it shows; a file double-clicked comes to Downloads, one dragged out goes where it is dropped.
/// </summary>
public partial class SshWindow
{
    Sftp? _sftp;
    Task<Sftp>? _opening; // its sign-in, while it lasts: one for all who ask meanwhile
    string? _folder; // the server's folder the panel shows (its full path)
    bool _reading;

    void Files_Click(object sender, RoutedEventArgs e) => ToggleFiles();

    void ToggleFiles()
    {
        if (FilesPanel.Visibility == Visibility.Visible)
        {
            (FilesPanel.Visibility, FilesSplitter.Visibility, FilesColumn.Width) = (Visibility.Collapsed, Visibility.Collapsed, new GridLength(0));
            _sftp?.Dispose(); // its own sign-in: not kept while nobody looks
            _sftp = null;
            Post(new { focus = true });
            return;
        }
        (FilesPanel.Visibility, FilesSplitter.Visibility, FilesColumn.Width) = (Visibility.Visible, Visibility.Visible, new GridLength(320));
        _ = ReadFolderAsync(_folder ?? ".");
    }

    async Task<Sftp> SftpAsync()
    {
        if (_sftp != null) return _sftp;
        Sftp sftp;
        try { sftp = await (_opening ??= OpenSftpAsync()); }
        finally { _opening = null; }
        // The panel was closed while it signed in: not kept for nobody.
        if (FilesPanel.Visibility != Visibility.Visible)
        {
            sftp.Dispose();
            throw new OperationCanceledException();
        }
        return _sftp = sftp;
    }

    Task<Sftp> OpenSftpAsync()
    {
        if (Ssh.Program() is not { } program) throw new SftpException(Loc.Get("SshMissing"));
        if (!TryJump(out var jump, out var config)) throw new SftpException(Loc.Get("SshJumpBad"));
        // -T: no terminal; -s: "sftp" is the server's SFTP service, not a command of its shell.
        if (Ssh.CommandLine(program, Connection.Host, Connection.Port, User, KeyFile, jump, ["-T", "-s"], config) is not { } command)
            throw new SftpException(Loc.Format("SshBadAddress", Connection.Address));
        Log.Info($"{Connection.Title}: SFTP for the file panel");
        (_passwordGiven, _jumpPasswordGiven) = (false, false); // a sign-in of its own: the saved passwords once more
        return Sftp.OpenAsync(command + " sftp", _pipe, id => _children.Add(id), _closed.Token);
    }

    /// <summary>Shows the folder <paramref name="path"/> (relative ones from the home folder there); the one shown stays when it cannot be read.</summary>
    async Task ReadFolderAsync(string path)
    {
        if (_reading) return;
        _reading = true;
        Said(Loc.Get("FilesLoading"));
        try
        {
            var sftp = await SftpAsync();
            var full = await sftp.FullPathAsync(path);
            var entries = await sftp.ListAsync(full);
            (_folder, FilesPath.Text, FilesList.ItemsSource) = (full, full, entries);
            FilesUp.IsEnabled = Sftp.Parent(full) != null;
            Said(entries.Count == 0 ? Loc.Get("FilesEmpty") : null);
        }
        catch (SftpException ex)
        {
            FilesPath.Text = _folder ?? "";
            Said(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Its ssh ended (the network went, the server restarted): the next read signs in anew.
            Log.Info($"{Connection.Title}: the file panel's SFTP ended ({ex.Message})");
            _sftp?.Dispose();
            _sftp = null;
            Said(Loc.Get("FilesLost"));
        }
        catch (OperationCanceledException) { } // the window was closed
        finally { _reading = false; }
    }

    void Said(string? text) => (FilesMessage.Text, FilesMessage.Visibility) = (text ?? "", text == null ? Visibility.Collapsed : Visibility.Visible);

    void FilesUp_Click(object sender, RoutedEventArgs e)
    {
        if (_folder != null && Sftp.Parent(_folder) is { } up) _ = ReadFolderAsync(up);
    }

    void FilesRefresh_Click(object sender, RoutedEventArgs e) => _ = ReadFolderAsync(_folder ?? ".");

    void FilesPath_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || FilesPath.Text.Trim() is not { Length: > 0 } typed) return;
        e.Handled = true;
        _ = ReadFolderAsync(typed);
    }

    void FilesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is SftpEntry entry) Open(entry);
    }

    void FilesList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Back) FilesUp_Click(sender, e);
        else if (e.Key == Key.Enter && FilesList.SelectedItem is SftpEntry entry) Open(entry);
        else return;
        e.Handled = true;
    }

    /// <summary>A folder opens in the panel, a file comes to Downloads; a link is opened as a folder, and downloaded when it is none.</summary>
    void Open(SftpEntry entry)
    {
        if (entry.IsFolder) _ = ReadFolderAsync(entry.Path);
        else if (entry.IsLink) _ = OpenLinkAsync(entry);
        else DownloadTo(entry, Downloads());
    }

    async Task OpenLinkAsync(SftpEntry entry)
    {
        try
        {
            await (await SftpAsync()).ListAsync(entry.Path); // only to know: a folder, or not
            _ = ReadFolderAsync(entry.Path);
        }
        catch (SftpException) { DownloadTo(entry, Downloads()); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { Said(Loc.Get("FilesLost")); }
        catch (OperationCanceledException) { } // the panel or the window was closed
    }

    static string Downloads() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    void DownloadTo(SftpEntry entry, string folder)
    {
        Directory.CreateDirectory(folder);
        Download(entry.Path, folder);
    }

    void FilesList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = FilesList.ContextMenu!;
        menu.Items.Clear();
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not SftpEntry entry)
        {
            e.Handled = true; // no menu on the empty part of the list
            return;
        }
        FilesList.SelectedItem = entry;
        void Add(string text, Wpf.Ui.Controls.SymbolRegular icon, Action run)
        {
            var item = new MenuItem { Header = text, Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = icon } };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        if (entry.IsFolder || entry.IsLink) Add(Loc.Get("FilesOpen"), Wpf.Ui.Controls.SymbolRegular.FolderOpen24, () => Open(entry));
        Add(Loc.Get("FilesDownloadHere"), Wpf.Ui.Controls.SymbolRegular.ArrowDownload24, () => DownloadTo(entry, Downloads()));
        Add(Loc.Get("FilesDownload"), Wpf.Ui.Controls.SymbolRegular.FolderArrowRight24, () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("TermDownloadTo") };
            if (Directory.Exists(Downloads())) dialog.InitialDirectory = Downloads();
            if (dialog.ShowDialog(this) == true) Download(entry.Path, dialog.FolderName);
        });
        Add(Loc.Get("FilesCopyPath"), Wpf.Ui.Controls.SymbolRegular.Copy24, () =>
        {
            try { Clipboard.SetText(entry.Path); }
            catch (System.Runtime.InteropServices.ExternalException) { } // another program holds the clipboard
        });
    }

    // ---------- Dragged out, to Explorer ----------

    (SftpEntry Entry, Point At)? _pressed; // where a drag may begin
    bool _dragging; // one of this panel's: not dropped back on this window
    readonly List<string> _dragged = []; // folders here a dragged file waits in for whom it was dropped on

    void FilesList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        _pressed = (e.OriginalSource as FrameworkElement)?.DataContext is SftpEntry entry ? (entry, e.GetPosition(FilesList)) : null;

    void FilesList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressed is not var (entry, at)) return;
        var way = e.GetPosition(FilesList) - at;
        if (Math.Abs(way.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(way.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pressed = null;
        // The name comes from the server: one that Windows cannot have (or that leads out of the folder) is not dragged.
        if (entry.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
        FilesList.ReleaseMouseCapture();
        var folder = Path.Combine(Path.GetTempPath(), "Sessionwright-" + Path.GetRandomFileName());
        _dragged.Add(folder);
        (_dragging, View.AllowExternalDrop) = (true, false); // the terminal would send it back to the server
        try { new FileDrag(Path.Combine(folder, entry.Name), () => FetchDraggedAsync(entry, folder), () => Dispatcher.BeginInvoke(() => DropDragged(folder))).Run(); }
        finally { (_dragging, View.AllowExternalDrop) = (false, true); }
    }

    // ponytail: through a folder here, so it is written twice; streaming it to Explorer needs SFTP reads of our own.
    async Task<bool> FetchDraggedAsync(SftpEntry entry, string folder)
    {
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notification.Problem(this, Loc.Format("ScpNotGotTitle", Connection.Title), ex.Message);
            return false;
        }
        // Explorer shows that it arrived; only a failure is said here.
        return await CopyAsync((jump, config) => Ssh.ScpDownloadArguments(Connection.Host, Connection.Port, User, entry.Path, folder, KeyFile, jump, config), "downloading a dragged item from the server",
            Loc.Format("ScpGettingTitle", Connection.Title), null, "", Loc.Format("ScpNotGotTitle", Connection.Title));
    }

    /// <summary>
    /// Deletes what a drag brought here: once Explorer has copied it, else when the window closes (another program may
    /// open the file from there after the drop).
    /// </summary>
    void DropDragged(string folder)
    {
        _dragged.Remove(folder);
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info($"A dragged file stays in {folder}: {ex.Message}"); }
    }

    void FilesUpload_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = Loc.Get("FilesUpload") };
        if (dialog.ShowDialog(this) == true) _ = UploadAsync(dialog.FileNames);
    }

    void Files_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = _folder != null && !_dragging && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Files_Drop(object sender, DragEventArgs e)
    {
        if (_folder != null && !_dragging && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) _ = UploadAsync(files);
    }

    /// <summary>To the folder shown; it is read again once they are there.</summary>
    async Task UploadAsync(IReadOnlyList<string> files)
    {
        if (_folder is not { } folder) return;
        await SendFilesAsync(files, folder);
        if (_folder == folder && FilesPanel.Visibility == Visibility.Visible) await ReadFolderAsync(folder);
    }
}
