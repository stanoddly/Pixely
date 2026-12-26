namespace Pixely.App;

// Holds a browser app to AppControl.TargetFrameRate by choosing which animation frames it draws. The page calls once per refresh of the
// display. SDL does not know the refresh rate there, so it is estimated from the time between a skipped call and the next one. After a
// drawn one, the page may have missed refreshes.
internal sealed class AnimationFrameFilter
{
    private const double NanosecondsPerSecond = 1_000_000_000;

    // How much of a refresh early a frame may be drawn. About a half rounds the target to the nearest whole number of refreshes. A bit
    // more keeps jitter from deciding when the target lies in the middle, such as 30 frames a second on a 75 Hz display.
    private const double EarlyRefreshes = 0.6;

    // The share of a new measurement in the estimate, so one early or late call barely changes it.
    private const double Smoothing = 0.1;

    // A longer gap is not a refresh, because the page was hidden.
    private const double MaxRefreshNanoseconds = 50_000_000;

    private double _refreshNanoseconds;
    private ulong? _lastSkipped;
    private ulong? _lastDrawn;

    internal bool ShouldDraw(float? targetFrameRate, ulong nanoseconds)
    {
        if (_lastSkipped is { } lastSkipped && nanoseconds - lastSkipped <= MaxRefreshNanoseconds)
        {
            double measured = nanoseconds - lastSkipped;
            _refreshNanoseconds += (_refreshNanoseconds == 0 ? 1 : Smoothing) * (measured - _refreshNanoseconds);
        }

        if (targetFrameRate is { } target && _lastDrawn is { } lastDrawn && nanoseconds - lastDrawn + EarlyRefreshes * _refreshNanoseconds < NanosecondsPerSecond / target)
        {
            _lastSkipped = nanoseconds;
            return false;
        }

        _lastSkipped = null;
        _lastDrawn = nanoseconds;
        return true;
    }
}
