using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace CodeMasterAI.Helper;

/// <summary>
/// Simple file-based analysis cache stored under .cmai/cache using file-hash as key.
/// Stores arbitrary JSON-serializable results.
/// </summary>
public static class AnalysisCache
{
    private static readonly object Sync = new object();

    public static string EnsureCacheFolder(string solutionDirectory)
    {
        var dir = Path.Combine(solutionDirectory, ".cmai", "cache");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void Put(string solutionDirectory, string fileHash, object result)
    {
        if (string.IsNullOrWhiteSpace(fileHash) || result == null) return;
        try
        {
            var dir = EnsureCacheFolder(solutionDirectory);
            var path = Path.Combine(dir, fileHash + ".json");
            lock (Sync)
            {
                var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = false });
                File.WriteAllText(path, json);
            }
        }
        catch
        {
            // ignore cache errors
        }
    }

    public static T? Get<T>(string solutionDirectory, string fileHash) where T : class
    {
        if (string.IsNullOrWhiteSpace(fileHash)) return null;
        try
        {
            var dir = EnsureCacheFolder(solutionDirectory);
            var path = Path.Combine(dir, fileHash + ".json");
            if (!File.Exists(path)) return null;
            lock (Sync)
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<T>(json);
            }
        }
        catch
        {
            return null;
        }
    }

    public static void EvictOld(string solutionDirectory, int maxFiles = 1000)
    {
        try
        {
            var dir = EnsureCacheFolder(solutionDirectory);
            var files = new DirectoryInfo(dir).GetFiles("*.json");
            if (files.Length <= maxFiles) return;
            Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            for (int i = 0; i < files.Length - maxFiles; i++)
            {
                try { files[i].Delete(); } catch { }
            }
        }
        catch { }
    }
}
