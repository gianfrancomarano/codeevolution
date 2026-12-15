using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeMasterAI.Helper;

/// <summary>
/// Minimal SQLite-backed project index store placed in the solution root under .cmai\project.db.
/// Provides simple upsert and export to progetto.md. Designed for incremental extension.
/// </summary>
public static class ProjectIndexStore
{
    /// <summary>Enable or disable automatic indexing. Default: disabled to avoid heavy work on startup.</summary>
    public static bool Enabled { get; set; } = false;

    private static readonly object Sync = new object();
    private static string? _dbPath;
    private static SqliteConnection? _conn;
    private static Timer? _debounceTimer;

    public static string? DbPath => _dbPath;

    public static void OpenForSolution(string solutionDirectory)
    {
        if (string.IsNullOrWhiteSpace(solutionDirectory))
            throw new ArgumentNullException(nameof(solutionDirectory));
        lock (Sync)
        {
            Close();
            var cmai = Path.Combine(solutionDirectory, ".cmai");
            Directory.CreateDirectory(cmai);
            _dbPath = Path.Combine(cmai, "project.db");
            var cs = new SqliteConnectionStringBuilder { DataSource = _dbPath, Mode = SqliteOpenMode.ReadWriteCreate };
            _conn = new SqliteConnection(cs.ToString());
            _conn.Open();
            using var cmd = _conn.CreateCommand();
            // WAL for concurrency
            cmd.CommandText = "PRAGMA journal_mode=WAL;";
            cmd.ExecuteNonQuery();
            InitializeSchema();
        }
    }

