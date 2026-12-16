using System.Windows;
using System.Windows.Threading;

namespace Sessionwright;

/// <summary>Waits for a task where the code cannot be async (a saved password read in passing), the window painting meanwhile.</summary>
static class Pump
{
    public static T Wait<T>(Task<T> task)
    {
        // Away from the UI thread there is nothing to paint: it simply waits.
        if (!task.IsCompleted && Application.Current?.Dispatcher.CheckAccess() == true)
        {
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
        }
        return task.GetAwaiter().GetResult();
    }
}
