using System;
using System.IO;

namespace CodeMasterAI.Helper;

/// <summary>
/// Dati host in SQLite accanto all'exe; cache runtime in <c>.cmai-host</c>.
/// </summary>
public static class AppPaths
{
    public const string AppFolderName = "CodeMasterAI";
    public const string RuntimeFolderName = ".cmai-host";

    public static string ExeDirectory
    {
        get
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory ?? "";
            return Path.GetFullPath(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
    }

    /// <summary>Solo per migrazione da versioni precedenti.</summary>
    public static string LegacyAppDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);

    /// <summary>Cartella dati applicazione in %AppData%\CodeMasterAI</summary>
    public static string AppDataFolder
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string RuntimeRoot
    {
        get
        {
            var dir = Path.Combine(ExeDirectory, RuntimeFolderName);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LicenseShadowDirectory
    {
        get
        {
            var dir = Path.Combine(RuntimeRoot, "licenza-shadow");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string AiModelsFolder
    {
        get
        {
            var dir = Path.Combine(RuntimeRoot, "ai-modelli");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string AllegatiTempFolder
    {
        get
        {
            var dir = Path.Combine(RuntimeRoot, "allegati");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string WebView2UserDataFolder
    {
        get
        {
            var dir = Path.Combine(RuntimeRoot, "webview2-chat");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
