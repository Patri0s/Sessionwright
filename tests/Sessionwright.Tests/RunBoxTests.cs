using Xunit;

namespace Sessionwright.Tests;

/// <summary>
/// The typed sign-out needs Run, not Start: which of them Win+R opened is told by the size of what changed on the remote
/// screen, as sampled on a 32 x 18 grid (see RdpSession.FitsRunBox).
/// </summary>
public class RunBoxTests
{
    const int Columns = 32, Rows = 18;

    // A screen of that size on which a box appeared, sampled where RdpSession.Sample reads it.
    static (int[] Before, int[] After) Appeared(int width, int height, int x, int y, int boxWidth, int boxHeight)
    {
        int[] before = new int[Columns * Rows], after = new int[Columns * Rows];
        for (var row = 0; row < Rows; row++)
        for (var column = 0; column < Columns; column++)
        {
            int px = 4 + (width - 8) * column / (Columns - 1), py = 4 + (height - 8) * row / (Rows - 1);
            if (px >= x && px < x + boxWidth && py >= y && py < y + boxHeight) after[row * Columns + column] = 0xFFFFFF;
        }
        return (before, after);
    }

    [Theory]
    [InlineData(1920, 1080, 1.0, 0, 780, 413, 237)]  // on a full-HD screen: 2-4 % of it
    [InlineData(800, 600, 1.0, 0, 320, 413, 237)]    // in a small session window: a fifth of the screen, and still Run
    [InlineData(1024, 700, 1.0, 0, 420, 413, 237)]
    [InlineData(2560, 1440, 1.5, 0, 1040, 620, 356)] // at 150 %
    [InlineData(3840, 2160, 2.0, 0, 1640, 826, 474)] // at 200 %
    public void RunIsRun(int width, int height, double scale, int x, int y, int boxWidth, int boxHeight)
    {
        var (before, after) = Appeared(width, height, x, y, boxWidth, boxHeight);
        Assert.True(RdpSession.FitsRunBox(before, after, width, height, scale));
    }

    [Theory]
    [InlineData(1920, 1080, 1.0, 640, 300, 640, 720)]  // Start of Windows 11
    [InlineData(1920, 1080, 1.0, 570, 300, 780, 720)]  // with its search open
    [InlineData(1920, 1080, 1.0, 0, 390, 1000, 650)]   // Start of Windows 10 with its tiles
    [InlineData(1920, 1080, 1.0, 0, 390, 300, 650)]    // and without them
    [InlineData(800, 600, 1.0, 80, 0, 640, 560)]       // Start in a small window
    [InlineData(2560, 1440, 1.5, 800, 300, 960, 1080)] // at 150 %
    public void StartIsNotRun(int width, int height, double scale, int x, int y, int boxWidth, int boxHeight)
    {
        var (before, after) = Appeared(width, height, x, y, boxWidth, boxHeight);
        Assert.False(RdpSession.FitsRunBox(before, after, width, height, scale));
    }

    // What else changed on the way (the clock, a taskbar button lighting up, the pointer) is not part of the box.
    [Fact]
    public void StrayPointsDoNotMakeRunLarger()
    {
        // As seen on a dev machine: Run at the bottom left of an 820 x 592 screen, and its button on the taskbar at 598,
        // two sampled rows high.
        var (before, after) = Appeared(820, 592, 16, 385, 398, 205);
        after[0 * Columns + 30] = 0xFFFFFF;  // top right
        after[16 * Columns + 22] = after[17 * Columns + 22] = 0xFFFFFF;
        after[16 * Columns + 23] = after[17 * Columns + 23] = 0xFFFFFF;
        Assert.True(RdpSession.FitsRunBox(before, after, 820, 592, 1));
        Assert.InRange(RdpSession.ChangedBox(before, after, 820, 592)!.Value.Width, 330, 430);
        var (startBefore, startAfter) = Appeared(1920, 1080, 640, 300, 640, 720);
        startAfter[0] = 0xFFFFFF;
        Assert.False(RdpSession.FitsRunBox(startBefore, startAfter, 1920, 1080, 1));
    }

    [Fact]
    public void NothingChangedIsNotRun() => Assert.False(RdpSession.FitsRunBox(new int[Columns * Rows], new int[Columns * Rows], 1920, 1080, 1));
}
