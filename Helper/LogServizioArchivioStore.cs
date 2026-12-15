using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Archivio del registro servizio agganciato a una sessione chat (chat_sessione_archivio.id).</summary>
public static class LogServizioArchivioStore
{
    public static void AssicuraTabelle(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS log_servizio_archivio (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  chat_id INTEGER NOT NULL,
  chiuso_utc TEXT NOT NULL,
  motivo TEXT NOT NULL DEFAULT '',
  righe_count INTEGER NOT NULL DEFAULT 0,
  riepilogo TEXT NULL
);
CREATE INDEX IF NOT EXISTS ix_log_servizio_archivio_chat
  ON log_servizio_archivio(chat_id, chiuso_utc DESC);
CREATE TABLE IF NOT EXISTS log_servizio_archivio_riga (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  archivio_id INTEGER NOT NULL,
  ord INTEGER NOT NULL DEFAULT 0,
  creato_utc TEXT NOT NULL DEFAULT '',
  riga TEXT NOT NULL,
  FOREIGN KEY (archivio_id) REFERENCES log_servizio_archivio(id) ON DELETE CASCADE
);
CREATE INDEX IF NOT EXISTS ix_log_servizio_archivio_riga_arch
  ON log_servizio_archivio_riga(archivio_id, ord);";
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Copia le righe attive di log_servizio sotto la chat archiviata.
    /// Non svuota l’attivo (lo fa LogServizioStore.Svuota).
    /// </summary>
    public static long ArchiviaDaAttivo(long chatId, string motivo)
    {
        if (chatId <= 0)
            return 0;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return 0;

            var righe = new List<(string Utc, string Testo)>();
            using (var conn = SolutionDatabase.Open())
            {
                AssicuraTabelle(conn);
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT creato_utc, riga FROM log_servizio ORDER BY id ASC;";
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var utc = r.IsDBNull(0) ? "" : r.GetString(0);
                            var testo = r.IsDBNull(1) ? "" : r.GetString(1);
                            if (!string.IsNullOrWhiteSpace(testo))
                                righe.Add((utc, testo));
                        }
                    }
                }

                if (righe.Count == 0)
                    return 0;

                using (var tx = conn.BeginTransaction())
                {
                    long archId;
                    using (var ins = conn.CreateCommand())
                    {
                        ins.Transaction = tx;
                        ins.CommandText = @"INSERT INTO log_servizio_archivio
(chat_id, chiuso_utc, motivo, righe_count, riepilogo)
VALUES (@c, @u, @m, @n, NULL);
SELECT last_insert_rowid();";
                        ins.Parameters.AddWithValue("@c", chatId);
                        ins.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
                        ins.Parameters.AddWithValue("@m", motivo ?? "");
                        ins.Parameters.AddWithValue("@n", righe.Count);
                        archId = Convert.ToInt64(ins.ExecuteScalar());
                    }

                    var ord = 0;
                    foreach (var (utc, testo) in righe)
                    {
                        using (var row = conn.CreateCommand())
                        {
                            row.Transaction = tx;
                            row.CommandText = @"INSERT INTO log_servizio_archivio_riga
(archivio_id, ord, creato_utc, riga) VALUES (@a, @o, @u, @r);";
                            row.Parameters.AddWithValue("@a", archId);
                            row.Parameters.AddWithValue("@o", ord++);
                            row.Parameters.AddWithValue("@u", utc);
                            row.Parameters.AddWithValue("@r", testo);
                            row.ExecuteNonQuery();
                        }
                    }

                    tx.Commit();
                    return archId;
                }
            }
        }
        catch
        {
            return 0;
        }
    }

    public static string CaricaTestoPerChat(long chatId)
    {
        if (chatId <= 0)
            return "";
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return "";
            using (var conn = SolutionDatabase.Open())
            {
                AssicuraTabelle(conn);
                // Ultimo archivio per quella chat (se più Pulisci in futuro).
                long archId = 0;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT id FROM log_servizio_archivio
WHERE chat_id = @c ORDER BY id DESC LIMIT 1;";
                    cmd.Parameters.AddWithValue("@c", chatId);
                    var o = cmd.ExecuteScalar();
                    if (o == null || o == DBNull.Value)
                        return "";
                    archId = Convert.ToInt64(o);
                }

                var sb = new System.Text.StringBuilder();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT riga FROM log_servizio_archivio_riga
WHERE archivio_id = @a ORDER BY ord, id;";
                    cmd.Parameters.AddWithValue("@a", archId);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            if (!r.IsDBNull(0))
                                sb.AppendLine(r.GetString(0));
                        }
                    }
                }
                return sb.ToString().TrimEnd();
            }
        }
        catch
        {
            return "";
        }
    }

    public static int ContaRighePerChat(long chatId)
    {
        if (chatId <= 0)
            return 0;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return 0;
            using (var conn = SolutionDatabase.Open())
            {
                AssicuraTabelle(conn);
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT COALESCE(SUM(righe_count), 0) FROM log_servizio_archivio WHERE chat_id = @c;";
                    cmd.Parameters.AddWithValue("@c", chatId);
                    var o = cmd.ExecuteScalar();
                    return o == null || o == DBNull.Value ? 0 : Convert.ToInt32(o);
                }
            }
        }
        catch
        {
            return 0;
        }
    }

    public static void EliminaPerChatIds(SqliteConnection conn, SqliteTransaction tx, IEnumerable<long> chatIds)
    {
        foreach (var chatId in chatIds)
        {
            if (chatId <= 0)
                continue;
            var archivi = new List<long>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT id FROM log_servizio_archivio WHERE chat_id = @c;";
                cmd.Parameters.AddWithValue("@c", chatId);
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                        archivi.Add(r.GetInt64(0));
                }
            }
            foreach (var a in archivi)
            {
                using (var delR = conn.CreateCommand())
                {
                    delR.Transaction = tx;
                    delR.CommandText = "DELETE FROM log_servizio_archivio_riga WHERE archivio_id = @a;";
                    delR.Parameters.AddWithValue("@a", a);
                    delR.ExecuteNonQuery();
                }
                using (var del = conn.CreateCommand())
                {
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM log_servizio_archivio WHERE id = @id;";
                    del.Parameters.AddWithValue("@id", a);
                    del.ExecuteNonQuery();
                }
            }
        }
    }
}
