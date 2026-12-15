using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Persistenza tipizzata cache analisi/ricerca dialogo per sessione chat.</summary>
public static class ChatCacheDialogoStore
{
    public static string FingerprintSolution(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionPath))
            return "";
        try
        {
            return Path.GetFullPath(info.SolutionPath).TrimEnd('\\', '/').ToLowerInvariant();
        }
        catch
        {
            return (info.SolutionPath ?? "").Trim().ToLowerInvariant();
        }
    }

    public static void Carica(string percorsoSoluzione, string fingerprintAtteso, DialogoChatScope scope)
    {
        if (scope == null || string.IsNullOrWhiteSpace(percorsoSoluzione))
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized()) return;
            var percorso = Path.GetFullPath(percorsoSoluzione.Trim());
            using (var conn = SolutionDatabase.Open())
            {
                long? sessioneId = null;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT id FROM chat_sessione WHERE percorso_soluzione = @p;";
                    cmd.Parameters.AddWithValue("@p", percorso);
                    var id = cmd.ExecuteScalar();
                    if (id == null || id == DBNull.Value)
                        return;
                    sessioneId = Convert.ToInt64(id);
                }
                string fp = "";
                string chiavePerimetro = "";
                string sintesi = "";
                string domanda = "";
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT fingerprint, chiave_perimetro, sintesi, domanda
FROM chat_cache_analisi WHERE sessione_id = @s LIMIT 1;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        if (r.Read())
                        {
                            fp = r.IsDBNull(0) ? "" : r.GetString(0);
                            chiavePerimetro = r.IsDBNull(1) ? "" : r.GetString(1);
                            sintesi = r.IsDBNull(2) ? "" : r.GetString(2);
                            domanda = r.IsDBNull(3) ? "" : r.GetString(3);
                        }
                    }
                }
                if (!string.IsNullOrEmpty(fp)
                    && !string.Equals(fp, fingerprintAtteso ?? "", StringComparison.OrdinalIgnoreCase))
                {
                    Cancella(percorso);
                    return;
                }
                var fileValutati = new List<string>();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT percorso FROM chat_cache_analisi_file
WHERE sessione_id = @s ORDER BY ordine, rowid;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            if (!r.IsDBNull(0))
                                fileValutati.Add(r.GetString(0));
                        }
                    }
                }
                if (!string.IsNullOrWhiteSpace(sintesi) && fileValutati.Count > 0)
                    scope.CacheAnalisi.Ripristina(chiavePerimetro, sintesi, domanda, fileValutati);

                string chiaveSol = "";
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT fingerprint, chiave_solution FROM chat_cache_ricerca_meta
WHERE sessione_id = @s LIMIT 1;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        if (r.Read())
                        {
                            var fpR = r.IsDBNull(0) ? "" : r.GetString(0);
                            if (!string.IsNullOrEmpty(fpR)
                                && !string.Equals(fpR, fingerprintAtteso ?? "", StringComparison.OrdinalIgnoreCase))
                            {
                                CancellaRicerca(conn, null, sessioneId.Value);
                                return;
                            }
                            chiaveSol = r.IsDBNull(1) ? "" : r.GetString(1);
                        }
                    }
                }
                var simboloMap = new List<KeyValuePair<string, IList<string>>>();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT simbolo, percorso FROM chat_cache_ricerca_simbolo
