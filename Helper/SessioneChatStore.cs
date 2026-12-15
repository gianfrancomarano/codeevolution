using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

public sealed class MessaggioChatDto
{
    public string Autore { get; set; } = "";
    public string Testo { get; set; } = "";
    public bool IsUser { get; set; }
    public string Id { get; set; } = "";
    /// <summary>Colonna legacy (non più popolata; allegati restano nell'enunciazione del testo).</summary>
    public string PercorsiAllegati { get; set; } = "";
    /// <summary>"" = testo normale; "conferma_contesto"; "backup" = checkpoint ZIP in chat.</summary>
    public string Tipo { get; set; } = "";
    /// <summary>Path candidati (uno per riga) della conferma contesto.</summary>
    public string FileCandidati { get; set; } = "";
}

public sealed class CronologiaVoceDto
{
    public string Id { get; set; } = "";
    public string Domanda { get; set; } = "";
    public DateTime QuandoUtc { get; set; }
}

/// <summary>Legacy moduli contesto persistiti (allegati per domanda li sostituiscono).</summary>
public sealed class ContestoFileDto
{
    public string Percorso { get; set; } = "";
    public bool EAllegato { get; set; }
    public int Profondita { get; set; }
    public int Ordine { get; set; }
}

public sealed class SessioneChatDto
{
    public string PercorsoSoluzione { get; set; } = "";
    public long BackupArchivioId { get; set; }
    public string PathBackupZip { get; set; } = "";
    public List<MessaggioChatDto> Messaggi { get; set; } = new List<MessaggioChatDto>();
    public List<CronologiaVoceDto> Cronologia { get; set; } = new List<CronologiaVoceDto>();
    public List<ContestoFileDto> ContestoFile { get; set; } = new List<ContestoFileDto>();
}

