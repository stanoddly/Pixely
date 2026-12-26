using static XdlSharp.Xdl;

namespace Pixely.App;

// Holds the frame loop to AppControl.TargetFrameRate by sleeping before a frame until it is due. The browser owns its frame loop, so
// AnimationFrameFilter skips frames there instead.
internal sealed class FramePacer
{
    private const double NanosecondsPerSecond = 1_000_000_000;

    private readonly Func<ulong> _getNanoseconds;
    private readonly Action<ulong> _sleep;
    private ulong? _lastDue;

    internal FramePacer()
        : this(SDL_GetTicksNS, SDL_DelayNS)
    {
    }

    internal FramePacer(Func<ulong> getNanoseconds, Action<ulong> sleep)
    {
        _getNanoseconds = getNanoseconds;
        _sleep = sleep;
    }

    // The refresh rate is the one whose vsync paces the loop, or 0 when none does or it is unknown.
    internal void WaitForNextFrame(float? targetFrameRate, double refreshRate)
    {
        if (targetFrameRate is not { } target)
        {
            _lastDue = null;
            return;
        }

        double interval = NanosecondsPerSecond / target;
        if (refreshRate > 0)
        {
            // Rounded to a whole number of refreshes, a half down, so every frame shows for equally many.
            double refreshes = Math.Ceiling(refreshRate / target - 0.5);
            if (refreshes <= 1)
            {
                // Vsync alone paces a frame on every refresh. A sleep would only make some of them late.
                _lastDue = null;
                return;
            }

            interval = refreshes * NanosecondsPerSecond / refreshRate;
        }

        ulong now = _getNanoseconds();
        // Counted from when the last frame was due and not from when it ran, so neither its work nor a late wake-up lowers the rate.
        ulong due = _lastDue is { } lastDue ? lastDue + (ulong)interval : now;
        if (due > now)
        {
            _sleep(due - now);
            _lastDue = due;
        }
        else
        {
            // The first frame, or one after a frame that took too long: the loop does not rush to catch up.
            _lastDue = now;
        }
    }
}