    private static void IndexDepsForFile(string filePath)
    {
        if (_conn == null) return;
        try
        {
            // remove existing deps for this file
            using (var del = _conn.CreateCommand())
            {
                del.CommandText = "DELETE FROM deps WHERE filePath = $f;";
                del.Parameters.AddWithValue("$f", filePath);
                del.ExecuteNonQuery();
            }

            string text;
            try { text = File.ReadAllText(filePath); }
            catch { return; }

            var tree = CSharpSyntaxTree.ParseText(text);
            var root = tree.GetCompilationUnitRoot();
            var idents = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.IdentifierNameSyntax>())
            {
                var n = id.Identifier.Text;
                if (!string.IsNullOrWhiteSpace(n))
                    idents.Add(n);
            }

            using var tx = _conn.BeginTransaction();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO deps(filePath,dependsOn) VALUES($f,$d);";
            var pF = cmd.CreateParameter(); pF.ParameterName = "$f"; cmd.Parameters.Add(pF);
            var pD = cmd.CreateParameter(); pD.ParameterName = "$d"; cmd.Parameters.Add(pD);
            pF.Value = filePath;
            foreach (var ident in idents)
            {
                try
                {
                    using var q = _conn.CreateCommand();
                    q.CommandText = "SELECT DISTINCT filePath FROM symbols WHERE symbol = $s AND filePath != $f LIMIT 10;";
                    q.Parameters.AddWithValue("$s", ident);
                    q.Parameters.AddWithValue("$f", filePath);
                    using var r = q.ExecuteReader();
                    while (r.Read())
                    {
                        var other = r.IsDBNull(0) ? null : r.GetString(0);
                        if (string.IsNullOrWhiteSpace(other)) continue;
                        pD.Value = other;
                        try { cmd.ExecuteNonQuery(); } catch { }
                    }
                }
                catch { }
            }
            tx.Commit();
        }
        catch
        {
            // ignore
        }

    }


    private static void IndexSymbolsForFile(string filePath)
    {
        if (_conn == null) return;
        try
        {
            // remove existing symbols for this file
            using (var del = _conn.CreateCommand())
            {
                del.CommandText = "DELETE FROM symbols WHERE filePath = $f;";
                del.Parameters.AddWithValue("$f", filePath);
                del.ExecuteNonQuery();
            }

            string text;
            try { text = File.ReadAllText(filePath); }
            catch { return; }

            var tree = CSharpSyntaxTree.ParseText(text);
            var root = tree.GetCompilationUnitRoot();
            var names = new List<string>();
            foreach (var node in root.DescendantNodes())
            {
                if (node is TypeDeclarationSyntax t)
                {
                    if (!string.IsNullOrWhiteSpace(t.Identifier.Text))
                        names.Add(t.Identifier.Text);
                }
                else if (node is MethodDeclarationSyntax m)
                {
                    if (!string.IsNullOrWhiteSpace(m.Identifier.Text))
                        names.Add(m.Identifier.Text);
                }
                else if (node is EnumDeclarationSyntax e)
                {
                    if (!string.IsNullOrWhiteSpace(e.Identifier.Text))
                        names.Add(e.Identifier.Text);
                }
            }

            using var tx = _conn.BeginTransaction();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "INSERT INTO symbols(symbol,filePath) VALUES($s,$f);";
            var pS = cmd.CreateParameter(); pS.ParameterName = "$s"; cmd.Parameters.Add(pS);
            var pF = cmd.CreateParameter(); pF.ParameterName = "$f"; cmd.Parameters.Add(pF);
            pF.Value = filePath;
            foreach (var n in names)
            {
                pS.Value = n;
                try { cmd.ExecuteNonQuery(); } catch { }
            }
            tx.Commit();
        }
        catch
        {
            // ignore
        }
    }

    public static void Close()
    {
        lock (Sync)
        {
            try
            {
                _debounceTimer?.Dispose();
                _debounceTimer = null;
                if (_conn != null)
                {
                    _conn.Close();
                    _conn.Dispose();
                    _conn = null;
                }
            }
            catch
            {
                // ignore
            }
            _dbPath = null;
        }
    }

    private static void InitializeSchema()
    {
        if (_conn == null) return;
        using var tx = _conn.BeginTransaction();
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS meta (
  key TEXT PRIMARY KEY,
  value TEXT
);
CREATE TABLE IF NOT EXISTS files (
  path TEXT PRIMARY KEY,
  hash TEXT,
  mtimeUtc TEXT,
  lastIndexedUtc TEXT,
  analysisState TEXT
);
CREATE TABLE IF NOT EXISTS symbols (
  symbol TEXT,
  filePath TEXT
);
CREATE INDEX IF NOT EXISTS idx_symbols_symbol ON symbols(symbol);
CREATE TABLE IF NOT EXISTS deps (
  filePath TEXT,
  dependsOn TEXT
);
CREATE TABLE IF NOT EXISTS stats (
  key TEXT PRIMARY KEY,
  value TEXT
);
";
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Schedule an index pass for the given solution info. Debounced to avoid frequent runs.</summary>
    public static void ScheduleIndex(SolutionInfo info, GitIgnoreFilter? gitIgnore)
    {
        if (info == null) return;
        if (!Enabled) return;
        lock (Sync)
        {
            _debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
            var state = Tuple.Create(info, gitIgnore);
            if (_debounceTimer == null)
            {
                _debounceTimer = new Timer(RunIndexInternal, state, Timeout.Infinite, Timeout.Infinite);
            }
            else
            {
                // replace state by disposing and recreating timer to carry new state
                _debounceTimer.Dispose();
                _debounceTimer = new Timer(RunIndexInternal, state, Timeout.Infinite, Timeout.Infinite);
            }
            _debounceTimer.Change(500, Timeout.Infinite);
        }
    }

    private static void RunIndexInternal(object? state)
    {
        try
        {
            var pair = state as Tuple<SolutionInfo, GitIgnoreFilter?>;
            if (pair == null)
                return;
            var info = pair.Item1;
            var git = pair.Item2;
            RunIndexNow(info, git);
        }
        catch
        {
            // swallow
        }
    }

    /// <summary>Immediate index run (synchronous) — computes file list and upserts entries. Minimal implementation.</summary>
    public static void RunIndexNow(SolutionInfo info, GitIgnoreFilter? gitIgnore)
    {
        if (info == null) return;
        if (!Enabled) return;
        lock (Sync)
        {
            if (_conn == null)
                return;
            try
            {
                var filtro = gitIgnore
                    ?? SolutionExplorerService.CreateGitIgnore(info.SolutionDirectory ?? "");
                var files = SolutionExplorerService.EnumerateSourceFiles(info, filtro);
                using var tx = _conn.BeginTransaction();
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = "INSERT OR REPLACE INTO files(path, hash, mtimeUtc, lastIndexedUtc, analysisState) VALUES($p,$h,$m,$l,NULL);";
                var pPath = cmd.CreateParameter(); pPath.ParameterName = "$p"; cmd.Parameters.Add(pPath);
                var pHash = cmd.CreateParameter(); pHash.ParameterName = "$h"; cmd.Parameters.Add(pHash);
                var pMtime = cmd.CreateParameter(); pMtime.ParameterName = "$m"; cmd.Parameters.Add(pMtime);
                var pLast = cmd.CreateParameter(); pLast.ParameterName = "$l"; cmd.Parameters.Add(pLast);

                foreach (var f in files)
                {
                    try
                    {
                        var fi = new FileInfo(f);
                        var hash = ComputeFileHash(f);
                        pPath.Value = f;
                        pHash.Value = hash ?? "";
                        pMtime.Value = fi.LastWriteTimeUtc.ToString("o");
                        pLast.Value = DateTime.UtcNow.ToString("o");
                        cmd.ExecuteNonQuery();
                        // Solo riuso cache analisi: niente AnalisiRoslyn/simboli per-file all'apertura
                        // (contenuto completo: on-demand dall'agente).
                        try
                        {
                            if (!string.IsNullOrWhiteSpace(_dbPath) && !string.IsNullOrWhiteSpace(hash))
                            {
                                var solutionDir = Path.GetDirectoryName(_dbPath)!;
                                var cached = AnalysisCache.Get<RapportoAnalisi>(solutionDir, hash!);
                                if (cached != null)
                                {
                                    var asJson = System.Text.Json.JsonSerializer.Serialize(cached);
                                    using var up = _conn.CreateCommand();
                                    up.CommandText = "UPDATE files SET analysisState = $s WHERE path = $p;";
                                    up.Parameters.AddWithValue("$s", asJson);
                                    up.Parameters.AddWithValue("$p", f);
                                    up.ExecuteNonQuery();
                                }
                            }
                        }
                        catch
                        {
                            // ignore cache errors
                        }
                    }
                    catch
                    {
                        // best effort per file
                    }
                }
                tx.Commit();
                // update meta
                UpsertMeta("lastIndexedUtc", DateTime.UtcNow.ToString("o"));
                UpsertMeta("filesCount", files.Count.ToString());
                var radiceSoluzione = info.SolutionDirectory;
                if (!string.IsNullOrWhiteSpace(radiceSoluzione))
                {
                    try
                    {
                        AnalysisCache.EvictOld(radiceSoluzione!, 2000);
                    }
                    catch { /* ignore */ }
                    try
                    {
                        ExportToMarkdown(radiceSoluzione!);
                    }
                    catch { /* ignore */ }
                }
            }
            catch
            {
                // ignore
            }
        }
    }

    private static void UpsertMeta(string key, string value)
    {
        if (_conn == null) return;
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO meta(key,value) VALUES($k,$v);";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    private static string? ComputeFileHash(string path)
    {
        try
        {
            // lightweight hash: file length + last write ticks
            var fi = new FileInfo(path);
            return fi.Length + ":" + fi.LastWriteTimeUtc.Ticks;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Export a human-readable progetto.md into the solution .cmai folder.</summary>
    public static void ExportToMarkdown(string solutionDirectory)
    {
        if (string.IsNullOrWhiteSpace(solutionDirectory)) return;
        var cmai = Path.Combine(solutionDirectory, ".cmai");
        if (!Directory.Exists(cmai)) return;
        var outPath = Path.Combine(cmai, "progetto.md");
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Progetto index");
            sb.AppendLine($"Generated: {DateTime.UtcNow:o}");
            if (_conn != null)
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = "SELECT path, hash, mtimeUtc, lastIndexedUtc FROM files ORDER BY path LIMIT 1000;";
                using var rdr = cmd.ExecuteReader();
                sb.AppendLine();
                sb.AppendLine("## Files (sample up to 1000)");
                while (rdr.Read())
                {
                    var path = rdr.IsDBNull(0) ? "" : rdr.GetString(0);
                    var hash = rdr.IsDBNull(1) ? "" : rdr.GetString(1);
                    var mtime = rdr.IsDBNull(2) ? "" : rdr.GetString(2);
                    var last = rdr.IsDBNull(3) ? "" : rdr.GetString(3);
                    sb.AppendLine($"- {path} | {hash} | {mtime} | indexed:{last}");
                }
            }
            File.WriteAllText(outPath, sb.ToString());
        }
        catch
        {
            // ignore
        }
    }
}