/// <summary>Conversazione + cronologia + moduli contesto nel DB .cmai della solution.</summary>
public static class SessioneChatStore
{
    public static SessioneChatDto? Carica(string percorsoSoluzione)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(percorsoSoluzione))
                return null;
            if (!SolutionDatabase.TryEnsureInitialized())
                return null;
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
                        return null;
                    sessioneId = Convert.ToInt64(id);
                }
                var dto = new SessioneChatDto { PercorsoSoluzione = percorso };
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT backup_archivio_id, path_backup_zip FROM chat_sessione WHERE id = @s;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        if (r.Read())
                        {
                            dto.BackupArchivioId = r.IsDBNull(0) ? 0 : r.GetInt64(0);
                            dto.PathBackupZip = r.IsDBNull(1) ? "" : r.GetString(1);
                        }
                    }
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT id, autore, testo, is_user, percorsi_allegati, tipo, file_candidati FROM chat_messaggio
WHERE sessione_id = @s ORDER BY ordine, rowid;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            dto.Messaggi.Add(new MessaggioChatDto
                            {
                                Id = r.IsDBNull(0) ? "" : r.GetString(0),
                                Autore = r.IsDBNull(1) ? "" : r.GetString(1),
                                Testo = r.IsDBNull(2) ? "" : r.GetString(2),
                                IsUser = !r.IsDBNull(3) && r.GetInt32(3) != 0,
                                PercorsiAllegati = r.FieldCount > 4 && !r.IsDBNull(4) ? r.GetString(4) : "",
                                Tipo = r.FieldCount > 5 && !r.IsDBNull(5) ? r.GetString(5) : "",
                                FileCandidati = r.FieldCount > 6 && !r.IsDBNull(6) ? r.GetString(6) : ""
                            });
                        }
                    }
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT id, domanda, quando_utc FROM chat_cronologia
WHERE sessione_id = @s ORDER BY ordine, rowid;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            DateTime.TryParse(r.IsDBNull(2) ? "" : r.GetString(2), null,
                                System.Globalization.DateTimeStyles.RoundtripKind, out var quando);
                            dto.Cronologia.Add(new CronologiaVoceDto
                            {
                                Id = r.IsDBNull(0) ? "" : r.GetString(0),
                                Domanda = r.IsDBNull(1) ? "" : r.GetString(1),
                                QuandoUtc = quando == default ? DateTime.UtcNow : quando
                            });
                        }
                    }
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT percorso, e_allegato, profondita, ordine FROM chat_contesto_file
WHERE sessione_id = @s ORDER BY ordine, rowid;";
                    cmd.Parameters.AddWithValue("@s", sessioneId.Value);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            dto.ContestoFile.Add(new ContestoFileDto
                            {
                                Percorso = r.IsDBNull(0) ? "" : r.GetString(0),
                                EAllegato = !r.IsDBNull(1) && r.GetInt32(1) != 0,
                                Profondita = r.IsDBNull(2) ? 0 : r.GetInt32(2),
                                Ordine = r.IsDBNull(3) ? 0 : r.GetInt32(3)
                            });
                        }
                    }
                }
                return dto;
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Inserisce o aggiorna un solo messaggio (niente rewrite intera chat).</summary>
    public static void UpsertMessaggio(string percorsoSoluzione, MessaggioChatDto messaggio, int ordine)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione) || messaggio == null)
            return;
        if (string.IsNullOrWhiteSpace(messaggio.Testo) && string.IsNullOrWhiteSpace(messaggio.Id))
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized()) return;
            var percorso = Path.GetFullPath(percorsoSoluzione.Trim());
            var mid = string.IsNullOrWhiteSpace(messaggio.Id) ? Guid.NewGuid().ToString("N") : messaggio.Id;
            if (string.IsNullOrWhiteSpace(messaggio.Id))
                messaggio.Id = mid;
            using (var conn = SolutionDatabase.Open())
            using (var tx = conn.BeginTransaction())
            {
                var sessioneId = AssicuraSessione(conn, tx, percorso);
                using (var upd = conn.CreateCommand())
                {
                    upd.Transaction = tx;
                    upd.CommandText = @"UPDATE chat_messaggio
SET autore = @a, testo = @t, is_user = @u, percorsi_allegati = @pa, tipo = @ti, file_candidati = @fc
WHERE id = @id AND sessione_id = @s;";
                    upd.Parameters.AddWithValue("@a", messaggio.Autore ?? "");
                    upd.Parameters.AddWithValue("@t", messaggio.Testo ?? "");
                    upd.Parameters.AddWithValue("@u", messaggio.IsUser ? 1 : 0);
                    upd.Parameters.AddWithValue("@pa", messaggio.PercorsiAllegati ?? "");
                    upd.Parameters.AddWithValue("@ti", messaggio.Tipo ?? "");
                    upd.Parameters.AddWithValue("@fc", messaggio.FileCandidati ?? "");
                    upd.Parameters.AddWithValue("@id", mid);
                    upd.Parameters.AddWithValue("@s", sessioneId);
                    var n = upd.ExecuteNonQuery();
                    if (n == 0)
                    {
                        using (var ins = conn.CreateCommand())
                        {
                            ins.Transaction = tx;
                            ins.CommandText = @"INSERT INTO chat_messaggio
(id, sessione_id, autore, testo, is_user, ordine, creato_utc, percorsi_allegati, tipo, file_candidati)
VALUES (@id, @s, @a, @t, @u, @o, @c, @pa, @ti, @fc);";
                            ins.Parameters.AddWithValue("@id", mid);
                            ins.Parameters.AddWithValue("@s", sessioneId);
                            ins.Parameters.AddWithValue("@a", messaggio.Autore ?? "");
                            ins.Parameters.AddWithValue("@t", messaggio.Testo ?? "");
                            ins.Parameters.AddWithValue("@u", messaggio.IsUser ? 1 : 0);
                            ins.Parameters.AddWithValue("@o", ordine);
                            ins.Parameters.AddWithValue("@c", SolutionDatabase.UtcNow());
                            ins.Parameters.AddWithValue("@pa", messaggio.PercorsiAllegati ?? "");
                            ins.Parameters.AddWithValue("@ti", messaggio.Tipo ?? "");
                            ins.Parameters.AddWithValue("@fc", messaggio.FileCandidati ?? "");
                            ins.ExecuteNonQuery();
                        }
                    }
                }
                ToccaSessione(conn, tx, sessioneId);
                tx.Commit();
            }
        }
        catch
        {
            // non critico
        }
    }

    /// <summary>Aggiorna solo il testo di un messaggio già presente.</summary>
    public static void AggiornaTestoMessaggio(string percorsoSoluzione, string idMessaggio, string testo)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione) || string.IsNullOrWhiteSpace(idMessaggio))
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
                using (var upd = conn.CreateCommand())
                {
                    upd.Transaction = tx;
                    upd.CommandText = @"UPDATE chat_messaggio SET testo = @t
WHERE id = @id AND sessione_id = @s;";
                    upd.Parameters.AddWithValue("@t", testo ?? "");
                    upd.Parameters.AddWithValue("@id", idMessaggio);
                    upd.Parameters.AddWithValue("@s", sessioneId.Value);
                    var n = upd.ExecuteNonQuery();
                    if (n == 0 && !string.IsNullOrWhiteSpace(testo))
                    {
                        using (var ins = conn.CreateCommand())
                        {
                            ins.Transaction = tx;
                            ins.CommandText = @"INSERT INTO chat_messaggio
(id, sessione_id, autore, testo, is_user, ordine, creato_utc, percorsi_allegati, tipo, file_candidati)
VALUES (@id, @s, @a, @t, 0, 9999, @c, '', '', '');";
                            ins.Parameters.AddWithValue("@id", idMessaggio);
                            ins.Parameters.AddWithValue("@s", sessioneId.Value);
                            ins.Parameters.AddWithValue("@a", "CodeMasterAI");
                            ins.Parameters.AddWithValue("@t", testo ?? "");
                            ins.Parameters.AddWithValue("@c", SolutionDatabase.UtcNow());
                            ins.ExecuteNonQuery();
                        }
                    }
                }
                ToccaSessione(conn, tx, sessioneId.Value);
                tx.Commit();
            }
        }
        catch
        {
            // non critico
        }
    }

    /// <summary>Inserisce una voce cronologia se non esiste già (per id).</summary>
    public static void UpsertCronologia(string percorsoSoluzione, ChatCronologiaVoce voce, int ordine)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione) || voce == null || string.IsNullOrWhiteSpace(voce.Domanda))
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized()) return;
            var percorso = Path.GetFullPath(percorsoSoluzione.Trim());
            var cid = string.IsNullOrWhiteSpace(voce.Id) ? Guid.NewGuid().ToString("N") : voce.Id;
            if (string.IsNullOrWhiteSpace(voce.Id))
                voce.Id = cid;
            using (var conn = SolutionDatabase.Open())
            using (var tx = conn.BeginTransaction())
            {
                var sessioneId = AssicuraSessione(conn, tx, percorso);
                using (var chk = conn.CreateCommand())
                {
                    chk.Transaction = tx;
                    chk.CommandText = "SELECT 1 FROM chat_cronologia WHERE id = @id AND sessione_id = @s LIMIT 1;";
                    chk.Parameters.AddWithValue("@id", cid);
                    chk.Parameters.AddWithValue("@s", sessioneId);
                    if (chk.ExecuteScalar() != null)
                    {
                        tx.Commit();
                        return;
                    }
                }
                using (var ins = conn.CreateCommand())
                {
                    ins.Transaction = tx;
                    ins.CommandText = @"INSERT INTO chat_cronologia
(id, sessione_id, domanda, quando_utc, ordine)
VALUES (@id, @s, @d, @q, @o);";
                    ins.Parameters.AddWithValue("@id", cid);
                    ins.Parameters.AddWithValue("@s", sessioneId);
                    ins.Parameters.AddWithValue("@d", voce.Domanda ?? "");
                    ins.Parameters.AddWithValue("@q", voce.QuandoUtc.ToString("o"));
                    ins.Parameters.AddWithValue("@o", ordine);
                    ins.ExecuteNonQuery();
                }
                ToccaSessione(conn, tx, sessioneId);
                tx.Commit();
            }
        }
        catch
        {
            // non critico
        }
    }

    private static long AssicuraSessione(SqliteConnection conn, SqliteTransaction tx, string percorso)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = @"INSERT INTO chat_sessione (percorso_soluzione, aggiornato_utc)
