using System;
using System.Collections.Generic;

namespace CodeMasterAI.Helper;

/// <summary>
/// Costruisce il documento HTML di una sessione archiviata
/// con lo stesso renderer della chat principale (<see cref="ChatTranscriptHtml"/>).
/// </summary>
public static class ChatArchivioHtml
{
    public static string DaSessione(SessioneArchivioDto? sessione)
    {
        if (sessione == null)
            return ChatTranscriptHtml.DocumentoVuoto();

        var scambi = new List<ChatTranscriptHtml.VoceScambioHtml>();
        string? domanda = null;
        string? idUser = null;
        var n = 0;

        foreach (var m in sessione.Messaggi ?? new List<MessaggioChatDto>())
        {
            if (m == null)
                continue;

            if (string.Equals(m.Tipo, "backup", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(idUser))
                {
                    scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
                    {
                        IdUser = idUser!,
                        TestoUser = domanda ?? "",
                        TestoAi = "",
                        AiFormattato = false
                    });
                    idUser = null;
                    domanda = null;
                }

                scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
                {
                    IdUser = string.IsNullOrWhiteSpace(m.Id) ? "arch-bk-" + (++n) : m.Id,
                    NotaBackupEseguito = string.IsNullOrWhiteSpace(m.Testo)
                        ? "Backup eseguito"
                        : m.Testo
                });
                continue;
            }

            if (m.IsUser)
            {
                if (!string.IsNullOrWhiteSpace(idUser))
                {
                    scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
                    {
                        IdUser = idUser!,
                        TestoUser = domanda ?? "",
                        TestoAi = "",
                        AiFormattato = false
                    });
                }

                idUser = string.IsNullOrWhiteSpace(m.Id) ? "arch-" + (++n) : m.Id;
                domanda = m.Testo ?? "";
                continue;
            }

            if (string.IsNullOrWhiteSpace(idUser))
            {
                idUser = "arch-" + (++n);
                domanda = "";
            }

            var testoAi = m.Testo ?? "";
            scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
            {
                IdUser = idUser!,
                TestoUser = domanda ?? "",
                TestoAi = testoAi,
                AiFormattato = !string.IsNullOrWhiteSpace(testoAi)
            });
            idUser = null;
            domanda = null;
        }

        if (!string.IsNullOrWhiteSpace(idUser))
        {
            scambi.Add(new ChatTranscriptHtml.VoceScambioHtml
            {
                IdUser = idUser!,
                TestoUser = domanda ?? "",
                TestoAi = "",
                AiFormattato = false
            });
        }

        return ChatTranscriptHtml.DocumentoConversazione(scambi);
    }
}
