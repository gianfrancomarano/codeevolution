using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

public sealed class SessioneArchivioDto
{
    public long Id { get; set; }
    public string PercorsoSoluzione { get; set; } = "";
    public string Titolo { get; set; } = "";
    public DateTime InizioUtc { get; set; }
    public DateTime? FineUtc { get; set; }
    public List<MessaggioChatDto> Messaggi { get; set; } = new List<MessaggioChatDto>();

    public string InizioLocale => InizioUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    public string FineLocale => FineUtc.HasValue
        ? FineUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm")
        : "in corso";

    public string Domanda
    {
        get
        {
            var t = string.IsNullOrWhiteSpace(Titolo) ? "(senza titolo)" : Titolo.Trim();
            return t;
        }
    }

    /// <summary>Titolo in sidebar Storico (senza parentesi tecniche).</summary>
    public string TitoloLista =>
        string.IsNullOrWhiteSpace(Titolo) ? "Chat senza titolo" : Titolo.Trim();

    /// <summary>Periodo leggibile per sessioni archiviate.</summary>
    public string PeriodoLista => FineUtc.HasValue
        ? "dal " + InizioLocale + " al " + FineLocale
        : "dal " + InizioLocale + " (aperta)";

    public string EtichettaLista => InizioLocale + " → " + FineLocale + " · " + Domanda;

    /// <summary>Testo sidebar: quante righe di registro sono collegate (impostato dalla UI).</summary>
    public string EtichettaRegistro { get; set; } = "";
}

public sealed class BackupChatMetaDto
{
    public string CreatoUtc { get; set; } = "";
    public string Titolo { get; set; } = "";
    public string PercorsoSoluzione { get; set; } = "";
    /// <summary>Id progressivo in chat_sessione_archivio (identifica il backup).</summary>
    public long IdArchivio { get; set; }
    public string PathZip { get; set; } = "";
    /// <summary>Snapshot 1:1 della chat attiva al momento del backup.</summary>
    public List<BackupChatMessaggioDto> Messaggi { get; set; } = new List<BackupChatMessaggioDto>();
    /// <summary>Legacy: elenco sessioni del giorno (solo lettura fallback).</summary>
    public List<BackupChatMetaSessioneDto> Sessioni { get; set; } = new List<BackupChatMetaSessioneDto>();
}

public sealed class BackupChatMessaggioDto
{
    public string Id { get; set; } = "";
    public string Autore { get; set; } = "";
    public string Testo { get; set; } = "";
    public bool IsUser { get; set; }
    public string Tipo { get; set; } = "";
}

public sealed class BackupChatMetaSessioneDto
{
    public long Id { get; set; }
    public string Titolo { get; set; } = "";
    public string InizioUtc { get; set; } = "";
    public string? FineUtc { get; set; }
}

