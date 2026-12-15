using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>
/// SQLite host accanto all'exe (<c>CodeMasterAI.db</c>): AI, licenza, ultimo workspace, apertura sorgenti.
/// Chat/cache/modalità della solution stanno in <c>[SolutionDir]\.cmai\cmai.db</c> (<see cref="SolutionDatabase"/>).
/// </summary>
public static class AppDatabase
{
    private static readonly object Sync = new object();
    private static bool _inizializzato;

    public static string DatabasePath =>
        Path.Combine(AppPaths.ExeDirectory, "CodeMasterAI.db");

    public static void EnsureInitialized()
    {
        lock (Sync)
        {
            if (_inizializzato)
                return;
            Directory.CreateDirectory(AppPaths.ExeDirectory);
            using (var conn = Open())
                CreaSchema(conn);
            _inizializzato = true;
        }
        AppDataMigrator.ProvaMigrazioneUnaTantum();
    }

    public static SqliteConnection Open()
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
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
        return conn;
    }

    public static string UtcNow() => DateTime.UtcNow.ToString("o");

    /// <summary>Crea e aggiorna lo schema delle impostazioni utilizzate dall’host.</summary>
    private static void CreaSchema(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS schema_info (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  versione INTEGER NOT NULL,
  migrato_da_appdata_utc TEXT NULL
);
CREATE TABLE IF NOT EXISTS accesso (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  password_dpapi BLOB NOT NULL,
  creato_utc TEXT NOT NULL,
  aggiornato_utc TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS impostazioni (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  tema TEXT NOT NULL DEFAULT 'Plus',
  workspace_percorso TEXT NULL,
  workspace_tipo INTEGER NOT NULL DEFAULT 0,
  aggiornato_utc TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS licenza (
  codice_app TEXT PRIMARY KEY NOT NULL,
  payload TEXT NOT NULL,
  e_cifrato INTEGER NOT NULL DEFAULT 1,
  attivazione_rifiutata INTEGER NOT NULL DEFAULT 0,
  rifiutata_utc TEXT NULL,
  aggiornato_utc TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS ai_servizio (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  usa_personalizzato INTEGER NOT NULL DEFAULT 0,
  provider_type TEXT NOT NULL DEFAULT '',
  base_url TEXT NOT NULL DEFAULT '',
  model_id TEXT NOT NULL DEFAULT '',
  api_key_dpapi BLOB NULL,
  temperature REAL NULL,
  max_tokens INTEGER NULL,
  timeout_secondi INTEGER NULL,
  aggiornato_utc TEXT NOT NULL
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
INSERT OR IGNORE INTO schema_info (id, versione, migrato_da_appdata_utc) VALUES (1, 1, NULL);
INSERT OR IGNORE INTO impostazioni (id, tema, workspace_percorso, workspace_tipo, aggiornato_utc)
  VALUES (1, 'Plus', NULL, 0, datetime('now'));
INSERT OR IGNORE INTO ai_servizio (id, usa_personalizzato, provider_type, base_url, model_id, api_key_dpapi, temperature, max_tokens, timeout_secondi, aggiornato_utc)
  VALUES (1, 0, '', '', '', NULL, NULL, NULL, NULL, datetime('now'));
";
            cmd.ExecuteNonQuery();
        }
        AssicuraColonna(conn, "chat_messaggio", "percorsi_allegati", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "chat_messaggio", "tipo", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "chat_messaggio", "file_candidati", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "ai_servizio", "token_finestra", "INTEGER NOT NULL DEFAULT 32768");
        AssicuraColonna(conn, "ai_servizio", "custom_headers", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "ai_servizio", "mostra_metriche", "INTEGER NOT NULL DEFAULT 1");
        AssicuraColonna(conn, "impostazioni", "tree_selezione_json", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "tree_espansi_json", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "layout_tree_width", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_cronologia_width", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_cronologia_row", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_file_contesto_row", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_cronologia_visibile", "INTEGER NOT NULL DEFAULT 1");
        AssicuraColonna(conn, "impostazioni", "layout_tree_visibile", "INTEGER NOT NULL DEFAULT 1");
        AssicuraColonna(conn, "impostazioni", "layout_input_height", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_elaborazione_espansa", "INTEGER NOT NULL DEFAULT 1");
        AssicuraColonna(conn, "impostazioni", "layout_window_w", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_window_h", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_window_left", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_window_top", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "layout_window_state", "INTEGER NOT NULL DEFAULT 2");
        AssicuraColonna(conn, "impostazioni", "layout_mermaid_height", "REAL NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "profondita_analisi", "INTEGER NOT NULL DEFAULT 2");
        AssicuraColonna(conn, "impostazioni", "apri_sorgenti", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "modo_chat", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "modalita_lavoro", "INTEGER NOT NULL DEFAULT -1");
        AssicuraColonna(conn, "impostazioni", "modalita_lavoro_scelta", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "regole_utente_chat", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "firma_sorgente", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "auto_applica_correzione_build", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "msbuild_percorso", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "produzione_percorso", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "lavoro_percorso", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "import_fingerprint_utc", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "cartella_lavoro_temporanea", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "cartella_lavoro_temporanea_scelta", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "cartella_backup", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "ambiente_ide", "INTEGER NOT NULL DEFAULT 0");
        AssicuraColonna(conn, "impostazioni", "ide_vs_percorso", "TEXT NOT NULL DEFAULT ''");
        AssicuraColonna(conn, "impostazioni", "ide_vscode_percorso", "TEXT NOT NULL DEFAULT ''");
        MigraModalitaLavoroDaLegacy(conn);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS chat_contesto_file (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  sessione_id INTEGER NOT NULL,
  percorso TEXT NOT NULL,
  e_allegato INTEGER NOT NULL DEFAULT 0,
  profondita INTEGER NOT NULL DEFAULT 0,
  ordine INTEGER NOT NULL DEFAULT 0,
  FOREIGN KEY (sessione_id) REFERENCES chat_sessione(id) ON DELETE CASCADE
);
DROP TABLE IF EXISTS chat_contesto_arco;
DROP TABLE IF EXISTS chat_contesto_simbolo;
DROP TABLE IF EXISTS chat_contesto_arco_simbolo;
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
";
            cmd.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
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
";
            cmd.ExecuteNonQuery();
        }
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

    /// <summary>
    /// Una tantum: copia da competenze_sviluppo / competenze_scelte se presenti e modalità non ancora scelta.
    /// I valori numerici 0/1/2 restano validi (Analisi/Manutenzione/Sviluppo).
    /// </summary>
    private static void MigraModalitaLavoroDaLegacy(SqliteConnection conn)
    {
        if (!HaColonna(conn, "impostazioni", "competenze_sviluppo"))
            return;
        try
        {
            var haScelte = HaColonna(conn, "impostazioni", "competenze_scelte");
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = haScelte
                    ? @"UPDATE impostazioni
SET modalita_lavoro = competenze_sviluppo,
    modalita_lavoro_scelta = COALESCE(competenze_scelte, 0)
WHERE id = 1 AND (modalita_lavoro_scelta IS NULL OR modalita_lavoro_scelta = 0);"
                    : @"UPDATE impostazioni
SET modalita_lavoro = competenze_sviluppo,
    modalita_lavoro_scelta = CASE WHEN competenze_sviluppo >= 0 THEN 1 ELSE 0 END
WHERE id = 1 AND (modalita_lavoro_scelta IS NULL OR modalita_lavoro_scelta = 0);";
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // ignore: DB senza colonne legacy utilizzabili
        }
    }
}
