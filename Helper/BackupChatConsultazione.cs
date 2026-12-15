using System;
using System.Collections.Generic;
using System.IO;

namespace CodeMasterAI.Helper;

/// <summary>Carica la chat del backup e le sessioni successive (per Consulta Chat in Ripristina).</summary>
public static class BackupChatConsultazione
{
    public sealed class Esito
    {
        public SessioneArchivioDto ChatBackup { get; set; } = new SessioneArchivioDto();
        public List<SessioneArchivioDto> Successive { get; set; } = new List<SessioneArchivioDto>();
        public DateTime CreatoUtc { get; set; }
        public long IdArchivio { get; set; }
    }

    public static Esito? Carica(
        string pathZip,
        string? percorsoSoluzione,
        IReadOnlyList<MessaggioChatDto>? messaggiChatAttiva = null)
    {
        if (string.IsNullOrWhiteSpace(pathZip) || !File.Exists(pathZip))
            return null;
        var chat = ChatSessioneArchivioStore.LeggiChatDaBackup(pathZip);
        if (chat == null)
            return null;
        var meta = ChatSessioneArchivioStore.LeggiMetaBackup(pathZip);
        DateTime creato = chat.InizioUtc;
        long idArchivio = chat.Id;
        if (meta != null)
        {
            if (meta.IdArchivio > 0)
                idArchivio = meta.IdArchivio;
            if (DateTime.TryParse(meta.CreatoUtc, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var c)
                && c != default)
                creato = c;
        }

        var percorso = !string.IsNullOrWhiteSpace(percorsoSoluzione)
            ? percorsoSoluzione!
            : (meta?.PercorsoSoluzione ?? chat.PercorsoSoluzione);
        var successive = new List<SessioneArchivioDto>();
        foreach (var s in ChatSessioneArchivioStore.ElencaSuccessiveAlBackup(percorso, idArchivio, creato))
        {
            if (s == null || s.Id <= 0)
                continue;
            var full = ChatSessioneArchivioStore.CaricaCompleta(s.Id) ?? s;
            if (full.Messaggi == null || full.Messaggi.Count == 0)
                continue;
            successive.Add(full);
        }

        // Chat attiva corrente (persistente in DB): se ha messaggi oltre lo snapshot, è «dopo il backup».
        if (messaggiChatAttiva != null && messaggiChatAttiva.Count > 0
            && HaMessaggiOltreSnapshot(messaggiChatAttiva, chat.Messaggi))
        {
            var attiva = new SessioneArchivioDto
            {
                Id = 0,
                PercorsoSoluzione = percorso,
                Titolo = "(chat attiva corrente)",
                InizioUtc = creato,
                FineUtc = null,
                Messaggi = new List<MessaggioChatDto>()
            };
            foreach (var m in messaggiChatAttiva)
            {
                if (m != null)
                    attiva.Messaggi.Add(m);
            }
            successive.Add(attiva);
        }

        return new Esito
        {
            ChatBackup = chat,
            Successive = successive,
            CreatoUtc = creato,
            IdArchivio = idArchivio
        };
    }

    private static bool HaMessaggiOltreSnapshot(
        IReadOnlyList<MessaggioChatDto> attiva,
        IList<MessaggioChatDto>? snapshot)
    {
        if (attiva == null || attiva.Count == 0)
            return false;
        if (snapshot == null || snapshot.Count == 0)
            return true;
        if (attiva.Count != snapshot.Count)
            return true;
        for (var i = 0; i < attiva.Count; i++)
        {
            var a = attiva[i];
            var s = snapshot[i];
            if (a == null && s == null)
                continue;
            if (a == null || s == null)
                return true;
            if (!string.Equals(a.Id, s.Id, StringComparison.Ordinal)
                || !string.Equals(a.Testo, s.Testo, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>Unisce backup + successive in un’unica sessione per LetturaChatWindow.</summary>
    public static SessioneArchivioDto UnisciPerLettura(Esito esito)
    {
        var unito = new SessioneArchivioDto
        {
            Id = esito.IdArchivio,
            PercorsoSoluzione = esito.ChatBackup.PercorsoSoluzione ?? "",
            Titolo = esito.ChatBackup.Titolo ?? "(chat del backup)",
            InizioUtc = esito.ChatBackup.InizioUtc,
            FineUtc = esito.ChatBackup.FineUtc
        };
        foreach (var m in esito.ChatBackup.Messaggi ?? new List<MessaggioChatDto>())
        {
            if (m != null)
                unito.Messaggi.Add(m);
        }

        if (esito.Successive == null || esito.Successive.Count == 0)
            return unito;

        unito.Messaggi.Add(new MessaggioChatDto
        {
            Id = "sep-dopo-backup",
            Autore = "Sistema",
            IsUser = false,
            Tipo = "backup",
            Testo = "Dopo questo backup — chat successive (andrebbero perse col ripristino)"
        });
        foreach (var s in esito.Successive)
        {
            if (s == null)
                continue;
            var titolo = string.IsNullOrWhiteSpace(s.Titolo) ? "(senza titolo)" : s.Titolo.Trim();
            var etichetta = s.Id > 0
                ? "Chat successiva n. " + s.Id + " · " + titolo + " · " + s.InizioLocale
                : "Chat attiva corrente · " + titolo;
            unito.Messaggi.Add(new MessaggioChatDto
            {
                Id = "sep-arch-" + (s.Id > 0 ? s.Id.ToString() : "attiva"),
                Autore = "Sistema",
                IsUser = false,
                Tipo = "backup",
                Testo = etichetta
            });
            foreach (var m in s.Messaggi ?? new List<MessaggioChatDto>())
            {
                if (m != null)
                    unito.Messaggi.Add(m);
            }
        }
        return unito;
    }
}
