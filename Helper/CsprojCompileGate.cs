using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CodeMasterAI.Helper;

/// <summary>
/// Prima della scrittura: ogni Compile Include del csproj (non-SDK) deve esistere su disco
/// oppure essere prodotto nello stesso batch. Nuovi .cs/.vb richiedono Include se il progetto non è SDK.
/// </summary>
public static class CsprojCompileGate
{
    static readonly Regex RxCompileInclude = new Regex(
        @"<(Compile|EmbeddedResource)\s+Include\s*=\s*""([^""]+)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static void Valida(
        SolutionInfo info,
        IReadOnlyDictionary<string, string> nuoviContenuti,
        List<string> errori)
    {
        if (info == null || nuoviContenuti == null || nuoviContenuti.Count == 0 || errori == null)
            return;

        var batchPaths = new HashSet<string>(nuoviContenuti.Keys, StringComparer.OrdinalIgnoreCase);

        foreach (var kv in nuoviContenuti)
        {
            var ext = Path.GetExtension(kv.Key);
            if (!string.Equals(ext, ".csproj", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(ext, ".vbproj", StringComparison.OrdinalIgnoreCase))
                continue;

            ValidaIncludesNelProj(kv.Key, kv.Value ?? "", batchPaths, errori);
        }

        foreach (var path in nuoviContenuti.Keys)
        {
            var ext = Path.GetExtension(path);
            if (!string.Equals(ext, ".cs", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(ext, ".vb", StringComparison.OrdinalIgnoreCase))
                continue;

            // Solo file nuovi (non esistevano prima del batch).
            if (File.Exists(path))
                continue;

            var proj = TrovaProgettoPadre(path);
            if (string.IsNullOrWhiteSpace(proj))
                continue;

            string testoProj;
            if (nuoviContenuti.TryGetValue(proj, out var daBatch))
                testoProj = daBatch ?? "";
            else if (File.Exists(proj))
            {
                try { testoProj = File.ReadAllText(proj); }
                catch { continue; }
            }
            else
                continue;

            if (ESdkStyle(testoProj))
                continue;

            var dirProj = Path.GetDirectoryName(proj) ?? "";
            var rel = RelativoA(dirProj, path);
            if (string.IsNullOrWhiteSpace(rel))
                continue;

            if (IncludeContiene(testoProj, rel))
                continue;

            errori.Add(
                "CS2001 anticipato: il file nuovo «" + Path.GetFileName(path)
                + "» non è in <Compile Include> di " + Path.GetFileName(proj)
                + ". Aggiungi Include nello stesso batch oppure non creare il file.");
        }
    }

    static void ValidaIncludesNelProj(
        string percorsoProj,
        string testoProj,
        HashSet<string> batchPaths,
        List<string> errori)
    {
        if (string.IsNullOrWhiteSpace(testoProj))
            return;

        var dirProj = Path.GetDirectoryName(percorsoProj) ?? "";
        foreach (Match m in RxCompileInclude.Matches(testoProj))
        {
            var include = (m.Groups[2].Value ?? "").Trim().Replace('/', Path.DirectorySeparatorChar);
            if (include.Length == 0 || include.IndexOf('*') >= 0 || include.IndexOf('?') >= 0)
                continue;

            string full;
            try
            {
                full = Path.GetFullPath(Path.IsPathRooted(include)
                    ? include
                    : Path.Combine(dirProj, include));
            }
            catch
            {
                continue;
            }

            if (File.Exists(full) || batchPaths.Contains(full))
                continue;

            errori.Add(
                "CS2001 anticipato: «" + include + "» referenziato in "
                + Path.GetFileName(percorsoProj)
                + " ma assente su disco e non creato in questo batch. Crea il file nello stesso batch oppure togli l’Include.");
        }
    }

    static bool IncludeContiene(string testoProj, string relativo)
    {
        var norm = relativo.Replace('\\', '/');
        var alt = relativo.Replace('/', '\\');
        foreach (Match m in RxCompileInclude.Matches(testoProj ?? ""))
        {
            var inc = (m.Groups[2].Value ?? "").Trim().Replace('\\', '/');
            if (string.Equals(inc, norm, StringComparison.OrdinalIgnoreCase)
                || string.Equals(inc.Replace('/', '\\'), alt, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    static bool ESdkStyle(string testo)
    {
        if (string.IsNullOrWhiteSpace(testo))
            return false;
        try
        {
            var doc = XDocument.Parse(testo);
            var root = doc.Root;
            if (root == null)
                return false;
            var sdk = (string?)root.Attribute("Sdk");
            return !string.IsNullOrWhiteSpace(sdk);
        }
        catch
        {
            return testo.IndexOf("Sdk=", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    static string? TrovaProgettoPadre(string filePath)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            while (!string.IsNullOrWhiteSpace(dir))
            {
                var projs = Directory.GetFiles(dir, "*.csproj")
                    .Concat(Directory.GetFiles(dir, "*.vbproj"))
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (projs.Count > 0)
                    return Path.GetFullPath(projs[0]);
                var parent = Path.GetDirectoryName(dir);
                if (string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase))
                    break;
                dir = parent;
            }
        }
        catch
        {
            return null;
        }
        return null;
    }

    static string RelativoA(string dirBase, string full)
    {
        try
        {
            var a = Path.GetFullPath(dirBase).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var b = Path.GetFullPath(full);
            if (!b.StartsWith(a, StringComparison.OrdinalIgnoreCase))
                return Path.GetFileName(full) ?? full;
            return b.Substring(a.Length);
        }
        catch
        {
            return Path.GetFileName(full) ?? full;
        }
    }
}
