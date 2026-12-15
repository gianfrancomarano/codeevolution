using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>
/// Indice Explorer per l’agente: RAM + SQLite in <c>.cmai/explorer-agent.db</c>.
/// Sync incrementale su fingerprint (length+mtime): aggiorna solo file cambiati (interni o esterni).
/// </summary>
public static class ExplorerContestoCache
{
    const int NessunTetto = int.MaxValue / 4;

    static readonly object Sync = new();
    static string? _radice;
    static string? _dumpTesto;
    static string? _dbPath;
    static SqliteConnection? _conn;
    static readonly Dictionary<string, string> FingerprintRam =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Legge un singolo file (sync fingerprint in cache). Non scarica tutta la solution.
    /// </summary>
    public static string LeggiCorpoFile(SolutionInfo? info, string path, CancellationToken ct = default)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory) || string.IsNullOrWhiteSpace(path))
            return "";

        lock (Sync)
        {
            AssicuraDbAperto(info.SolutionDirectory);
            ct.ThrowIfCancellationRequested();
            return SyncUnFile(path) ?? "";
        }
    }

    /// <summary>Assicura cache aggiornata e restituisce il dump completo (uso interno/manuale; non per chat).</summary>
    public static string AssicuraEOttieniDump(SolutionInfo? info, CancellationToken ct = default)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return "";

        lock (Sync)
        {
            AssicuraDbAperto(info.SolutionDirectory);
            var cambiato = SyncIncrementale(info, ct);
            if (cambiato || string.IsNullOrEmpty(_dumpTesto))
                _dumpTesto = CostruisciDumpDaDb(info);

            return _dumpTesto ?? "";
        }
    }

    static void AssicuraDbAperto(string solutionDirectory)
    {
        var radice = Path.GetFullPath(solutionDirectory);
        if (!string.Equals(_radice, radice, StringComparison.OrdinalIgnoreCase))
        {
            ChiudiDb();
            FingerprintRam.Clear();
            _dumpTesto = null;
            _radice = radice;
            ApriDb(radice);
            CaricaFingerprintDaDb();
        }
        else if (_conn == null)
        {
            ApriDb(radice);
            CaricaFingerprintDaDb();
        }
    }

    static string? SyncUnFile(string path)
    {
        if (!File.Exists(path) || SecretRedactor.EFileSensibile(path))
            return null;
        var full = Path.GetFullPath(path);
        var fp = FingerprintFile(full);
        if (fp == null)
            return null;

        if (FingerprintRam.TryGetValue(full, out var old) && old == fp && _conn != null)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT body FROM files WHERE path = $p;";
            cmd.Parameters.AddWithValue("$p", full);
            var o = cmd.ExecuteScalar();
            if (o is string s)
                return s;
        }

        string body;
        try { body = File.ReadAllText(full); }
        catch { return null; }

        UpsertFile(full, fp, body);
        FingerprintRam[full] = fp;
        _dumpTesto = null;
        return body;
    }

    /// <summary>Dopo una modifica interna: invalida un file così il prossimo Assicura lo rilegge.</summary>
    public static void SegnaFileModificato(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        lock (Sync)
        {
            try
            {
                var full = Path.GetFullPath(path!);
                FingerprintRam.Remove(full);
                _dumpTesto = null;
                if (_conn != null)
                {
                    using var cmd = _conn.CreateCommand();
                    cmd.CommandText = "DELETE FROM files WHERE path = $p;";
                    cmd.Parameters.AddWithValue("$p", full);
                    cmd.ExecuteNonQuery();
                }
            }
            catch
            {
                _dumpTesto = null;
            }
        }
    }

    public static void Chiudi()
    {
        lock (Sync)
        {
            ChiudiDb();
            FingerprintRam.Clear();
            _dumpTesto = null;
            _radice = null;
        }
    }

    static bool SyncIncrementale(SolutionInfo info, CancellationToken ct)
    {
        var radice = info.SolutionDirectory!;
        var files = FileSorgente.Elenca(radice, NessunTetto);
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cambiato = false;

        foreach (var path in files)
        {
            ct.ThrowIfCancellationRequested();
            if (!File.Exists(path) || SecretRedactor.EFileSensibile(path))
                continue;

            var full = Path.GetFullPath(path);
            visti.Add(full);
            var fp = FingerprintFile(full);
            if (fp == null)
                continue;

            if (FingerprintRam.TryGetValue(full, out var old) && old == fp)
                continue;

            string body;
            try { body = File.ReadAllText(full); }
            catch { continue; }

            UpsertFile(full, fp, body);
            FingerprintRam[full] = fp;
            cambiato = true;
        }

        // Rimossi dal disco
        var daRimuovere = new List<string>();
        foreach (var k in FingerprintRam.Keys)
        {
            if (!visti.Contains(k))
                daRimuovere.Add(k);
        }

        foreach (var k in daRimuovere)
        {
            FingerprintRam.Remove(k);
            DeleteFileRow(k);
            cambiato = true;
        }

        return cambiato;
    }

    static string CostruisciDumpDaDb(SolutionInfo info)
    {
        var radice = info.SolutionDirectory!;
        var sb = new StringBuilder();
        sb.AppendLine("### Solution Explorer (completa, da cache)");
        sb.AppendLine("Path: " + (info.SolutionPath ?? ""));
        sb.AppendLine("Directory: " + radice);
        sb.AppendLine("Nome: " + (info.SolutionName ?? ""));
        sb.AppendLine();
        sb.AppendLine("### Progetti");
        if (info.ProjectPaths != null)
        {
            foreach (var p in info.ProjectPaths)
                sb.AppendLine("- " + p);
        }

        var paths = new List<string>();
        if (_conn != null)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT path FROM files ORDER BY path;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!r.IsDBNull(0))
                    paths.Add(r.GetString(0));
            }
        }

        sb.AppendLine();
        sb.AppendLine("### Mappa file (" + paths.Count + ")");
        foreach (var f in paths)
            sb.Append("- ").Append(Relativo(radice, f).Replace('\\', '/')).Append('\n');

        sb.AppendLine();
        sb.AppendLine("### Corpi sorgente");
        var n = 0;
        if (_conn != null)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT path, body FROM files ORDER BY path;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var path = r.IsDBNull(0) ? "" : r.GetString(0);
                var body = r.IsDBNull(1) ? "" : r.GetString(1);
                if (string.IsNullOrEmpty(path))
                    continue;
                sb.Append("\n### File: ").Append(Relativo(radice, path))
                    .Append("\n```\n").Append(body).Append("\n```\n");
                n++;
            }
        }

        sb.AppendLine();
        sb.AppendLine("### Fine dump Explorer (" + n + " file con corpo, cache)");
        return sb.ToString();
    }

    static void ApriDb(string solutionDirectory)
    {
        var cmai = Path.Combine(solutionDirectory, ".cmai");
        Directory.CreateDirectory(cmai);
        _dbPath = Path.Combine(cmai, "explorer-agent.db");
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        };
        _conn = new SqliteConnection(cs.ToString());
        _conn.Open();
        using (var pragma = _conn.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL;";
            pragma.ExecuteNonQuery();
        }

        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS files (
  path TEXT PRIMARY KEY,
  fingerprint TEXT NOT NULL,
  body TEXT NOT NULL,
  updatedUtc TEXT NOT NULL
);";
        cmd.ExecuteNonQuery();
    }

    static void CaricaFingerprintDaDb()
    {
        FingerprintRam.Clear();
        if (_conn == null)
            return;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT path, fingerprint FROM files;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(0) || r.IsDBNull(1))
                continue;
            FingerprintRam[r.GetString(0)] = r.GetString(1);
        }
    }

    static void UpsertFile(string path, string fingerprint, string body)
    {
        if (_conn == null)
            return;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText =
            "INSERT OR REPLACE INTO files(path, fingerprint, body, updatedUtc) VALUES($p,$f,$b,$u);";
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$f", fingerprint);
        cmd.Parameters.AddWithValue("$b", body ?? "");
        cmd.Parameters.AddWithValue("$u", DateTime.UtcNow.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    static void DeleteFileRow(string path)
    {
        if (_conn == null)
            return;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM files WHERE path = $p;";
        cmd.Parameters.AddWithValue("$p", path);
        cmd.ExecuteNonQuery();
    }

    static void ChiudiDb()
    {
        try { _conn?.Dispose(); } catch { /* ignore */ }
        _conn = null;
        _dbPath = null;
    }

    static string? FingerprintFile(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            return fi.Length + ":" + fi.LastWriteTimeUtc.Ticks;
        }
        catch
        {
            return null;
        }
    }

    static string Relativo(string radice, string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(radice);
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full.Substring(root.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            // resta assoluto
        }

        return path;
    }
}
