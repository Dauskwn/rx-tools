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
    internal bool Direct;
    internal long RequestMs;
    internal ServerRoundState PendingJump;

    internal bool Is5KMode
    {
        get { return !string.IsNullOrEmpty(ModeName) && ModeName.IndexOf("5K", StringComparison.OrdinalIgnoreCase) >= 0; }
    }

    internal long Age(long nowTicks)
    {
        long sampleAge = (ServerTime > 0 && UpdatedAt > 0) ? Math.Max(0L, ServerTime - UpdatedAt) : 0L;
        long freq = System.Diagnostics.Stopwatch.Frequency;
        long elapsedSec = (freq > 0 && nowTicks > ReceivedTicks && ReceivedTicks > 0)
            ? (long)((nowTicks - ReceivedTicks) / (double)freq)
            : 0L;
        return sampleAge + CacheAgeSec + elapsedSec;
    }

    internal bool Fresh(long now)
    {
        return !IsCachedFallback && ReceivedTicks > 0 && Age(now) <= ValidForSec;
    }

    internal bool WaitingForOutcome(long now)
    {
        // 5K 的 00:00 可持续数分钟，必须由状态站明确报告归零，不能用本地校准值推断。
        return Is5KMode && RoundPhase == "回合中" && RoundTimeLeft == 0 && Fresh(now);
    }

    public int GetLiveRemainSec(long nowTicks)
    {
        long age = Age(nowTicks);
        if (RoundTimeLeft < 0 || age > ValidForSec) return -1;
        return (int)Math.Max(0L, (long)RoundTimeLeft - age);
    }
}
