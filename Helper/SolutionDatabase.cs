using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>
/// SQLite e cache di elaborazione per la solution aperta: <c>[SolutionDir]\.cmai\cmai.db</c>.
/// Licenza SoftStore e AI utente restano sul DB host accanto all'exe.
/// </summary>
public static class SolutionDatabase
{
    public const string NomeFileDb = "cmai.db";

    private static readonly object Sync = new object();
    private static string? _solutionDirectory;
    private static string? _databasePath;
    private static bool _inizializzato;

    public static bool IsBound =>
        !string.IsNullOrWhiteSpace(_solutionDirectory) && !string.IsNullOrWhiteSpace(_databasePath);

    public static string? SolutionDirectory => _solutionDirectory;

    public static string? DatabasePath => _databasePath;

    public static string UtcNow() => DateTime.UtcNow.ToString("o");

    /// <summary>Associa (o riassocia) il DB alla cartella solution/cartella aperta.</summary>
    public static void Bind(string solutionDirectory)
    {
        if (string.IsNullOrWhiteSpace(solutionDirectory))
            throw new ArgumentException("Cartella solution non valida.", nameof(solutionDirectory));

        var root = Path.GetFullPath(solutionDirectory.Trim());
        lock (Sync)
        {
            if (_inizializzato
                && string.Equals(_solutionDirectory, root, StringComparison.OrdinalIgnoreCase)
                && File.Exists(_databasePath))
                return;

            UnbindCore();
            _solutionDirectory = root;
            var cmai = Path.Combine(root, SolutionManualStore.CartellaCmai);
            Directory.CreateDirectory(cmai);
            AssicuraGitignoreCmai(cmai);
            _databasePath = Path.Combine(cmai, NomeFileDb);
            using (var conn = OpenCore())
                CreaSchema(conn);
            _inizializzato = true;
            ProvaMigrazioneDaHost(_databasePath, root);
        }
    }

    public static void Unbind()
    {
        lock (Sync)
            UnbindCore();
    }

