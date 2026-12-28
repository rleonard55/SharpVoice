using SharpVoice.App;
using SharpVoice.Core;
using SharpVoice.Platform.Windows;
using SharpVoice.Refiner.Auth;
using SharpVoice.UI;

internal static partial class WindowsHelpSmoke
{
    // The real NativeDesktop -> SharpVoiceApp hotkey entry point, in an isolated
    // Windows desktop with a synthetic capture driver and blocked network.
    public static void RunMicrophoneRecoveryApp(string model)
    {
        var isolated = CreateDesktopW("SharpVoiceMicRecovery" + Guid.NewGuid().ToString("N"), 0, 0, 0, 0x10000000, 0);
        if (isolated == 0) throw new Exception("Cannot create isolated recovery desktop.");
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (SetThreadDesktop(isolated) == 0) throw new Exception("Cannot enter isolated recovery desktop.");
                CheckMicrophoneRecoveryApp(model);
            }
            catch (Exception ex) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
        });
        thread.Start(); thread.Join(); CloseDesktop(isolated); failure?.Throw();
    }

    private static void CheckMicrophoneRecoveryApp(string model)
    {
        var root = Directory.CreateTempSubdirectory("sharpvoice-recovery-app-");
        var modelRoot = Path.Combine(root.FullName, "models"); Directory.CreateDirectory(modelRoot);
        File.Copy(model, Path.Combine(modelRoot, "ggml-tiny.en-q5_1.bin"));
        try
        {
            var config = new AppConfig { Backend = "none", MicrophoneActivation = "keep_ready", SpeechModel = "tiny.en-q5_1",
                LiveTranscription = false, WakePhrasesEnabled = false };
            using var http = new HttpClient(new RejectNetwork());
            using var auth = new ChatGptAuthManager(http);
            using var desktop = new NativeDesktop(config);
            desktop.Initialize(false, false, audioFeedback: false);
            using var drivers = new MicrophoneActivationChecks.Drivers
            {
                OpenFailure = new System.Runtime.InteropServices.COMException("PRIVATE_FIXTURE", unchecked((int)0x80070005))
            };
            var inserted = 0;
            var env = new VoiceEnvironment
            {
                CreateRecorder = settings => drivers.Recorder(true, settings.MaxRecordingSeconds),
                CaptureTarget = () => new(1, (uint)(Environment.ProcessId + 1), 1, "notepad"),
                CaptureSelection = (_, _) => Task.FromResult<SelectionSnapshot?>(null),
                Insert = (_, _, _, _, _, _) => { inserted++; return Task.CompletedTask; },
                ModelDirectory = modelRoot, HistoryPath = Path.Combine(root.FullName, "history.bin"),
                EditorIntegration = false, TrimMemory = () => { }
            };
            using var app = new SharpVoiceApp(config, desktop, http, auth, env);
            app.Start(null); Wait(app.Preparation, 30);
            Until(() => app.UpdateIdle, 10);
            if(app.IsMicrophoneReady || drivers.Count != 0) throw new Exception("Failed startup falsely reported microphone ready.");
            // No settings edit or new recorder: the very next user hotkey reconnects.
            desktop.VoicePressed!(VoiceMode.Dictation);
            var next = drivers.Next(); Wait(next, 5); var current = next.Result;
            Wait(current.Started.Task, 5); Until(() => app.IsMicrophoneReady, 5); Pump();
            desktop.CancelRequested!(); Until(() => app.UpdateIdle, 15);
            // Idle authorized capture auto reconnects after invalidation.
            current.Fail(new System.Runtime.InteropServices.COMException("PRIVATE_FIXTURE", unchecked((int)0x88890004)));
            next = drivers.Next(); Wait(next, 5); current = next.Result;
            Wait(current.Started.Task, 5); Until(() => app.IsMicrophoneReady, 5); Pump();
            desktop.VoicePressed!(VoiceMode.Dictation); Pump();
            // A failed active gesture must cancel rather than replay.
            current.Fail(new System.Runtime.InteropServices.COMException("PRIVATE_FIXTURE", unchecked((int)0x88890004)));
            Wait(current.Closed.Task, 5); Until(() => app.UpdateIdle, 15);
            Wait(Task.Delay(400), 2);
            if (drivers.Count != 2 || app.IsMicrophoneReady) throw new Exception("Active fault automatically reopened or replayed capture.");
            desktop.VoicePressed!(VoiceMode.Dictation);
            next = drivers.Next(); Wait(next, 5); current = next.Result;
            Wait(current.Started.Task, 5); Until(() => app.IsMicrophoneReady, 5); Pump();
            desktop.CancelRequested!(); Until(() => app.UpdateIdle, 15);
            if (inserted != 0 || File.Exists(env.HistoryPath) || drivers.Count != 3)
                throw new Exception("Recovery created text, history or duplicate capture.");
            Console.WriteLine("PASS real app startup failure, same-hotkey recovery, idle transient reconnect, active cancellation and zero insertion.");
        }
        finally { root.Delete(true); }
    }
}