VALUES (@p, @u)
ON CONFLICT(percorso_soluzione) DO UPDATE SET aggiornato_utc = excluded.aggiornato_utc;";
            cmd.Parameters.AddWithValue("@p", percorso);
            cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
            cmd.ExecuteNonQuery();
            cmd.Parameters.Clear();
            cmd.CommandText = "SELECT id FROM chat_sessione WHERE percorso_soluzione = @p;";
            cmd.Parameters.AddWithValue("@p", percorso);
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    private static void ToccaSessione(SqliteConnection conn, SqliteTransaction tx, long sessioneId)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE chat_sessione SET aggiornato_utc = @u WHERE id = @s;";
            cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
            cmd.Parameters.AddWithValue("@s", sessioneId);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Collega lo ZIP di Backup alla sessione attiva (un solo backup per chat).</summary>
    public static void ImpostaBackup(string percorsoSoluzione, long archivioId, string pathZip)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione))
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return;
            var percorso = Path.GetFullPath(percorsoSoluzione.Trim());
            using (var conn = SolutionDatabase.Open())
            using (var tx = conn.BeginTransaction())
            {
                var sessioneId = AssicuraSessione(conn, tx, percorso);
                using (var cmd = conn.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"UPDATE chat_sessione
SET backup_archivio_id = @a, path_backup_zip = @z, aggiornato_utc = @u
WHERE id = @s;";
                    cmd.Parameters.AddWithValue("@a", archivioId);
                    cmd.Parameters.AddWithValue("@z", pathZip ?? "");
                    cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
                    cmd.Parameters.AddWithValue("@s", sessioneId);
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
        }
        catch
        {
            // non critico
        }
    }

    /// <summary>Azzera il collegamento backup (nuova chat / Svuota).</summary>
    public static void AzzeraBackup(string percorsoSoluzione)
    {
        ImpostaBackup(percorsoSoluzione, 0, "");
    }

    public static void Salva(
        string percorsoSoluzione,
        IList<MessaggioChatDto> messaggi,
        IEnumerable<ChatCronologiaVoce>? cronologia = null,
        IList<ContestoFileDto>? contestoFile = null)
    {
        if (string.IsNullOrWhiteSpace(percorsoSoluzione) || messaggi == null)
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
                using (var del = conn.CreateCommand())
                {
                    del.Transaction = tx;
                    del.CommandText = @"DELETE FROM chat_messaggio WHERE sessione_id = @s;
DELETE FROM chat_cronologia WHERE sessione_id = @s;
DELETE FROM chat_contesto_file WHERE sessione_id = @s;";
                    del.Parameters.AddWithValue("@s", sessioneId);
                    del.ExecuteNonQuery();
                }
                var ordine = 0;
                foreach (var m in messaggi)
                {
                    if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                        continue;
                    var mid = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id;
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = @"INSERT INTO chat_messaggio
(id, sessione_id, autore, testo, is_user, ordine, creato_utc, percorsi_allegati, tipo, file_candidati)
VALUES (@id, @s, @a, @t, @u, @o, @c, @pa, @ti, @fc);";
                        cmd.Parameters.AddWithValue("@id", mid);
                        cmd.Parameters.AddWithValue("@s", sessioneId);
                        cmd.Parameters.AddWithValue("@a", m.Autore ?? "");
                        cmd.Parameters.AddWithValue("@t", m.Testo ?? "");
                        cmd.Parameters.AddWithValue("@u", m.IsUser ? 1 : 0);
                        cmd.Parameters.AddWithValue("@o", ordine++);
                        cmd.Parameters.AddWithValue("@c", SolutionDatabase.UtcNow());
                        cmd.Parameters.AddWithValue("@pa", m.PercorsiAllegati ?? "");
                        cmd.Parameters.AddWithValue("@ti", m.Tipo ?? "");
                        cmd.Parameters.AddWithValue("@fc", m.FileCandidati ?? "");
                        cmd.ExecuteNonQuery();
                    }
                }
                var ordC = 0;
                if (cronologia != null)
                {
                    foreach (var c in cronologia)
                    {
                        if (c == null || string.IsNullOrWhiteSpace(c.Domanda))
                            continue;
                        var cid = string.IsNullOrWhiteSpace(c.Id) ? Guid.NewGuid().ToString("N") : c.Id;
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"INSERT INTO chat_cronologia
(id, sessione_id, domanda, quando_utc, ordine)
VALUES (@id, @s, @d, @q, @o);";
                            cmd.Parameters.AddWithValue("@id", cid);
                            cmd.Parameters.AddWithValue("@s", sessioneId);
                            cmd.Parameters.AddWithValue("@d", c.Domanda ?? "");
                            cmd.Parameters.AddWithValue("@q", c.QuandoUtc.ToString("o"));
                            cmd.Parameters.AddWithValue("@o", ordC++);
                            cmd.ExecuteNonQuery();
                        }
                    }
                }
                if (contestoFile != null)
                {
                    foreach (var f in contestoFile)
                    {
                        if (f == null || string.IsNullOrWhiteSpace(f.Percorso))
                            continue;
                        using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = @"INSERT INTO chat_contesto_file
(sessione_id, percorso, e_allegato, profondita, ordine)
VALUES (@s, @p, @a, @pr, @o);";
                            cmd.Parameters.AddWithValue("@s", sessioneId);
                            cmd.Parameters.AddWithValue("@p", f.Percorso);
                            cmd.Parameters.AddWithValue("@a", f.EAllegato ? 1 : 0);
                            cmd.Parameters.AddWithValue("@pr", f.Profondita);
                            cmd.Parameters.AddWithValue("@o", f.Ordine);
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
}