    public static void EnsureInitialized()
    {
        lock (Sync)
        {
            if (!_inizializzato || string.IsNullOrWhiteSpace(_databasePath))
                throw new InvalidOperationException("Nessuna solution aperta: DB .cmai non associato.");
            if (!File.Exists(_databasePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_databasePath) ?? ".");
                using (var conn = OpenCore())
                    CreaSchema(conn);
            }
        }
    }

    public static bool TryEnsureInitialized()
    {
        try
        {
            if (!IsBound)
                return false;
            EnsureInitialized();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static SqliteConnection Open()
    {
        EnsureInitialized();
        return OpenCore();
    }

    /// <summary>
    /// Reset DB + cache di elaborazione della solution corrente.
    /// Conserva istruzioni.md, PROGETTO.md, ignora.txt, esclusi-tree.txt, .gitignore.
    /// </summary>
    public static void ResetDbECache()
    {
        lock (Sync)
        {
            if (string.IsNullOrWhiteSpace(_solutionDirectory) || string.IsNullOrWhiteSpace(_databasePath))
                throw new InvalidOperationException("Nessuna solution aperta.");

            var root = _solutionDirectory;
            var cmai = Path.Combine(root, SolutionManualStore.CartellaCmai);
            UnbindCore();

            EliminaSeEsiste(Path.Combine(cmai, NomeFileDb));
            EliminaSeEsiste(Path.Combine(cmai, NomeFileDb + "-wal"));
            EliminaSeEsiste(Path.Combine(cmai, NomeFileDb + "-shm"));
            EliminaSeEsiste(Path.Combine(cmai, "roslyn-index.json"));
            EliminaSeEsiste(Path.Combine(cmai, "multilang-index.json"));
            EliminaSeEsiste(Path.Combine(cmai, "scheda-sessione.json"));
            EliminaSeEsiste(Path.Combine(cmai, "project.db"));
            EliminaSeEsiste(Path.Combine(cmai, "project.db-wal"));
            EliminaSeEsiste(Path.Combine(cmai, "project.db-shm"));
            EliminaSeEsiste(Path.Combine(cmai, "SORGENTI.md"));
            EliminaCartellaSeEsiste(Path.Combine(cmai, "cache"));
            EliminaCartellaSeEsiste(Path.Combine(cmai, "temp"));
            EliminaCartellaSeEsiste(Path.Combine(cmai, "backup"));

            Bind(root);
        }
    }

    private static void UnbindCore()
    {
        _inizializzato = false;
        _solutionDirectory = null;
        _databasePath = null;
        SqliteConnection.ClearAllPools();
    }

    private static SqliteConnection OpenCore()
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
        var conn = new SqliteConnection(cs);
        conn.Open();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA foreign_keys=ON;";
            cmd.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            // Persistente sul file: le scritture chat non bloccano le letture della cache.
            cmd.CommandText = "PRAGMA journal_mode=WAL;";
            cmd.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA busy_timeout=2000;";
            cmd.ExecuteNonQuery();
        }
        return conn;
    }

    private static void CreaSchema(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS schema_info (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  versione INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS impostazioni (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  aggiornato_utc TEXT NOT NULL,
  tree_selezione_json TEXT NOT NULL DEFAULT '',
  layout_tree_width REAL NOT NULL DEFAULT 0,
  layout_cronologia_width REAL NOT NULL DEFAULT 0,
  layout_cronologia_row REAL NOT NULL DEFAULT 0,
  layout_file_contesto_row REAL NOT NULL DEFAULT 0,
  layout_cronologia_visibile INTEGER NOT NULL DEFAULT 1,
  layout_tree_visibile INTEGER NOT NULL DEFAULT 1,
  layout_input_height REAL NOT NULL DEFAULT 0,
  layout_elaborazione_espansa INTEGER NOT NULL DEFAULT 1,
  layout_window_w REAL NOT NULL DEFAULT 0,
  layout_window_h REAL NOT NULL DEFAULT 0,
  layout_window_left REAL NOT NULL DEFAULT 0,
  layout_window_top REAL NOT NULL DEFAULT 0,
  layout_window_state INTEGER NOT NULL DEFAULT 2,
  layout_mermaid_height REAL NOT NULL DEFAULT 0,
  profondita_analisi INTEGER NOT NULL DEFAULT 2,
  modo_chat INTEGER NOT NULL DEFAULT 0,
  modalita_lavoro INTEGER NOT NULL DEFAULT -1,
  modalita_lavoro_scelta INTEGER NOT NULL DEFAULT 0,
  stato_chat_sviluppo INTEGER NOT NULL DEFAULT 0,
  regole_utente_chat TEXT NOT NULL DEFAULT ''
);
CREATE TABLE IF NOT EXISTS chat_sessione (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  percorso_soluzione TEXT NOT NULL UNIQUE,
  aggiornato_utc TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS chat_messaggio (
  id TEXT PRIMARY KEY NOT NULL,
  sessione_id INTEGER NOT NULL,
  autore TEXT NOT NULL DEFAULT '',
  testo TEXT NOT NULL DEFAULT '',
  is_user INTEGER NOT NULL DEFAULT 0,
  ordine INTEGER NOT NULL DEFAULT 0,
  creato_utc TEXT NOT NULL,
  percorsi_allegati TEXT NOT NULL DEFAULT '',
  tipo TEXT NOT NULL DEFAULT '',
  file_candidati TEXT NOT NULL DEFAULT '',
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_cronologia (
  id TEXT PRIMARY KEY NOT NULL,
  sessione_id INTEGER NOT NULL,
  domanda TEXT NOT NULL DEFAULT '',
  quando_utc TEXT NOT NULL,
  ordine INTEGER NOT NULL DEFAULT 0,
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_contesto_file (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  sessione_id INTEGER NOT NULL,
  percorso TEXT NOT NULL,
  e_allegato INTEGER NOT NULL DEFAULT 0,
  profondita INTEGER NOT NULL DEFAULT 0,
  ordine INTEGER NOT NULL DEFAULT 0,
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_cache_analisi (
  sessione_id INTEGER PRIMARY KEY,
  fingerprint TEXT NOT NULL DEFAULT '',
  chiave_perimetro TEXT NOT NULL DEFAULT '',
  sintesi TEXT NOT NULL DEFAULT '',
  domanda TEXT NOT NULL DEFAULT '',
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_cache_analisi_file (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  sessione_id INTEGER NOT NULL,
  percorso TEXT NOT NULL,
  ordine INTEGER NOT NULL DEFAULT 0,
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_cache_ricerca_meta (
  sessione_id INTEGER PRIMARY KEY,
  fingerprint TEXT NOT NULL DEFAULT '',
  chiave_solution TEXT NOT NULL DEFAULT '',
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_cache_ricerca_simbolo (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  sessione_id INTEGER NOT NULL,
  simbolo TEXT NOT NULL,
  percorso TEXT NOT NULL DEFAULT '',
  ordine INTEGER NOT NULL DEFAULT 0,
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_cache_ricerca_assente (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  sessione_id INTEGER NOT NULL,
  simbolo TEXT NOT NULL,
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_cache_ricerca_file (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  sessione_id INTEGER NOT NULL,
  percorso TEXT NOT NULL,
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_cache_ricerca_tema (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  sessione_id INTEGER NOT NULL,
  termine TEXT NOT NULL,
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS chat_sessione_archivio (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  percorso_soluzione TEXT NOT NULL,
  titolo TEXT NOT NULL DEFAULT '',
  inizio_utc TEXT NOT NULL,
  fine_utc TEXT NULL
);
CREATE INDEX IF NOT EXISTS ix_chat_archivio_soluzione_inizio
  ON chat_sessione_archivio(percorso_soluzione, inizio_utc DESC);
CREATE TABLE IF NOT EXISTS chat_sessione_archivio_msg (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  archivio_id INTEGER NOT NULL,
  id_msg TEXT NOT NULL DEFAULT '',
  autore TEXT NOT NULL DEFAULT '',
  testo TEXT NOT NULL DEFAULT '',
  is_user INTEGER NOT NULL DEFAULT 0,
  ordine INTEGER NOT NULL DEFAULT 0,
  quando_utc TEXT NOT NULL DEFAULT '',
  FOREIGN KEY (archivio_id) REFERENCES chat_sessione_archivio(id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS ix_chat_archivio_msg_archivio
  ON chat_sessione_archivio_msg(archivio_id, ordine);
CREATE TABLE IF NOT EXISTS patch_modifica (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  percorso_soluzione TEXT NOT NULL,
  percorso_file TEXT NOT NULL,
  relativo TEXT NOT NULL DEFAULT '',
  creato_utc TEXT NOT NULL,
  riga_inizio INTEGER NOT NULL DEFAULT 0,
  riga_fine INTEGER NOT NULL DEFAULT 0,
  testo_prima TEXT NOT NULL,
  testo_dopo TEXT NOT NULL,
  cerca TEXT NOT NULL DEFAULT '',
  sostituisci TEXT NOT NULL DEFAULT '',
  id_scambio TEXT NOT NULL DEFAULT '',
  ripristinato INTEGER NOT NULL DEFAULT 0,
  ripristinato_utc TEXT NULL
);
CREATE INDEX IF NOT EXISTS ix_patch_modifica_soluzione_creato
  ON patch_modifica(percorso_soluzione, creato_utc DESC);
CREATE INDEX IF NOT EXISTS ix_patch_modifica_file
  ON patch_modifica(percorso_file, ripristinato);
INSERT OR IGNORE INTO schema_info (id, versione) VALUES (1, 1);
INSERT OR IGNORE INTO impostazioni (id, aggiornato_utc) VALUES (1, datetime('now'));
";
            cmd.ExecuteNonQuery();
        }
        AssicuraColonna(conn, "impostazioni", "stato_chat_sviluppo", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "tree_espansi_json", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "progetto_avvio_percorso", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "chat_sessione", "backup_archivio_id", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "chat_sessione", "path_backup_zip", "TEXT NOT NULL DEFAULT ''");
        DataGridColonneStore.AssicuraTabella(conn);
        LogServizioStore.AssicuraTabella(conn);
        LogServizioArchivioStore.AssicuraTabelle(conn);
    }

    static readonly Regex RxIdentSql = new(
        @"^[A-Za-z_][A-Za-z0-9_]*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    static void ValidaIdentificatoreSql(string nome, string paramName)
    {
        if (string.IsNullOrWhiteSpace(nome) || !RxIdentSql.IsMatch(nome))
            throw new ArgumentException("Identificatore SQL non valido: " + (nome ?? ""), paramName);
    }

    private static void AssicuraColonna(SqliteConnection conn, string tabella, string colonna, string defSql)
    {
        ValidaIdentificatoreSql(tabella, nameof(tabella));
        ValidaIdentificatoreSql(colonna, nameof(colonna));
        if (HaColonna(conn, tabella, colonna))
            return;
        using (var alter = conn.CreateCommand())
        {
            alter.CommandText = "ALTER TABLE " + tabella + " ADD COLUMN " + colonna + " " + defSql + ";";
            alter.ExecuteNonQuery();
        }
    }

    private static bool HaColonna(SqliteConnection conn, string tabella, string colonna)
    {
        ValidaIdentificatoreSql(tabella, nameof(tabella));
        ValidaIdentificatoreSql(colonna, nameof(colonna));
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info(" + tabella + ");";
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    var nome = r.IsDBNull(1) ? "" : r.GetString(1);
                    if (string.Equals(nome, colonna, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        return false;
    }

    /// <summary>Una tantum: se .cmai/cmai.db è vuoto di chat, copia dalla sessione host per lo stesso percorso.</summary>
    private static void ProvaMigrazioneDaHost(string dbPath, string solutionRoot)
    {
        try
        {
            AppDatabase.EnsureInitialized();
            var marker = Path.Combine(Path.GetDirectoryName(dbPath) ?? "", "migrato-da-host.flag");
            if (File.Exists(marker))
                return;

            var p1 = Path.GetFullPath(solutionRoot).TrimEnd('\\', '/');
            string? percorsoHost = null;
            long? hostSessioneId = null;
            using (var host = AppDatabase.Open())
            {
                using (var cmd = host.CreateCommand())
                {
                    cmd.CommandText = "SELECT id, percorso_soluzione FROM chat_sessione;";
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var perc = r.IsDBNull(1) ? "" : r.GetString(1);
                            if (string.IsNullOrWhiteSpace(perc))
                                continue;
                            string full;
                            try { full = Path.GetFullPath(perc).TrimEnd('\\', '/'); }
                            catch { continue; }
                            var matchDir = string.Equals(full, p1, StringComparison.OrdinalIgnoreCase);
                            var sotto = full.StartsWith(p1 + "\\", StringComparison.OrdinalIgnoreCase)
                                        || full.StartsWith(p1 + "/", StringComparison.OrdinalIgnoreCase);
                            if (!matchDir && !sotto)
                                continue;
                            hostSessioneId = r.GetInt64(0);
                            percorsoHost = full;
                            break;
                        }
                    }
                }

                using (var dest = OpenCore())
                {
                    CopiaImpostazioniHostSeVuote(host, dest);
                    if (hostSessioneId.HasValue && !string.IsNullOrWhiteSpace(percorsoHost))
                        CopiaSessioneChatHost(host, dest, hostSessioneId.Value, percorsoHost!);
                }
            }

            File.WriteAllText(marker, UtcNow());
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Migrazione host→.cmai: " + ex.Message);
        }
    }

    private static void CopiaImpostazioniHostSeVuote(SqliteConnection host, SqliteConnection dest)
    {
        int sceltaDest;
        using (var q = dest.CreateCommand())
        {
            q.CommandText = "SELECT modalita_lavoro_scelta FROM impostazioni WHERE id = 1;";
            var o = q.ExecuteScalar();
            sceltaDest = o == null || o == DBNull.Value ? 0 : Convert.ToInt32(o);
        }
        if (sceltaDest == 1)
            return;

        using (var cmd = host.CreateCommand())
        {
            cmd.CommandText = @"SELECT modalita_lavoro, modalita_lavoro_scelta, regole_utente_chat,
layout_tree_width, layout_cronologia_width, layout_cronologia_row, layout_file_contesto_row,
layout_cronologia_visibile, layout_tree_visibile, layout_input_height, layout_elaborazione_espansa,
layout_window_w, layout_window_h, layout_window_left, layout_window_top, layout_window_state,
layout_mermaid_height, tree_selezione_json
FROM impostazioni WHERE id = 1;";
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read())
                    return;
                using (var up = dest.CreateCommand())
                {
                    up.CommandText = @"UPDATE impostazioni SET
modalita_lavoro = @ml, modalita_lavoro_scelta = @ms, regole_utente_chat = @ru,
layout_tree_width = @t, layout_cronologia_width = @c, layout_cronologia_row = @cr,
layout_file_contesto_row = @fr, layout_cronologia_visibile = @cv, layout_tree_visibile = @tv,
layout_input_height = @ih, layout_elaborazione_espansa = @ee,
layout_window_w = @ww, layout_window_h = @wh, layout_window_left = @wl, layout_window_top = @wt,
layout_window_state = @ws, layout_mermaid_height = @mh, tree_selezione_json = @tj,
aggiornato_utc = @u WHERE id = 1;";
                    up.Parameters.AddWithValue("@ml", r.IsDBNull(0) ? -1 : Convert.ToInt32(r.GetValue(0)));
                    up.Parameters.AddWithValue("@ms", r.IsDBNull(1) ? 0 : Convert.ToInt32(r.GetValue(1)));
                    up.Parameters.AddWithValue("@ru", r.IsDBNull(2) ? "" : r.GetString(2));
                    up.Parameters.AddWithValue("@t", r.IsDBNull(3) ? 0d : r.GetDouble(3));
                    up.Parameters.AddWithValue("@c", r.IsDBNull(4) ? 0d : r.GetDouble(4));
                    up.Parameters.AddWithValue("@cr", r.IsDBNull(5) ? 0d : r.GetDouble(5));
                    up.Parameters.AddWithValue("@fr", r.IsDBNull(6) ? 0d : r.GetDouble(6));
                    up.Parameters.AddWithValue("@cv", r.IsDBNull(7) ? 1 : r.GetInt32(7));
                    up.Parameters.AddWithValue("@tv", r.IsDBNull(8) ? 1 : r.GetInt32(8));
                    up.Parameters.AddWithValue("@ih", r.IsDBNull(9) ? 0d : r.GetDouble(9));
                    up.Parameters.AddWithValue("@ee", r.IsDBNull(10) ? 1 : r.GetInt32(10));
                    up.Parameters.AddWithValue("@ww", r.IsDBNull(11) ? 0d : r.GetDouble(11));
                    up.Parameters.AddWithValue("@wh", r.IsDBNull(12) ? 0d : r.GetDouble(12));
                    up.Parameters.AddWithValue("@wl", r.IsDBNull(13) ? 0d : r.GetDouble(13));
                    up.Parameters.AddWithValue("@wt", r.IsDBNull(14) ? 0d : r.GetDouble(14));
                    up.Parameters.AddWithValue("@ws", r.IsDBNull(15) ? 2 : r.GetInt32(15));
                    up.Parameters.AddWithValue("@mh", r.IsDBNull(16) ? 0d : r.GetDouble(16));
                    up.Parameters.AddWithValue("@tj", r.IsDBNull(17) ? "" : r.GetString(17));
                    up.Parameters.AddWithValue("@u", UtcNow());
                    up.ExecuteNonQuery();
                }
            }
        }
    }

    private static void CopiaSessioneChatHost(SqliteConnection host, SqliteConnection dest, long hostSessioneId, string p1)
    {
        using (var ins = dest.CreateCommand())
        {
            ins.CommandText =
                "INSERT OR IGNORE INTO chat_sessione (percorso_soluzione, aggiornato_utc) VALUES (@p, @u);";
            ins.Parameters.AddWithValue("@p", p1);
            ins.Parameters.AddWithValue("@u", UtcNow());
            ins.ExecuteNonQuery();
        }
        long destId;
        using (var sel = dest.CreateCommand())
        {
            sel.CommandText = "SELECT id FROM chat_sessione WHERE percorso_soluzione = @p;";
            sel.Parameters.AddWithValue("@p", p1);
            var o = sel.ExecuteScalar();
            if (o == null || o == DBNull.Value)
                return;
            destId = Convert.ToInt64(o);
        }

        using (var cnt = dest.CreateCommand())
        {
            cnt.CommandText = "SELECT COUNT(1) FROM chat_messaggio WHERE sessione_id = @s;";
            cnt.Parameters.AddWithValue("@s", destId);
            if (Convert.ToInt32(cnt.ExecuteScalar()) > 0)
                return;
        }

        CopiaTabellaSessione(host, dest, hostSessioneId, destId,
            "SELECT id, autore, testo, is_user, ordine, creato_utc, percorsi_allegati, tipo, file_candidati FROM chat_messaggio WHERE sessione_id = @s",
            @"INSERT OR IGNORE INTO chat_messaggio (id, sessione_id, autore, testo, is_user, ordine, creato_utc, percorsi_allegati, tipo, file_candidati)
VALUES (@id, @sid, @a, @t, @u, @o, @c, @pa, @tp, @fc);");

        using (var cmd = host.CreateCommand())
        {
            cmd.CommandText = "SELECT id, domanda, quando_utc, ordine FROM chat_cronologia WHERE sessione_id = @s;";
            cmd.Parameters.AddWithValue("@s", hostSessioneId);
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    using (var ins = dest.CreateCommand())
                    {
                        ins.CommandText = @"INSERT OR IGNORE INTO chat_cronologia (id, sessione_id, domanda, quando_utc, ordine)
VALUES (@id, @sid, @d, @q, @o);";
                        ins.Parameters.AddWithValue("@id", r.IsDBNull(0) ? Guid.NewGuid().ToString("N") : r.GetString(0));
                        ins.Parameters.AddWithValue("@sid", destId);
                        ins.Parameters.AddWithValue("@d", r.IsDBNull(1) ? "" : r.GetString(1));
                        ins.Parameters.AddWithValue("@q", r.IsDBNull(2) ? UtcNow() : r.GetString(2));
                        ins.Parameters.AddWithValue("@o", r.IsDBNull(3) ? 0 : r.GetInt32(3));
                        ins.ExecuteNonQuery();
                    }
                }
            }
        }
    }

    private static void CopiaTabellaSessione(
        SqliteConnection host,
        SqliteConnection dest,
        long hostSessioneId,
        long destId,
        string selectSql,
        string insertSql)
    {
        using (var cmd = host.CreateCommand())
        {
            cmd.CommandText = selectSql;
            cmd.Parameters.AddWithValue("@s", hostSessioneId);
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    using (var ins = dest.CreateCommand())
                    {
                        ins.CommandText = insertSql;
                        ins.Parameters.AddWithValue("@id", r.IsDBNull(0) ? Guid.NewGuid().ToString("N") : r.GetString(0));
                        ins.Parameters.AddWithValue("@sid", destId);
                        ins.Parameters.AddWithValue("@a", r.IsDBNull(1) ? "" : r.GetString(1));
                        ins.Parameters.AddWithValue("@t", r.IsDBNull(2) ? "" : r.GetString(2));
                        ins.Parameters.AddWithValue("@u", r.IsDBNull(3) ? 0 : r.GetInt32(3));
                        ins.Parameters.AddWithValue("@o", r.IsDBNull(4) ? 0 : r.GetInt32(4));
                        ins.Parameters.AddWithValue("@c", r.IsDBNull(5) ? UtcNow() : r.GetString(5));
                        ins.Parameters.AddWithValue("@pa", r.FieldCount > 6 && !r.IsDBNull(6) ? r.GetString(6) : "");
                        ins.Parameters.AddWithValue("@tp", r.FieldCount > 7 && !r.IsDBNull(7) ? r.GetString(7) : "");
                        ins.Parameters.AddWithValue("@fc", r.FieldCount > 8 && !r.IsDBNull(8) ? r.GetString(8) : "");
                        ins.ExecuteNonQuery();
                    }
                }
            }
        }
    }

    private static void AssicuraGitignoreCmai(string cmaiDir)
    {
        try
        {
            var path = Path.Combine(cmaiDir, ".gitignore");
            const string richiesto =
                "cmai.db\ncmai.db-*\ncache/\ntemp/\nbackup/\nroslyn-index.json\nmultilang-index.json\nproject.db\nproject.db-*\nscheda-sessione.json\nmigrato-da-host.flag\nSORGENTI.md\n";
            if (!File.Exists(path))
            {
                File.WriteAllText(path, "# Generato da CodeMasterAI\n" + richiesto);
                return;
            }
            var esistente = File.ReadAllText(path);
            if (esistente.IndexOf("cmai.db", StringComparison.OrdinalIgnoreCase) >= 0)
                return;
            File.AppendAllText(path, (esistente.EndsWith("\n") ? "" : "\n") + richiesto);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("AssicuraGitignoreCmai: " + ex.Message);
        }
    }

    private static void EliminaSeEsiste(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Reset .cmai file: " + path + " — " + ex.Message);
        }
    }

    private static void EliminaCartellaSeEsiste(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Reset .cmai dir: " + path + " — " + ex.Message);
        }
    }
}
