using System.Diagnostics;
using System.Text;
using LLama;
using LLama.Common;
using LLama.Sampling;
using LLama.Native;
using SharpVoice.Core;

namespace SharpVoice.Refiner;

public sealed record LocalTiming(bool Warm, long ModelMs, long PromptMs, long GenerationMs, int PromptTokens, int ReusedTokens, int OutputTokens)
{
    public override string ToString() =>
        $"Model check/load ({(Warm ? "warm" : "cold")}): {ModelMs} ms\nPrompt: {PromptMs} ms ({ReusedTokens}/{PromptTokens} tokens reused)\nGeneration: {GenerationMs} ms ({OutputTokens} tokens)";
}

/// <summary>CPU-only Qwen. Keep weights and one cleanup instruction snapshot until idle.</summary>
public sealed class EmbeddedRefiner(HttpClient http) : IDisposable
{
    public const string ModelName = "qwen2.5-0.5b-instruct-q4_k_m";
    public const string ModelHash = "74a4da8c9fdbcd15bd1f6d01d621410d31c6fc00986f5eb687824e7b93d7a9db";
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly LocalModelStore models = new(http);
    private readonly SystemPromptCache systemCache = new();
    private LLamaWeights? cached;
    private string? cachedPath;
    private DateTime stamp;
    private Timer? expiry;
    private long lastUse;
    private bool disposed;
    private const int HoldMs = 60_000;

    private void ReleaseWeights()
    {
        systemCache.Dispose();
        cached?.Dispose(); cached = null; cachedPath = null;
    }
    private void Expire(object? unused)
    {
        if (!gate.Wait(0)) return; // The active request re-arms expiry.
        try
        {
            if (disposed) return;
            var remaining = HoldMs - (Environment.TickCount64 - lastUse);
            if (remaining > 0) expiry?.Change(remaining, Timeout.Infinite);
            else ReleaseWeights();
        }
        finally { gate.Release(); }
    }
    public void Dispose()
    {
        gate.Wait();
        try { disposed = true; expiry?.Dispose(); ReleaseWeights(); }
        finally { gate.Release(); }
    }

    internal static uint ContextBudget(int promptTokens) =>
        (uint)Math.Clamp(((promptTokens + 1024 + 256 + 511) / 512) * 512, 2048, 16384);

    public async Task<string> RefineAsync(string transcript, string instructions, Action<string> preview, CancellationToken ct, bool allowDownload = true, string model = "auto", bool cacheCleanup = false, Action<LocalTiming>? timing = null)
    {
        await gate.WaitAsync(ct);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var clock = Stopwatch.StartNew();
            var selected = LocalAiModels.Resolve(model);
            var path = await models.EnsureAsync(selected.Id, p => preview($"{p.Stage} {selected.Label}: {p.Percent}%"), ct, allowDownload);
            ct.ThrowIfCancellationRequested();
            var native = NativeRuntimeBundle.Ensure("llama");
            if (native is not null && !NativeLibraryConfig.LLama.LibraryHasLoaded)
                NativeLibraryConfig.All.WithLibrary(Path.Combine(native, "llama", "llama.dll"), Path.Combine(native, "llama", "mtmd.dll"))
                    .WithCuda(false).WithVulkan(false).WithAutoFallback(false);
            // ModelParams itself queries llama_max_devices; configure the loader first.
            var parameters = new ModelParams(path) { ContextSize = 16384, GpuLayerCount = 0 };
            var modified = File.GetLastWriteTimeUtc(path);
            var warm = cached is not null && cachedPath == path && stamp == modified;
            if (!warm)
            {
                ReleaseWeights();
                cached = LLamaWeights.LoadFromFile(parameters);
                cachedPath = path; stamp = modified;
            }
            var weights = cached!;
            var loaded = clock.ElapsedMilliseconds;
            long evaluated = 0;
            int total = 0, reused = 0;
            preview("Processing prompt…");
            // Include a template margin and the whole output budget. Never truncate the input.
            var promptTokens = weights.Tokenize(instructions, false, true, Encoding.UTF8).Length
                + weights.Tokenize(transcript, false, true, Encoding.UTF8).Length;
            parameters.ContextSize = ContextBudget(promptTokens);
            // Short prompts fit in one small batch, avoiding a 512-token scratch buffer.
            if (promptTokens <= 96) parameters.BatchSize = parameters.UBatchSize = 128;
            ct.ThrowIfCancellationRequested();
            var executor = new StatelessExecutor(weights, parameters)
            {
                ApplyTemplate = true, SystemMessage = instructions,
                SystemCache = cacheCleanup ? systemCache : null,
                PromptEvaluated = (count, hit) =>
                {
                    evaluated = clock.ElapsedMilliseconds;
                    total = count;
                    reused = hit;
                    preview("Generating text…");
                }
            };
            using var sampling = new DefaultSamplingPipeline { Temperature = 0.1f };
            var options = new InferenceParams { MaxTokens = 1024, SamplingPipeline = sampling, OverflowStrategy = ContextOverflowStrategy.ThrowException };
            var result = new StringBuilder();
            var tokens = 0;
            var throttle = new PreviewThrottle(preview);
            await foreach (var part in executor.InferAsync(transcript, options, ct))
            {
                ct.ThrowIfCancellationRequested();
                tokens++;
                result.Append(part);
                throttle.Publish(result);
            }
            ct.ThrowIfCancellationRequested();
            if (tokens >= options.MaxTokens) throw new InvalidDataException("Offline refinement reached its output limit. Nothing was inserted; the transcript is retained.");
            if (string.IsNullOrWhiteSpace(result.ToString())) throw new InvalidDataException("Offline refinement returned no text.");
            timing?.Invoke(new(warm, loaded, evaluated - loaded, clock.ElapsedMilliseconds - evaluated, total, reused, tokens));
            return result.ToString().Trim();
        }
        finally
        {
            if (!disposed && cached is not null)
            {
                lastUse = Environment.TickCount64;
                expiry ??= new Timer(Expire);
                expiry.Change(HoldMs, Timeout.Infinite);
            }
            gate.Release();
        }
    }

    internal Task<string> EnsureModelAsync(Action<string> status, CancellationToken ct, bool allowDownload = true, string? testPath = null)
    {
        return testPath is null ? models.EnsureAsync("auto", p => status($"{p.Stage}: {p.Percent}%"), ct, allowDownload)
            : models.EnsureAtPathAsync(LocalAiModels.Default, testPath, p => status($"{p.Stage}: {p.Percent}%"), ct, allowDownload);
    }
}
