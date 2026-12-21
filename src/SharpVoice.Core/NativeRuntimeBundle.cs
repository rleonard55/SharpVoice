using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace SharpVoice.Core;

/// <summary>One-file distribution; Windows loads verified native DLLs from a per-user versioned cache.</summary>
public static class NativeRuntimeBundle
{
    private static readonly object gate = new();
    private static readonly HashSet<string> extracted = [];
    private static string? cacheRoot;
    public static string? Ensure(string component = "whisper")
    {
        if (!OperatingSystem.IsWindows()) return null;
        lock (gate)
        {
            if (component is not ("whisper" or "llama" or "wake")) throw new ArgumentOutOfRangeException(nameof(component));
            if (extracted.Contains(component)) return cacheRoot;
            using var source = Assembly.GetEntryAssembly()?.GetManifestResourceStream("SharpVoice.NativeRuntime.zip");
            if (source is null) return null; // Library consumers can supply the standard NuGet runtime layout.
            var root = cacheRoot ??= Path.Combine(AppPaths.Root, "native", Convert.ToHexString(SHA256.HashData(source)));
            source.Position = 0;
            Directory.CreateDirectory(root);
            using var archive = new ZipArchive(source, ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var relative = entry.FullName.Replace('\\','/');
                if (!relative.StartsWith(component + "/", StringComparison.Ordinal) &&
                    !(extracted.Count == 0 && relative.StartsWith("cpp/", StringComparison.Ordinal))) continue;
                var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid bundled native library path.");
                using var data = entry.Open();
                var expected = SHA256.HashData(data);
                if (File.Exists(path))
                {
                    using var existing = File.OpenRead(path);
                    if (SHA256.HashData(existing).AsSpan().SequenceEqual(expected)) continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var input = entry.Open())
                    using (var output = File.Create(temporary)) input.CopyTo(output);
                    File.Move(temporary, path, overwrite: true);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            // Preload the designated app-local Microsoft redistributables before inference.
            // Explicit paths avoid relying on Visual Studio or a machine-wide VC install.
            if (extracted.Count == 0) foreach (var name in new[] { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll", "vcomp140.dll" })
            {
                var dependency = Path.Combine(root, "cpp", name);
                if (File.Exists(dependency)) _ = NativeLibrary.Load(dependency); // Keep loaded for process lifetime.
            }
            extracted.Add(component);
            return root;
        }
    }
}
