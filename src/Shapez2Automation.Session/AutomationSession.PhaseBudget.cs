using System.Diagnostics;

namespace Shapez2Automation;

internal sealed class MonotonicPhaseBudget
{
    private readonly Func<long> timestamp;
    private readonly long frequency;
    private long started;
    private TimeSpan duration;
    private bool freshPhaseStarted;

    internal MonotonicPhaseBudget(TimeSpan duration, Func<long>? timestamp = null, long? frequency = null)
    {
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        this.timestamp = timestamp ?? Stopwatch.GetTimestamp;
        this.frequency = frequency ?? Stopwatch.Frequency;
        if (this.frequency <= 0) throw new ArgumentOutOfRangeException(nameof(frequency));
        this.duration = duration;
        started = this.timestamp();
    }

    internal TimeSpan Remaining
    {
        get
        {
            long ticks = Math.Max(0, timestamp() - started);
            TimeSpan elapsed = TimeSpan.FromSeconds((double)ticks / frequency);
            return duration - elapsed;
        }
    }

    internal bool StartFreshPhase(TimeSpan phaseDuration)
    {
        if (freshPhaseStarted) return false;
        if (phaseDuration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(phaseDuration));
        duration = phaseDuration;
        started = timestamp();
        freshPhaseStarted = true;
        return true;
    }
}
