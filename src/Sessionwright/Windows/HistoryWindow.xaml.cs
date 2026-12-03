using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace Sessionwright;

/// <summary>
/// The history of every connection, or of one: when it was used, as whom, how long, how it ended. Not a dialog; it
/// follows what happens while it is open. A double-click (or Enter) on a row connects again.
/// </summary>
public partial class HistoryWindow : FluentWindow
{
    readonly Connection? _only;

    public HistoryWindow(Connection? only)
    {
        InitializeComponent();
        Native.HideUntilRendered(this);
        _only = only;
        Title = Bar.Title = only == null ? Loc.Get("HistoryTitleAll") : Loc.Format("HistoryTitleOne", only.Title);
        ClearButton.Content = Loc.Get(only == null ? "HistoryClearAll" : "HistoryClearOne");
        Fill();
        History.Changed += OnChanged;
        Closed += (_, _) => History.Changed -= OnChanged;
    }

    void OnChanged() => Dispatcher.BeginInvoke(Fill);

    void Fill()
    {
        var words = SearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var shown = History.All.Where(v => _only == null || v.ConnectionId == _only.Id)
            .Where(v => words.All(w => $"{v.Name} {v.Account} {v.Result} {v.When}".Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .Reverse().ToList();
        List.ItemsSource = shown;
        var any = History.All.Any(v => _only == null || v.ConnectionId == _only.Id);
        EmptyText.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = Loc.Get(any ? "HistoryNoMatch" : "HistoryEmpty");
        ClearButton.IsEnabled = any;
        CountText.Text = Loc.Format("HistoryCount", shown.Count);
    }

    void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Fill();

    void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialog.Confirm(this, Loc.Get(_only == null ? "HistoryClearAllConfirm" : "HistoryClearOneConfirm"), Loc.Get("HistoryClear"), DialogKind.Warning, danger: true)) return;
        History.Clear(_only?.Id);
    }

    void List_MouseDoubleClick(object sender, MouseButtonEventArgs e) => ConnectAgain();

    void List_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ConnectAgain();
    }

    // The connection it was, if it is still there: a deleted one is only history.
    void ConnectAgain()
    {
        if (List.SelectedItem is Visit v && App.Store.Data.Connections.FirstOrDefault(c => c.Id == v.ConnectionId) is { } c) App.Sessions.Connect(c);
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
