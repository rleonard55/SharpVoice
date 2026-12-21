using SharpVoice.Audio;
using SharpVoice.Core;
using SharpVoice.Platform.Windows;
using SharpVoice.Refiner;
using SharpVoice.Speech;

internal static class PerformanceChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static Task Buffers()
    {
        var data = Enumerable.Range(0, 120 * 16000).Select(x => x / 2000000f).ToArray();
        using var blocks = new CaptureBlocks(data.Length);
        for (int i = 0; i < data.Length; i += 771)
            blocks.Write(i, data.AsSpan(i, Math.Min(771, data.Length - i)));
        var overlap = new float[128000];
        blocks.CopyTo(222222, overlap);
        Check(overlap.AsSpan().SequenceEqual(data.AsSpan(222222, overlap.Length)), "Cross-block draft differs.");
        using var result = new AudioRecording(blocks, data.Length, true);
        Check(data.AsSpan().SequenceEqual(result.Samples.Span), "Long recording changed.");
        result.Dispose();
        try { _ = result.Samples; throw new Exception("Disposed PCM was retained."); }
        catch (ObjectDisposedException) { }
        var draft = new IncrementalDraft();
        draft.Append("please keep last two", 0, 64000, true);
        Check(draft.NextStart == 48000, "Wrong overlap.");
        Check(draft.Append("last two words intact", 48000, 88000, true) == "please keep last two words intact", "Overlap duplicated.");
        Check(draft.Append("uncertain boundary", 72000, 112000, true) == "uncertain boundary", "Ambiguous prefix was guessed.");
        return Task.CompletedTask;
    }

    public static async Task VerifiedTail()
    {
        using var drivers = new MicrophoneActivationChecks.Drivers();
        using var recorder = drivers.Recorder(false, 120);
        await recorder.StartAsync();
        foreach (bool changed in new[] { false, true })
        {
            await recorder.BeginAsync();
            var driver = await drivers.Next();
            await driver.Emit(16000);
            int voiced = 0;
            using var draft = recorder.NextDraft(0, ref voiced, out _, out _, out _);
            Check(draft?.HasSpeech == true, "Draft missed speech.");
            await driver.Emit(new float[3200]); // high-pass filter settles
            await driver.Emit(new float[4800]);
            using var settled = recorder.NextDraft(0, ref voiced, out _, out _, out _);
            await driver.Emit(new float[800]);
            using var silent = recorder.NextDraft(0, ref voiced, out _, out _, out _);
            Check(silent is null, "Silent input caused duplicate preview.");
            await using var early = new VerifiedDecode(default);
            var started = false;
            var tail = recorder.EndAsync(default, pcm => early.Start(pcm, (_, _) => { started = true; return Task.FromResult("candidate"); }));
            Check(started, "No decode during tail capture.");
            if (changed) await driver.Emit(800);
            else await driver.Emit(new float[800]);
            using var final = await tail;
            var result = await early.CompleteAsync(final.Samples);
            Check(changed ? result is null : result == "candidate", "Tail verification failed.");
        }
        using var stop = new CancellationTokenSource();
        await using var cancel = new VerifiedDecode(stop.Token);
        var owner = new AudioRecording(System.Buffers.ArrayPool<float>.Shared.Rent(16), 16, true);
        cancel.Start(owner, async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ""; });
        stop.Cancel();
        try { await cancel.CompleteAsync(owner.Samples); throw new Exception("Canceled decode completed."); }
        catch (OperationCanceledException) { }
    }

    public static Task Preferences()
    {
        const string speech = "i  did not change INC123 , .5 or 3.14 !";
        Check(RefinementPolicy.Instant(speech, "prose") == "I did not change INC123, .5 or 3.14!", "Rules changed numbers, identifiers or negation.");
        Check(RefinementPolicy.Instant(speech, "code") == speech, "Code altered.");
        var settings = new AppConfig { CleanupLevel = "smart", CustomPrompt = "Use units", ProsePrompt = "No emojis" };
        var compact = PromptTemplates.For("prose", settings);
        Check(compact.StartsWith(PromptTemplates.CompactPrompt) && compact.Contains("Use units") && compact.Contains("No emojis"), "Lost custom preferences.");
        Check(PromptTemplates.For("prose", settings with { CleanupPrompt = "Custom master" }).StartsWith("Custom master"), "Custom prompt replaced.");
        Check(PromptTemplates.For("code", settings).StartsWith(DefaultPrompts.MasterPrompt), "Code prompt changed.");
        Check(EmbeddedRefiner.ContextBudget(30) == 2048 && EmbeddedRefiner.ContextBudget(9000) >= 10280 &&
            EmbeddedRefiner.ContextBudget(20000) == 16384, "Invalid context size.");
        Check(TextInjector.RemainingDelay(settings, 40) == 60 && TextInjector.RemainingDelay(settings, 140) == 0 &&
            TextInjector.RemainingDelay(settings with { AdaptivePaste = false }, 200) == 100 &&
            TextInjector.RemainingDelay(settings with { Injection = "typing" }, 200) == 100, "Paste mode ignored.");
        var path = Path.GetTempFileName();
        try
        {
            ConfigManager.Save(settings with { PasteDelayMs = 400 }, path);
            var loaded = ConfigManager.Load(path);
            Check(loaded.CleanupLevel == "smart" && loaded.AdaptivePaste, "Settings not persisted.");
            var legacy = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            legacy.Remove("adaptive_paste"); legacy.Remove("cleanup_level");
            File.WriteAllText(path, legacy.ToJsonString());
            loaded = ConfigManager.Load(path);
            Check(!loaded.AdaptivePaste && loaded.CleanupLevel == "advanced", "Legacy prompt or delay replaced.");
        }
        finally { File.Delete(path); }
        return Task.CompletedTask;
    }

    public static async Task WindowsVoice()
    {
        var settings = new AppConfig { AnswerVoice = AnswerVoices.WindowsDefault };
        settings.Validate();
        int local = 0, remote = 0;
        var engine = new AnswerSpeech((_, _, _, _) => { remote++; return Task.CompletedTask; },
            (_, _) => { local++; return Task.CompletedTask; });
        await engine.SpeakAsync("Fixture", settings.AnswerVoice, _ => { }, default);
        Check(remote == 0 && local == 1, "Local playback attempted remote speech.");
    }

    public static Task Preview()
    {
        const string partial = "{\"route\":\"answer\",\"text\":\"Line one\\nSecond";
        Check(SmartAskRefiner.PreviewAnswer(partial) == "Line one\nSecond", "Partial answer unavailable.");
        foreach (var bad in new[] { partial.Replace("answer", "insert"), partial + "\\", partial + "\\uD834",
            partial + "\",\"route\":\"answer\"}", "checking model", "{\"text\":\"hello" })
            Check(SmartAskRefiner.PreviewAnswer(bad) is null, "Unsafe preview.");
        try { SmartAskResult.Parse(partial); throw new Exception("Partial answer accepted as final."); }
        catch (InvalidDataException) { }
        return Task.CompletedTask;
    }
}
