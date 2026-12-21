namespace SharpVoice.App;

internal sealed partial class SharpVoiceApp
{
    private Timer? memoryTimer;
    private int decodedGeneration, reclaimedGeneration;
    private long idleAt;
    private Phase currentPhase = Phase.Starting;

    // Every operation returns to Idle on the message thread. There is no idle polling.
    private Phase phase
    {
        get => currentPhase;
        set
        {
            currentPhase = value;
            if (lifetime.IsCancellationRequested || value != Phase.Idle || generation == 0) return;
            idleAt = Environment.TickCount64;
            memoryTimer ??= new Timer(_ => desktop.Post(ReclaimIdleMemory));
            memoryTimer.Change(IdleDelay, Timeout.Infinite);
        }
    }

    // Keep recent dictation pages hot, but still reclaim silent and cancelled preloads.
    private int IdleDelay => Volatile.Read(ref decodedGeneration) == generation ? 120_000 : 2_000;

    private void ReclaimIdleMemory()
    {
        if (lifetime.IsCancellationRequested || phase != Phase.Idle || reclaimedGeneration == generation) return;
        var remaining = IdleDelay - (Environment.TickCount64 - idleAt);
        var idle = UpdateIdle;
        lock (liveGate) idle &= liveTranscription is null && liveStopping.IsCompleted;
        if (!idle || remaining > 0)
        {
            memoryTimer!.Change(Math.Max(1000, remaining), Timeout.Infinite);
            return;
        }
        reclaimedGeneration = generation;
        if (!config.WakePhrasesEnabled) speech.ReleaseIdle();
        environment.TrimMemory();
    }
}
