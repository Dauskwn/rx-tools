using System;

internal sealed class ServerRoundState
{
    public string Key = "";
    public int RoundsLeft = -1;
    public int RoundTimeLeft = -1;
    public string RoundPhase = "";
    public string ModeName = "";
    public long ServerTime = 0;
    public bool IsCachedFallback;
    public long CacheAgeSec;
    public int ValidForSec = 90;
    public long UpdatedAt = 0;
    public long ReceivedTicks = 0;

    internal bool Is5KMode
    {
        get { return !string.IsNullOrEmpty(ModeName) && ModeName.IndexOf("5K", StringComparison.OrdinalIgnoreCase) >= 0; }
    }

    public int GetLiveRemainSec(long nowTicks)
    {
        if (RoundTimeLeft < 0) return -1;
        long sampleAge = (ServerTime > 0 && UpdatedAt > 0) ? Math.Max(0L, ServerTime - UpdatedAt) : 0L;
        long freq = System.Diagnostics.Stopwatch.Frequency;
        long elapsedSec = (freq > 0 && nowTicks > ReceivedTicks && ReceivedTicks > 0)
            ? (long)((nowTicks - ReceivedTicks) / (double)freq)
            : 0L;
        sampleAge += CacheAgeSec;
        if (sampleAge + elapsedSec > ValidForSec) return -1;
        return (int)Math.Max(0L, (long)RoundTimeLeft - sampleAge - elapsedSec);
    }
}
