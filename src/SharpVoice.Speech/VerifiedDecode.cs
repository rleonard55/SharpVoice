using System.Runtime.InteropServices;
using SharpVoice.Audio;

namespace SharpVoice.Speech;

/// <summary>Owns one speculative inference until the recorder confirms every PCM byte.</summary>
public sealed class VerifiedDecode(CancellationToken cancellation) : IAsyncDisposable
{
    private CancellationTokenSource? stop;
    private AudioRecording? forecast;
    private Task<string>? work;

    public void Start(AudioRecording predicted, Func<ReadOnlyMemory<float>, CancellationToken, Task<string>> recognize)
    {
        stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        forecast = predicted;
        work = recognize(predicted.Samples, stop.Token);
    }

    public async Task<string?> CompleteAsync(ReadOnlyMemory<float> actual)
    {
        if (work is null) return null;
        if (!MemoryMarshal.AsBytes(actual.Span).SequenceEqual(MemoryMarshal.AsBytes(forecast!.Samples.Span)))
        {
            await DisposeAsync();
            return null;
        }
        try { return await work.ConfigureAwait(false); }
        catch (Exception) when (!cancellation.IsCancellationRequested) { return null; }
        finally { await DisposeAsync(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (stop is null) return;
        stop.Cancel();
        if (work is not null)
        {
            try { await work.ConfigureAwait(false); }
            catch (Exception) { /* Speculation cannot prevent authoritative recognition. */ }
        }
        forecast?.Dispose(); forecast = null; work = null;
        stop.Dispose(); stop = null;
    }
}
