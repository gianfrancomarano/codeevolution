using System;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>
/// Scorciatoie chat obsolete + migrazione una tantum verso .cmai/istruzioni.md.
/// Le regole utente si gestiscono solo in Impostazioni AI → Prompt soluzione.
/// </summary>
public static class RegoleUtenteChatStore
{
    public const string PrefissoRegola = "Regola:";
    public const string ComandoAnnulla = "Annulla regole";

    const string MessaggioRedirect =
        "Le regole utente si impostano in Impostazioni AI → Prompt soluzione. "
        + "Apri quella scheda, modifica il testo e premi Salva.";

    static readonly Regex RxComandoRegola = new Regex(
        @"^(?:aggiungi\s+una\s+regola|aggiungi\s+regola|dimmi\s+una\s+regola|dimmi\s+regola|regola)\s*:\s*(.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>Legge il residuo DB (solo migrazione).</summary>
    public static string CaricaDalDb()
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return "";
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT regole_utente_chat FROM impostazioni WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                if (o == null || o == DBNull.Value)
                    return "";
                return Convert.ToString(o)?.Trim() ?? "";
            }
        }
        catch
        {
            return "";
        }
    }

    static void AzzeraDb()
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return;
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    @"UPDATE impostazioni SET regole_utente_chat = '', aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>
    /// Una tantum: testo in regole_utente_chat → append in istruzioni.md, poi azzera DB.
    /// </summary>
    public static void MigraVersoIstruzioniSeNecessario(SolutionInfo? info)
    {
        if (info == null || string.IsNullOrWhiteSpace(info.SolutionDirectory))
            return;
        var daDb = CaricaDalDb();
        if (string.IsNullOrWhiteSpace(daDb))
            return;
        try
        {
            var esistenti = PromptUtenteStore.Carica(info);
            if (string.IsNullOrWhiteSpace(esistenti))
            {
                PromptUtenteStore.Salva(info, daDb);
            }
            else if (esistenti.IndexOf(daDb, StringComparison.OrdinalIgnoreCase) < 0)
            {
                PromptUtenteStore.Salva(info, esistenti.TrimEnd() + "\n\n" + daDb.Trim());
            }
            AzzeraDb();
        }
        catch
        {
            // ignore: riprova al prossimo avvio
        }
    }

    /// <summary>
    /// True se il messaggio è un vecchio comando regole: non salva, indica Impostazioni AI.
    /// </summary>
    public static bool ProvaGestisciMessaggio(string? testo, out string rispostaUi)
    {
        rispostaUi = "";
        if (string.IsNullOrWhiteSpace(testo))
            return false;
        var t = testo.Trim();
        if (string.Equals(t, ComandoAnnulla, StringComparison.OrdinalIgnoreCase)
            || string.Equals(t, "Annulla regole.", StringComparison.OrdinalIgnoreCase)
            || RxComandoRegola.IsMatch(t))
        {
            rispostaUi = MessaggioRedirect;
            return true;
        }
        return false;
    }
}