WHERE sessione_id = @s ORDER BY simbolo, ordine, rowid;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    var tmp = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            var sim = r.IsDBNull(0) ? "" : r.GetString(0);
                            var path = r.IsDBNull(1) ? "" : r.GetString(1);
                            if (string.IsNullOrWhiteSpace(sim))
                                continue;
                            if (!tmp.TryGetValue(sim, out var lista))
                            {
                                lista = new List<string>();
                                tmp[sim] = lista;
                            }
                            if (!string.IsNullOrWhiteSpace(path))
                                lista.Add(path);
                        }
                    }
                    foreach (var kv in tmp)
                        simboloMap.Add(new KeyValuePair<string, IList<string>>(kv.Key, kv.Value));
                }
                var assenti = new List<string>();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT simbolo FROM chat_cache_ricerca_assente WHERE sessione_id = @s;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            if (!r.IsDBNull(0))
                                assenti.Add(r.GetString(0));
                        }
                    }
                }
                var fileEsp = new List<string>();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT percorso FROM chat_cache_ricerca_file WHERE sessione_id = @s;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            if (!r.IsDBNull(0))
                                fileEsp.Add(r.GetString(0));
                        }
                    }
                }
                var temi = new List<string>();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT termine FROM chat_cache_ricerca_tema WHERE sessione_id = @s;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            if (!r.IsDBNull(0))
                                temi.Add(r.GetString(0));
                        }
                    }
                }
                if (!string.IsNullOrEmpty(chiaveSol) || simboloMap.Count > 0 || temi.Count > 0 || fileEsp.Count > 0)
                    scope.CacheRicerca.Ripristina(chiaveSol, simboloMap, assenti, fileEsp, temi);
            }
        }
        catch
        {
            // non critico
        }
    }

    public static void Salva(string percorsoSoluzione, string fingerprint, DialogoChatScope scope)
    {
        if (scope == null || string.IsNullOrWhiteSpace(percorsoSoluzione))
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized()) return;
            var percorso = Path.GetFullPath(percorsoSoluzione.Trim());
            using (var conn = SolutionDatabase.Open())
            using (var tx = conn.BeginTransaction())
            {
                long sessioneId;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"INSERT INTO chat_sessione (percorso_soluzione, aggiornato_utc)
VALUES (@p, @u)
ON CONFLICT(percorso_soluzione) DO UPDATE SET aggiornato_utc = excluded.aggiornato_utc;";
                    cmd.Parameters.AddWithValue("@p", percorso);
                    cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
                    cmd.ExecuteNonQuery();
                    cmd.CommandText = "SELECT id FROM chat_sessione WHERE percorso_soluzione = @p;";
                    sessioneId = Convert.ToInt64(cmd.ExecuteScalar());
                }
                CancellaAnalisi(conn, tx, sessioneId);
                CancellaRicerca(conn, tx, sessioneId);
                var an = scope.CacheAnalisi;
                if (an.HaValore)
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"INSERT INTO chat_cache_analisi
(sessione_id, fingerprint, chiave_perimetro, sintesi, domanda)
VALUES (@s, @f, @k, @si, @d);";
                        cmd.Parameters.AddWithValue("@s", sessioneId);
                        cmd.Parameters.AddWithValue("@f", fingerprint ?? "");
                        cmd.Parameters.AddWithValue("@k", an.ChiavePerimetro ?? "");
                        cmd.Parameters.AddWithValue("@si", an.SintesiSnapshot ?? "");
                        cmd.Parameters.AddWithValue("@d", an.DomandaOriginale ?? "");
                        cmd.ExecuteNonQuery();
                    }
                    var o = 0;
                    foreach (var p in an.FileValutati)
                    {
                        if (string.IsNullOrWhiteSpace(p))
                            continue;
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"INSERT INTO chat_cache_analisi_file (sessione_id, percorso, ordine)
VALUES (@s, @p, @o);";
                            cmd.Parameters.AddWithValue("@s", sessioneId);
                            cmd.Parameters.AddWithValue("@p", p);
                            cmd.Parameters.AddWithValue("@o", o++);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                var ric = scope.CacheRicerca;
                if (ric.HaContesto || !string.IsNullOrEmpty(ric.ChiaveSolution))
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"INSERT INTO chat_cache_ricerca_meta
(sessione_id, fingerprint, chiave_solution)
VALUES (@s, @f, @k);";
                        cmd.Parameters.AddWithValue("@s", sessioneId);
                        cmd.Parameters.AddWithValue("@f", fingerprint ?? "");
                        cmd.Parameters.AddWithValue("@k", ric.ChiaveSolution ?? "");
                        cmd.ExecuteNonQuery();
                    }
                    foreach (var kv in ric.SnapshotSimboloAFile)
                    {
                        var ord = 0;
                        if (kv.Value == null || kv.Value.Count == 0)
                        {
                            using (var cmd = conn.CreateCommand())
                            {
                                cmd.Transaction = tx;
                                cmd.CommandText = @"INSERT INTO chat_cache_ricerca_simbolo
(sessione_id, simbolo, percorso, ordine) VALUES (@s, @sim, '', 0);";
                                cmd.Parameters.AddWithValue("@s", sessioneId);
                                cmd.Parameters.AddWithValue("@sim", kv.Key);
                                cmd.ExecuteNonQuery();
                            }
                            continue;
                        }
                        foreach (var path in kv.Value)
                        {
                            using (var cmd = conn.CreateCommand())
                            {
                                cmd.Transaction = tx;
                                cmd.CommandText = @"INSERT INTO chat_cache_ricerca_simbolo
(sessione_id, simbolo, percorso, ordine) VALUES (@s, @sim, @p, @o);";
                                cmd.Parameters.AddWithValue("@s", sessioneId);
                                cmd.Parameters.AddWithValue("@sim", kv.Key);
                                cmd.Parameters.AddWithValue("@p", path ?? "");
                                cmd.Parameters.AddWithValue("@o", ord++);
                                cmd.ExecuteNonQuery();
                            }
                        }
                    }
                    foreach (var s in ric.SnapshotSimboliAssenti)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"INSERT INTO chat_cache_ricerca_assente (sessione_id, simbolo)
