
namespace Notulist;

/// <summary>
/// Bewaakt één kanaal (microfoon of computergeluid): wanneer kwam er laatst spraak of geluid binnen? Met een
/// aanpassende ruisvloer, zoals bij het knippen: "spraak" = duidelijk boven de ruis.
/// </summary>
public sealed class SignalWatch(double minLevel, double deadLevel = 0.0003)
{
    /// <summary>Ondergrens voor spraak; de microfoontest past ze aan.</summary>
    public double MinLevel { get; set; } = minLevel;
    double _floor = 0.01;
    public DateTime LastActive { get; private set; } = DateTime.Now;
    /// <summary>Laatste keer dat er überhaupt signaal was (een gedempte microfoon geeft nullen of bijna nullen).</summary>
    public DateTime LastAlive { get; private set; } = DateTime.Now;
    public double Level { get; private set; }

    public void Reset(DateTime now)
    {
        LastActive = LastAlive = now;
        _floor = 0.01;
    }

    public bool Feed(double level, DateTime now)
    {
        Level = level;
        _floor = level < _floor ? level : _floor * 1.003 + 1e-6;
        if (level > deadLevel) LastAlive = now;
        var active = level > Math.Max(MinLevel, _floor * 3);
        if (active) LastActive = now;
        return active;
    }

    public double SilentFor(DateTime now) => (now - LastActive).TotalSeconds;
    public double DeadFor(DateTime now) => (now - LastAlive).TotalSeconds;
}

