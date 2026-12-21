using System.Buffers;

namespace SharpVoice.Audio;

// Single owner. The capture thread never copies previous blocks as a recording grows.
// For typical utterances the first array passes directly to the recognizer.
internal sealed class CaptureBlocks : IDisposable
{
    private const int BlockSize = 1 << 18;
    private readonly List<float[]> blocks = new();
    private readonly int blockSize;
    public CaptureBlocks(int limit, bool wake = false)
    {
        blockSize = Math.Min(limit, wake ? 2 * BlockSize : BlockSize);
        blocks.Add(ArrayPool<float>.Shared.Rent(blockSize));
    }
    public Span<float> First => blocks[0].AsSpan(0, blockSize);
    public void Write(int offset, ReadOnlySpan<float> data)
    {
        while (!data.IsEmpty)
        {
            var index = Math.DivRem(offset, blockSize, out var at);
            if (index == blocks.Count) blocks.Add(ArrayPool<float>.Shared.Rent(blockSize));
            var n = Math.Min(data.Length, blockSize - at);
            data[..n].CopyTo(blocks[index].AsSpan(at));
            data = data[n..]; offset += n;
        }
    }
    public void CopyTo(int offset, Span<float> destination)
    {
        while (!destination.IsEmpty)
        {
            var index = Math.DivRem(offset, blockSize, out var at);
            var n = Math.Min(destination.Length, blockSize - at);
            blocks[index].AsSpan(at, n).CopyTo(destination);
            destination = destination[n..]; offset += n;
        }
    }
    public float[] TakeContiguous(int length)
    {
        if (blocks.Count == 1 && length <= blockSize)
        {
            var first = blocks[0]; blocks.Clear(); return first;
        }
        var result = ArrayPool<float>.Shared.Rent(length);
        try { CopyTo(0, result.AsSpan(0, length)); }
        catch { ArrayPool<float>.Shared.Return(result, true); throw; }
        Dispose();
        return result;
    }
    public void Dispose()
    {
        foreach (var block in blocks) ArrayPool<float>.Shared.Return(block, true);
        blocks.Clear();
    }
}