VALUES (@s, @sim);";
                            cmd.Parameters.AddWithValue("@s", sessioneId);
                            cmd.Parameters.AddWithValue("@sim", s);
                            cmd.ExecuteNonQuery();
                        }
                    }
                    foreach (var p in ric.FileEspansi)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"INSERT INTO chat_cache_ricerca_file (sessione_id, percorso)
VALUES (@s, @p);";
                            cmd.Parameters.AddWithValue("@s", sessioneId);
                            cmd.Parameters.AddWithValue("@p", p);
                            cmd.ExecuteNonQuery();
                        }
                    }
                    foreach (var t in ric.TerminiTema)
                    {
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"INSERT INTO chat_cache_ricerca_tema (sessione_id, termine)
VALUES (@s, @t);";
                            cmd.Parameters.AddWithValue("@s", sessioneId);
                            cmd.Parameters.AddWithValue("@t", t);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                tx.Commit();
            }
        }
        catch
        {
            // non critico
        }
    }

    public static void Cancella(string percorsoSoluzione)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione))
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized()) return;
            var percorso = Path.GetFullPath(percorsoSoluzione.Trim());
            using (var conn = SolutionDatabase.Open())
            using (var tx = conn.BeginTransaction())
            {
                long? sessioneId = null;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT id FROM chat_sessione WHERE percorso_soluzione = @p;";
                    cmd.Parameters.AddWithValue("@p", percorso);
                    var id = cmd.ExecuteScalar();
                    if (id == null || id == DBNull.Value)
                        return;
                    sessioneId = Convert.ToInt64(id);
                }
                CancellaAnalisi(conn, tx, sessioneId.Value);
                CancellaRicerca(conn, tx, sessioneId.Value);
                tx.Commit();
            }
        }
        catch
        {
            // non critico
        }
    }

    static void CancellaAnalisi(SqliteConnection conn, SqliteTransaction tx, long sessioneId)
    {
        using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = @"DELETE FROM chat_cache_analisi_file WHERE sessione_id = @s;
DELETE FROM chat_cache_analisi WHERE sessione_id = @s;";
            del.Parameters.AddWithValue("@s", sessioneId);
            del.ExecuteNonQuery();
        }
    }

    static void CancellaRicerca(SqliteConnection conn, SqliteTransaction? tx, long sessioneId)
    {
        using (var del = conn.CreateCommand())
        {
            if (tx != null)
                del.Transaction = tx;
            del.CommandText = @"DELETE FROM chat_cache_ricerca_simbolo WHERE sessione_id = @s;
DELETE FROM chat_cache_ricerca_assente WHERE sessione_id = @s;
DELETE FROM chat_cache_ricerca_file WHERE sessione_id = @s;
DELETE FROM chat_cache_ricerca_tema WHERE sessione_id = @s;
DELETE FROM chat_cache_ricerca_meta WHERE sessione_id = @s;";
            del.Parameters.AddWithValue("@s", sessioneId);
            del.ExecuteNonQuery();
        }
    }
}
