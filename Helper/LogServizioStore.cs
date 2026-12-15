using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Log servizio persistente nel DB .cmai della solution (clear solo Svuota / Pulisci log / Reset).</summary>
public static class LogServizioStore
{
    const int MaxRighe = 5000;

    public static void AssicuraTabella(SqliteConnection conn)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS log_servizio (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  creato_utc TEXT NOT NULL,
  riga TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_log_servizio_id ON log_servizio(id);";
            cmd.ExecuteNonQuery();
        }
    }

    public static List<string> Carica()
    {
        var list = new List<string>();
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return list;
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT riga FROM log_servizio ORDER BY id ASC;";
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        if (!r.IsDBNull(0))
                            list.Add(r.GetString(0));
                    }
                }
            }
        }
        catch { /* non bloccare avvio */ }
        return list;
    }

    public static void Appendi(string riga)
    {
        if (string.IsNullOrWhiteSpace(riga))
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return;
            using (var conn = SolutionDatabase.Open())
            using (var tx = conn.BeginTransaction())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT INTO log_servizio (creato_utc, riga) VALUES (@u, @r);";
                    cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
                    cmd.Parameters.AddWithValue("@r", riga);
                    cmd.ExecuteNonQuery();
                }
                using (var trim = conn.CreateCommand())
                {
                    trim.Transaction = tx;
                    trim.CommandText = @"
DELETE FROM log_servizio
WHERE id NOT IN (SELECT id FROM log_servizio ORDER BY id DESC LIMIT " + MaxRighe + ");";
                    trim.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }
        catch { /* non bloccare UI */ }
    }

    public static void Svuota()
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return;
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM log_servizio;";
                cmd.ExecuteNonQuery();
            }
        }
        catch { /* ignore */ }
    }
}