/// <summary>Sessioni chat archiviate (inizio/fine). Svuota chiude e conserva; lettura sola da Storico.</summary>
public static class ChatSessioneArchivioStore
{
    public static long AssicuraSessioneAperta(string percorsoSoluzione)
    {
        var percorso = Normalizza(percorsoSoluzione);
        if (string.IsNullOrWhiteSpace(percorso))
            return 0;
        if (!SolutionDatabase.TryEnsureInitialized())
            return 0;
        using (var conn = SolutionDatabase.Open())
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"SELECT id FROM chat_sessione_archivio
WHERE percorso_soluzione = @p AND fine_utc IS NULL
ORDER BY id DESC LIMIT 1;";
                cmd.Parameters.AddWithValue("@p", percorso);
                var o = cmd.ExecuteScalar();
                if (o != null && o != DBNull.Value)
                    return Convert.ToInt64(o);
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"INSERT INTO chat_sessione_archivio
(percorso_soluzione, titolo, inizio_utc, fine_utc)
VALUES (@p, '', @i, NULL);
SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("@p", percorso);
                cmd.Parameters.AddWithValue("@i", SolutionDatabase.UtcNow());
                return Convert.ToInt64(cmd.ExecuteScalar());
            }
        }
    }

    public static void ChiudiESalva(
        string percorsoSoluzione,
        IList<MessaggioChatDto> messaggi,
        string? titoloDaPrimaDomanda)
    {
        var percorso = Normalizza(percorsoSoluzione);
        if (string.IsNullOrWhiteSpace(percorso))
            return;
        if (messaggi == null || messaggi.Count == 0)
            return;
        if (!SolutionDatabase.TryEnsureInitialized()) return;
        var archivioId = AssicuraSessioneAperta(percorso);
        if (archivioId <= 0)
            return;
        var titolo = (titoloDaPrimaDomanda ?? "").Trim();
        if (string.IsNullOrWhiteSpace(titolo))
        {
            foreach (var m in messaggi)
            {
                if (m != null && m.IsUser && !string.IsNullOrWhiteSpace(m.Testo))
                {
                    titolo = m.Testo.Trim();
                    break;
                }
            }
        }
        if (titolo.Length > 120)
            titolo = titolo.Substring(0, 117) + "…";
        using (var conn = SolutionDatabase.Open())
        using (var tx = conn.BeginTransaction())
        {
            using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM chat_sessione_archivio_msg WHERE archivio_id = @a;";
                del.Parameters.AddWithValue("@a", archivioId);
                del.ExecuteNonQuery();
            }
            var ordine = 0;
            foreach (var m in messaggi)
            {
                if (m == null)
                    continue;
                using (var ins = conn.CreateCommand())
                {
                    ins.Transaction = tx;
                    ins.CommandText = @"INSERT INTO chat_sessione_archivio_msg
(archivio_id, id_msg, autore, testo, is_user, ordine, quando_utc)
VALUES (@a, @id, @au, @t, @u, @o, @q);";
                    ins.Parameters.AddWithValue("@a", archivioId);
                    ins.Parameters.AddWithValue("@id", m.Id ?? "");
                    ins.Parameters.AddWithValue("@au", m.Autore ?? "");
                    ins.Parameters.AddWithValue("@t", m.Testo ?? "");
                    ins.Parameters.AddWithValue("@u", m.IsUser ? 1 : 0);
                    ins.Parameters.AddWithValue("@o", ordine++);
                    ins.Parameters.AddWithValue("@q", SolutionDatabase.UtcNow());
                    ins.ExecuteNonQuery();
                }
            }
            using (var upd = conn.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText = @"UPDATE chat_sessione_archivio
SET titolo = @t, fine_utc = @f WHERE id = @id;";
                upd.Parameters.AddWithValue("@t", titolo);
                upd.Parameters.AddWithValue("@f", SolutionDatabase.UtcNow());
                upd.Parameters.AddWithValue("@id", archivioId);
                upd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        // Registro servizio della chat → archivio agganciato (prima dello Svuota log attivo).
        LogServizioArchivioStore.ArchiviaDaAttivo(archivioId, "svuota_chat");
    }

    public static IReadOnlyList<SessioneArchivioDto> Elenca(string percorsoSoluzione, DateTime? giornoLocale = null)
    {
        var lista = new List<SessioneArchivioDto>();
        var percorso = Normalizza(percorsoSoluzione);
        if (string.IsNullOrWhiteSpace(percorso))
            return lista;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return lista;
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"SELECT id, percorso_soluzione, titolo, inizio_utc, fine_utc
FROM chat_sessione_archivio WHERE percorso_soluzione = @p
ORDER BY COALESCE(fine_utc, inizio_utc) DESC, id DESC;";
                cmd.Parameters.AddWithValue("@p", percorso);
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        var dto = LeggiTestata(r);
                        if (giornoLocale.HasValue && !CoincideGiornoLocale(dto, giornoLocale.Value))
                            continue;
                        lista.Add(dto);
                    }
                }
            }
        }
        catch
        {
            // ignore
        }
        return lista;
    }

    /// <summary>Solo sessioni chiuse (dopo Svuota). Per UI Storico: non include la chat aperta.</summary>
    public static IReadOnlyList<SessioneArchivioDto> ElencaArchiviate(string percorsoSoluzione, DateTime? giornoLocale = null)
    {
        return Elenca(percorsoSoluzione, giornoLocale)
            .Where(s => s != null && s.FineUtc.HasValue)
            .ToList();
    }

    /// <summary>Conteggio sessioni archiviate con data fine locale &lt; giorno (salta la chat aperta).</summary>
    public static int ContaPrecedentiA(string percorsoSoluzione, DateTime giornoLocale)
    {
        var soglia = giornoLocale.Date;
        var n = 0;
        foreach (var s in Elenca(percorsoSoluzione))
        {
            if (s == null || !s.FineUtc.HasValue)
                continue;
            var rif = s.FineUtc.Value.ToLocalTime().Date;
            if (rif < soglia)
                n++;
        }
        return n;
    }

    /// <summary>Elimina sessioni archiviate con data fine locale &lt; giorno. Non tocca la chat aperta.</summary>
    public static int EliminaPrecedentiA(string percorsoSoluzione, DateTime giornoLocale)
    {
        var ids = new List<long>();
        var soglia = giornoLocale.Date;
        foreach (var s in Elenca(percorsoSoluzione))
        {
            if (s == null || s.Id <= 0 || !s.FineUtc.HasValue)
                continue;
            var rif = s.FineUtc.Value.ToLocalTime().Date;
            if (rif < soglia)
                ids.Add(s.Id);
        }
        return EliminaPerId(ids);
    }

    /// <summary>Elimina le sessioni archivio indicate (messaggi + riga). Restituisce quante eliminate.</summary>
    public static int EliminaPerId(IEnumerable<long> ids)
    {
        if (ids == null)
            return 0;
        var elenco = ids.Where(id => id > 0).Distinct().ToList();
        if (elenco.Count == 0)
            return 0;
        var n = 0;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return 0;
            using (var conn = SolutionDatabase.Open())
            using (var tx = conn.BeginTransaction())
            {
                LogServizioArchivioStore.AssicuraTabelle(conn);
                LogServizioArchivioStore.EliminaPerChatIds(conn, tx, elenco);
                foreach (var id in elenco)
                {
                    using (var delMsg = conn.CreateCommand())
                    {
                        delMsg.Transaction = tx;
                        delMsg.CommandText = "DELETE FROM chat_sessione_archivio_msg WHERE archivio_id = @a;";
                        delMsg.Parameters.AddWithValue("@a", id);
                        delMsg.ExecuteNonQuery();
                    }
                    using (var del = conn.CreateCommand())
                    {
                        del.Transaction = tx;
                        del.CommandText = "DELETE FROM chat_sessione_archivio WHERE id = @id;";
                        del.Parameters.AddWithValue("@id", id);
                        n += del.ExecuteNonQuery();
                    }
                }
                tx.Commit();
            }
        }
        catch
        {
            return n;
        }
        return n;
    }

    public static SessioneArchivioDto? CaricaCompleta(long archivioId)
    {
        if (archivioId <= 0)
            return null;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return null;
            using (var conn = SolutionDatabase.Open())
            {
                SessioneArchivioDto? dto = null;
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT id, percorso_soluzione, titolo, inizio_utc, fine_utc
FROM chat_sessione_archivio WHERE id = @id;";
                    cmd.Parameters.AddWithValue("@id", archivioId);
                    using (var r = cmd.ExecuteReader())
                    {
                        if (!r.Read())
                            return null;
                        dto = LeggiTestata(r);
                    }
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT id_msg, autore, testo, is_user, ordine FROM chat_sessione_archivio_msg
WHERE archivio_id = @a ORDER BY ordine, id;";
                    cmd.Parameters.AddWithValue("@a", archivioId);
                    using (var r = cmd.ExecuteReader())
                    {
                        while (r.Read())
                        {
                            dto!.Messaggi.Add(new MessaggioChatDto
                            {
                                Id = r.IsDBNull(0) ? "" : r.GetString(0),
                                Autore = r.IsDBNull(1) ? "" : r.GetString(1),
                                Testo = r.IsDBNull(2) ? "" : r.GetString(2),
                                IsUser = !r.IsDBNull(3) && r.GetInt32(3) != 0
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

    /// <summary>
    /// Crea una riga archivio chiusa con lo snapshot messaggi (per Backup a metà chat).
    /// Non chiude la sessione «in corso» usata da Svuota/Storico.
    /// </summary>
    public static long CreaSnapshotChiuso(
        string percorsoSoluzione,
        IList<MessaggioChatDto> messaggi,
        string? titoloDaPrimaDomanda)
    {
        var percorso = Normalizza(percorsoSoluzione);
        if (string.IsNullOrWhiteSpace(percorso))
            return 0;
        if (messaggi == null)
            messaggi = new List<MessaggioChatDto>();
        if (!SolutionDatabase.TryEnsureInitialized())
            return 0;
        var titolo = (titoloDaPrimaDomanda ?? "").Trim();
        if (string.IsNullOrWhiteSpace(titolo))
        {
            foreach (var m in messaggi)
            {
                if (m != null && m.IsUser && !string.IsNullOrWhiteSpace(m.Testo)
                    && !string.Equals(m.Tipo, "backup", StringComparison.OrdinalIgnoreCase))
                {
                    titolo = m.Testo.Trim();
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(titolo))
            titolo = "(backup)";
        if (titolo.Length > 120)
            titolo = titolo.Substring(0, 117) + "…";
        var ora = SolutionDatabase.UtcNow();
        using (var conn = SolutionDatabase.Open())
        using (var tx = conn.BeginTransaction())
        {
            long archivioId;
            using (var ins = conn.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText = @"INSERT INTO chat_sessione_archivio
(percorso_soluzione, titolo, inizio_utc, fine_utc)
VALUES (@p, @t, @i, @f);
SELECT last_insert_rowid();";
                ins.Parameters.AddWithValue("@p", percorso);
                ins.Parameters.AddWithValue("@t", titolo);
                ins.Parameters.AddWithValue("@i", ora);
                ins.Parameters.AddWithValue("@f", ora);
                archivioId = Convert.ToInt64(ins.ExecuteScalar());
            }
            var ordine = 0;
            foreach (var m in messaggi)
            {
                if (m == null)
                    continue;
                using (var msg = conn.CreateCommand())
                {
                    msg.Transaction = tx;
                    msg.CommandText = @"INSERT INTO chat_sessione_archivio_msg
(archivio_id, id_msg, autore, testo, is_user, ordine, quando_utc)
VALUES (@a, @id, @au, @t, @u, @o, @q);";
                    msg.Parameters.AddWithValue("@a", archivioId);
                    msg.Parameters.AddWithValue("@id", m.Id ?? "");
                    msg.Parameters.AddWithValue("@au", m.Autore ?? "");
                    msg.Parameters.AddWithValue("@t", m.Testo ?? "");
                    msg.Parameters.AddWithValue("@u", m.IsUser ? 1 : 0);
                    msg.Parameters.AddWithValue("@o", ordine++);
                    msg.Parameters.AddWithValue("@q", ora);
                    msg.ExecuteNonQuery();
                }
            }
            tx.Commit();
            return archivioId;
        }
    }

    /// <summary>Sessioni archivio successive al backup (id maggiore o inizio dopo CreatoUtc).</summary>
    public static IReadOnlyList<SessioneArchivioDto> ElencaSuccessiveAlBackup(
        string percorsoSoluzione, long idArchivioBackup, DateTime creatoUtc)
    {
        var lista = new List<SessioneArchivioDto>();
        foreach (var s in Elenca(percorsoSoluzione))
        {
            if (s == null || s.Id <= 0)
                continue;
            if (idArchivioBackup > 0 && s.Id == idArchivioBackup)
                continue;
            if (idArchivioBackup > 0 && s.Id > idArchivioBackup)
            {
                lista.Add(s);
                continue;
            }
            if (creatoUtc != default && s.InizioUtc > creatoUtc)
                lista.Add(s);
        }
        return lista
            .OrderBy(s => s.InizioUtc)
            .ThenBy(s => s.Id)
            .ToList();
    }

    /// <summary>Scrive lo snapshot 1:1 (ZIP ↔ chat attiva) accanto allo ZIP.</summary>
    public static void ScriviMetaBackup(
        string pathZip,
        string percorsoSoluzione,
        IList<MessaggioChatDto>? messaggi,
        string? titolo = null,
        long idArchivio = 0)
    {
        try
        {
            var metaPath = pathZip + ".meta.json";
            var meta = new BackupChatMetaDto
            {
                CreatoUtc = DateTime.UtcNow.ToString("o"),
                Titolo = titolo ?? "",
                PercorsoSoluzione = Normalizza(percorsoSoluzione),
                IdArchivio = idArchivio,
                PathZip = pathZip ?? "",
                Messaggi = new List<BackupChatMessaggioDto>()
            };
            if (messaggi != null)
            {
                foreach (var m in messaggi)
                {
                    if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                        continue;
                    meta.Messaggi.Add(new BackupChatMessaggioDto
                    {
                        Id = m.Id ?? "",
                        Autore = m.Autore ?? "",
                        Testo = m.Testo ?? "",
                        IsUser = m.IsUser,
                        Tipo = m.Tipo ?? ""
                    });
                }
            }
            var json = JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(metaPath, json);
        }
        catch
        {
            // best effort
        }
    }

    public static BackupChatMetaDto? LeggiMetaBackup(string pathZip)
    {
        try
        {
            var metaPath = pathZip + ".meta.json";
            if (!File.Exists(metaPath))
                return null;
            return JsonSerializer.Deserialize<BackupChatMetaDto>(File.ReadAllText(metaPath));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Chat 1:1 collegata al ZIP (snapshot embedded; fallback legacy Sessioni).</summary>
    public static SessioneArchivioDto? LeggiChatDaBackup(string pathZip)
    {
        var meta = LeggiMetaBackup(pathZip);
        if (meta == null)
            return null;
        if (meta.Messaggi != null && meta.Messaggi.Count > 0)
        {
            DateTime.TryParse(meta.CreatoUtc, null,
                System.Globalization.DateTimeStyles.RoundtripKind, out var creato);
            var dto = new SessioneArchivioDto
            {
                Id = meta.IdArchivio,
                PercorsoSoluzione = meta.PercorsoSoluzione ?? "",
                Titolo = string.IsNullOrWhiteSpace(meta.Titolo) ? "(chat del backup)" : meta.Titolo,
                InizioUtc = creato == default ? DateTime.UtcNow : creato,
                FineUtc = creato == default ? (DateTime?)null : creato
            };
            foreach (var m in meta.Messaggi)
            {
                if (m == null)
                    continue;
                dto.Messaggi.Add(new MessaggioChatDto
                {
                    Id = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id,
                    Autore = m.Autore ?? "",
                    Testo = m.Testo ?? "",
                    IsUser = m.IsUser,
                    Tipo = m.Tipo ?? ""
                });
            }
            return dto;
        }
        if (meta.Sessioni != null && meta.Sessioni.Count > 0)
        {
            foreach (var s in meta.Sessioni)
            {
                if (s == null || s.Id <= 0)
                    continue;
                var full = CaricaCompleta(s.Id);
                if (full != null && full.Messaggi != null && full.Messaggi.Count > 0)
                    return full;
            }
        }
        return null;
    }

    private static SessioneArchivioDto LeggiTestata(SqliteDataReader r)
    {
        DateTime.TryParse(r.IsDBNull(3) ? "" : r.GetString(3), null,
            System.Globalization.DateTimeStyles.RoundtripKind, out var inizio);
        DateTime? fine = null;
        if (!r.IsDBNull(4))
        {
            DateTime.TryParse(r.GetString(4), null,
                System.Globalization.DateTimeStyles.RoundtripKind, out var f);
            if (f != default)
                fine = f;
        }
        return new SessioneArchivioDto
        {
            Id = r.GetInt64(0),
            PercorsoSoluzione = r.IsDBNull(1) ? "" : r.GetString(1),
            Titolo = r.IsDBNull(2) ? "" : r.GetString(2),
            InizioUtc = inizio == default ? DateTime.UtcNow : inizio,
            FineUtc = fine
        };
    }

    private static bool CoincideGiornoLocale(SessioneArchivioDto dto, DateTime giornoLocale)
    {
        var d = giornoLocale.Date;
        var inizio = dto.InizioUtc.ToLocalTime().Date;
        var fine = (dto.FineUtc ?? dto.InizioUtc).ToLocalTime().Date;
        return inizio <= d && fine >= d;
    }

    private static string Normalizza(string? percorso)
    {
        if (string.IsNullOrWhiteSpace(percorso))
            return "";
        try { return Path.GetFullPath(percorso!.Trim()); }
        catch { return percorso!.Trim(); }
    }
}
