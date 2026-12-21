using SharpVoice.UI;

internal static class SuccessCueChecks
{
    public static Task QuestionAsset()
    {
        var wav = Read("follow-up-question");
        Check(BitConverter.ToUInt16(wav, 22) == 1 && BitConverter.ToUInt32(wav, 24) == 44100 && BitConverter.ToUInt16(wav, 34) == 16, "Question cue must match PCM output.");
        Check((wav.Length - 44) / 88200d is >= .26 and <= .28, "Question cue should be a short two-note chime.");
        Check(Peak(wav) > 100 && Peak(wav) < 5000, "Question cue should be audible and restrained.");
        Check(Energy(wav, .09, .14) == 0 && Energy(wav, 0, .07) > 0 && Energy(wav, .16, .24) > 0, "Question cue requires separated notes.");
        foreach (var name in new[] { "recording-start", "recording-stop", "warning", "insertion-success" }) Check(!wav.SequenceEqual(Read(name)), "Question cue must be distinct.");
        return Task.CompletedTask;
    }
    public static Task Asset()
    {
        // Validate the exact approved recording assets after embedding, including the original success chime.
        CheckCue("recording-start", 390, "62c9226bae000c63d2d16d58aa892e5963956d54d35367a13621959cd026b222", maxPeak: 5500);
        CheckCue("recording-stop", 445, "52b415d50e611c7d15287acf02084c53b3f9d10ab2687c051866d610e0ad3165");
        CheckCue("warning", 333, "200354548346baa38930f972ee760db6e9478cd7342d26729f3c234ecae24a7a");
        CheckCue("insertion-success", 215, "2ed0a1b0fb61db115e8faaf828725470bccd2970dbc7b373edad0d618103049e");
        return Task.CompletedTask;
    }

    public static Task PlaybackGain()
    {
        foreach (var name in new[] { "recording-start", "recording-stop", "warning", "insertion-success", "follow-up-question" })
        {
            var wav = Read(name);
            var pcm = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(wav.AsSpan(44));
            var original = pcm.ToArray();
            WaveOutCues.ApplyCueGain(pcm);
            for (var i = 0; i < pcm.Length; i++) Check(pcm[i] == original[i] / 2, $"Unexpected gain for {name} at sample {i}.");
            var before = original.Max(x => Math.Abs((int)x));
            Check(Peak(wav) == before / 2, $"{name} peak was not halved.");
        }
        return Task.CompletedTask;
    }

    private static void CheckCue(string name, int milliseconds, string hash, int maxPeak = 5000)
    {
        var wav = Read(name);
        Check(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(wav)) == hash, $"Unexpected audio for {name}.");
        Check(wav.Length >= 44 && wav.AsSpan(0, 4).SequenceEqual("RIFF"u8)
            && wav.AsSpan(8, 8).SequenceEqual("WAVEfmt "u8)
            && BitConverter.ToUInt32(wav, 16) == 16 && BitConverter.ToUInt16(wav, 20) == 1
            && BitConverter.ToUInt16(wav, 22) == 1 && BitConverter.ToUInt32(wav, 24) == 44100
            && BitConverter.ToUInt32(wav, 28) == 88200 && BitConverter.ToUInt16(wav, 32) == 2
            && BitConverter.ToUInt16(wav, 34) == 16 && wav.AsSpan(36, 4).SequenceEqual("data"u8)
            && BitConverter.ToUInt32(wav, 40) == wav.Length - 44, $"{name} must match prepared mono 44.1 kHz PCM16 output.");
        Check(Math.Abs((wav.Length - 44) / 88.2 - milliseconds) < 1, $"{name} duration changed.");
        Check(Peak(wav) > 100 && Peak(wav) < maxPeak, $"{name} should be audible and restrained.");
        Check(Energy(wav, 0, .025) > 100, $"{name} has excessive leading silence.");
    }

    private static byte[] Read(string name)
    {
        using var stream = typeof(NativeDesktop).Assembly.GetManifestResourceStream($"SharpVoice.UI.Assets.{name}.wav") ?? throw new Exception("Missing cue asset: " + name);
        using var result = new MemoryStream();
        stream.CopyTo(result);
        return result.ToArray();
    }
    private static int Peak(byte[] wav)
    {
        var peak = 0;
        for (var i = 44; i < wav.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(wav, i)));
        return peak;
    }
    private static double Energy(byte[] wav, double start, double end)
    {
        double energy = 0;
        for (var sample = (int)(start * 44100); sample < (int)(end * 44100); sample++)
        {
            var value = (double)BitConverter.ToInt16(wav, 44 + 2 * sample);
            energy += value * value;
        }
        return energy / ((end - start) * 44100);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}
