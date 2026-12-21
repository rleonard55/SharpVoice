using LLama.Native;

namespace LLama;

/// <summary>One in-memory system prefix per model. Caller serializes access and clears on model unload.</summary>
public sealed class SystemPromptCache : IDisposable
{
    private LLamaContext.SequenceState? snapshot;
    private LLamaToken[]? key;
    private LLamaWeights? owner;

    public void Dispose()
    {
        snapshot?.Dispose();
        snapshot = null;
        key = null;
        owner = null;
    }

    internal unsafe bool Restore(LLamaWeights weights, LLamaContext context, LLamaToken[] prefix)
    {
        if (snapshot == null || owner != weights || !prefix.SequenceEqual(key!)) return false;
        var bytes = context.NativeHandle.SetState((byte*)snapshot.DangerousGetHandle(), snapshot.Size, LLamaSeqId.Zero);
        GC.KeepAlive(snapshot);
        if (bytes == snapshot.Size) return true;
        context.NativeHandle.MemoryClear();
        Dispose();
        return false;
    }

    internal void Capture(LLamaWeights weights, LLamaContext context, LLamaToken[] prefix)
    {
        Dispose();
        if (context.NativeHandle.GetStateSize(LLamaSeqId.Zero) is 0 or > 48 * 1024 * 1024) return;
        snapshot = context.GetState(LLamaSeqId.Zero);
        owner = weights;
        key = prefix;
    }
}
