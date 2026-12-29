using System;

internal sealed class TimerService
{
    // 用单调计时源驱动手动计时，避免系统校时影响剩余秒数。
    static readonly System.Diagnostics.Stopwatch elapsed = System.Diagnostics.Stopwatch.StartNew();
    internal static DateTime Now { get { return DateTime.MinValue.AddDays(1).Add(elapsed.Elapsed); } }
    internal bool Running { get; private set; }
    internal bool Paused { get; private set; }
    internal int TotalSeconds = 1080, RemainingSeconds = 1080;
    internal DateTime StartedAt { get; private set; }
    DateTime endAt = DateTime.MinValue;
    double pausedRemainMs;
    long pausedElapsedMs;

    internal void Reset(bool start, DateTime now)
    {
        Running = start;
        Paused = false;
        RemainingSeconds = TotalSeconds;
        pausedRemainMs = TotalSeconds * 1000.0;
        pausedElapsedMs = 0;
        if (!start) return;
        StartedAt = now;
        endAt = now.AddSeconds(TotalSeconds);
    }

    internal void Stop()
    {
        Running = false;
        Paused = false;
    }

    internal bool Advance(DateTime now)
    {
        if (!Running || Paused) return false;
        int before = RemainingSeconds;
        RemainingSeconds = Math.Min(TotalSeconds, Math.Max(0, (int)Math.Ceiling((endAt - now).TotalSeconds)));
        if (RemainingSeconds == 0) Stop();
        return before != RemainingSeconds;
    }

    internal bool Seek(int targetSec, DateTime now)
    {
        int tot = Math.Max(1, TotalSeconds);
        int clamped = Math.Max(0, Math.Min(tot, targetSec));
        if (clamped == RemainingSeconds) return false;
        RemainingSeconds = clamped;
        if (clamped == 0) { Stop(); return true; }
        if (Running)
        {
            if (!Paused)
            {
                endAt = now.AddSeconds(clamped);
                StartedAt = now.AddSeconds(-(tot - clamped));
            }
            else
            {
                pausedRemainMs = clamped * 1000.0;
                pausedElapsedMs = Math.Max(0L, (long)(tot - clamped) * 1000L);
            }
        }
        return true;
    }

    internal void TogglePause(DateTime now)
    {
        if (!Running) return;
        if (!Paused)
        {
            double remMs = Math.Max(0.0, (endAt - now).TotalMilliseconds);
            if (remMs == 0) { RemainingSeconds = 0; Stop(); return; }
            pausedRemainMs = remMs;
            pausedElapsedMs = Math.Max(0L, (long)(now - StartedAt).TotalMilliseconds);
            RemainingSeconds = Math.Max(0, (int)Math.Ceiling(remMs / 1000.0));
            Paused = true;
        }
        else
        {
            double useMs = pausedRemainMs > 0 ? pausedRemainMs : (RemainingSeconds * 1000.0);
            StartedAt = now.AddMilliseconds(-pausedElapsedMs);
            endAt = now.AddMilliseconds(useMs);
            Paused = false;
        }
    }

    internal static float Pulse(int flash, DateTime start, DateTime now)
    {
        double period = flash == 3 ? 360.0 : flash == 2 ? 900.0 : 2000.0;
        double elapsed = Math.Max(0, (now - start).TotalMilliseconds);
        return (float)(0.65 + 0.35 * Math.Cos((elapsed % period) / period * Math.PI * 2.0));
    }
}
