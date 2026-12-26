namespace Pixely;

public class AppControl
{
    public bool QuitRequested { get; private set; } = false;

    /// <summary>
    /// About how many frames a second the app draws, for one that would rather save power than draw on every refresh of the display.
    /// Null, the default, draws on every refresh. Pixely rounds the target to a whole number of refreshes, so 30 gives 30 on a 60 Hz
    /// display and 37.5 on a 75 Hz one, and a target above the refresh rate changes nothing. It can change while the app runs.
    /// Headless and test apps ignore it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a finite number above 0.</exception>
    public float? TargetFrameRate
    {
        get;
        set
        {
            if (value is { } targetFrameRate && !(float.IsFinite(targetFrameRate) && targetFrameRate > 0))
            {
                throw new ArgumentOutOfRangeException(nameof(value), targetFrameRate, "The target frame rate must be a finite number above 0.");
            }

            field = value;
        }
    }

    public void Quit()
    {
        QuitRequested = true;
    }
}
