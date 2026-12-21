using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SharpVoice.Audio;
using SharpVoice.Speech;

// Use an offline corpus of public test fixtures only. Output contains transcripts for exact comparison.
internal static class ReplayBenchmark
{
    public static async Task Run(string model, string folder, string output)
    {
        if (!await ModelManager.VerifyAsync(model, ModelManager.HashFor("tiny.en-q5_1"), default))
            throw new InvalidDataException("Supply the pinned Tiny English Q5 model.");
        using var engine = new WhisperEngine();
        await engine.PreloadAsync(model, default);
        using var factory = new MicrophoneActivationChecks.Drivers();
        using var mic = factory.Recorder(false, 120);
        await mic.StartAsync();
        using var writer = new StreamWriter(output, false, new UTF8Encoding(false)) { AutoFlush = true };
        writer.WriteLine("id\tframes\taudio_sha256\tdecode_ms\ttext");
        var clips = Directory.GetFiles(folder, "*.pcm").Order(StringComparer.Ordinal).ToArray();
        if (clips.Length == 0) throw new InvalidDataException("Expected little-endian mono PCM16 at 16 kHz.");
        foreach (var file in clips)
        {
            var pcm = File.ReadAllBytes(file);
            if (pcm.Length % 2 != 0 || pcm.Length is 0 or > 3800000) throw new InvalidDataException("Invalid PCM fixture.");
            long before = GC.GetTotalAllocatedBytes(true);
            await mic.BeginAsync();
            var session = await factory.Next();
            if (file == clips[0]) Console.WriteLine($"First capture managed allocation incl. driver: {GC.GetTotalAllocatedBytes(true)-before} bytes");
            for (var pos = 0; pos < pcm.Length; pos += 640)
            {
                var data = new float[Math.Min(640, pcm.Length - pos) / 2];
                for (int i = 0; i < data.Length; ++i) data[i] = BitConverter.ToInt16(pcm, pos + i * 2) / 32768f;
                await session.Emit(data);
            }
            var end = mic.EndAsync(default);
            await session.Emit(new float[800]);
            using var audio = await end;
            if (audio.Samples.Length != pcm.Length / 2 + 800) throw new Exception("Dropped samples");
            var digest = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(audio.Samples.Span)));
            var start = Stopwatch.GetTimestamp();
            var text = await engine.TranscribeAsync(model, audio.Samples, "en", _ => { }, default);
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds.ToString("F3", CultureInfo.InvariantCulture);
            writer.WriteLine($"{Path.GetFileNameWithoutExtension(file)}\t{audio.Samples.Length}\t{digest}\t{elapsed}\t{string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}");
        }
        Console.WriteLine($"Completed {clips.Length} Standard replays.");
    }
}
