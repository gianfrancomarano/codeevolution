using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AnalysisLayerAI.Patching;
using AnalysisLayerAI.Safety;
using AnalysisLayerAI.Text;

namespace CodeMasterAI.Helper;

/// <summary>
/// Autorizza, applica e verifica i blocchi @@@ confermati in chat, con copie per il ripristino.
/// </summary>
public static class ApplicazionePatchDaChat
{
    /// <summary>Risultato operazione applicazione patch.</summary>
    public sealed class Esito
    {
        /// <summary>True se patch applicata con successo.</summary>
        public bool Ok { get; set; }

        /// <summary>Messaggio formattato per la chat.</summary>
        public string MessaggioChat { get; set; } = "";

        /// <summary>ID transazione Git per eventuale ripristino.</summary>
        public string IdTransazione { get; set; } = "";

        /// <summary>Elenco file modificati.</summary>
        public List<string> FileModificati { get; } = new();
    }

    /// <summary>
    /// Trova l'ultimo messaggio assistente che contiene una proposta patch (@@@ FILE).
    /// Scorre dal più recente verso il passato; si ferma al primo messaggio utente.
    /// </summary>
    /// <param name="messaggi">Lista messaggi chat (più recente per ultimo).</param>
    /// <returns>Testo del messaggio con patch o null.</returns>
    public static string? TrovaUltimoTestoAiConPatch(IReadOnlyList<MessaggioChatDto>? messaggi)
    {
        if (messaggi == null || messaggi.Count == 0)
            return null;

        for (var i = messaggi.Count - 1; i >= 0; i--)
        {
            var m = messaggi[i];
            if (m == null)
                continue;

            if (m.IsUser)
                return null;

            if (SessioneModoChat.ContienePropostaPatch(m.Testo))
                return m.Testo;
        }

        return null;
    }

    /// <summary>
    /// Verifica profilo e struttura, applica la patch e annulla le regressioni di compilazione.
    /// </summary>
    /// <param name="testoAi">Testo risposta AI contenente blocchi @@@ FILE.</param>
    /// <param name="solution">Info soluzione aperta (directory, percorso .sln).</param>
    /// <param name="contesto">Contesto utente con stato e modalità.</param>
    /// <param name="ct">Token annullamento.</param>
    /// <returns>Esito con messaggio chat e dettagli transazione.</returns>
    public static async Task<Esito> ApplicaDaTestoAiAsync(
        string? testoAi,
        SolutionInfo? solution,
        ContestoUtenteHost contesto,
        CancellationToken ct = default)
    {
        var esito = new Esito();

        // Validazione input base
        if (string.IsNullOrWhiteSpace(testoAi))
        {
            esito.MessaggioChat = "Non ho trovato modifiche da salvare.";
            return esito;
        }

        if (solution == null || string.IsNullOrWhiteSpace(solution.SolutionDirectory))
        {
            esito.MessaggioChat = "Apri prima un progetto, poi conferma di nuovo.";
            return esito;
        }

        if (contesto == null || !contesto.PuoApplicareModifiche)
        {
            esito.MessaggioChat = contesto?.MessaggioSeNonPuoApplicare()
                                  ?? ModalitaLavoroPolicy.MessaggioServeStatoModifica();
            return esito;
        }

        if (!GitHelper.Disponibile())
        {
            esito.MessaggioChat = "Non applico modifiche perché Git non è disponibile. " +
                                  "Installa Git e riavvia CMAI per poter gestire i ripristini.";
            return esito;
        }

        // Parsing blocchi patch
        var blocchi = PatchFormat.Parse(testoAi);
        if (blocchi.Count == 0)
        {
            esito.MessaggioChat = "Nel messaggio precedente non ci sono modifiche da salvare.";
            return esito;
        }

        // Normalizzazione indentazione: SEARCH solo spazi→tab, REPLACE stile VS
        foreach (var b in blocchi)
        {
            if (b == null)
                continue;

            var hint = b.File;
            if (!string.IsNullOrWhiteSpace(b.Search))
                b.Search = CodeIndentatura.SoloSpaziInTab(b.Search);

            if (!string.IsNullOrWhiteSpace(b.Replace))
                b.Replace = CodeIndentatura.NormalizzaComeVisualStudio(b.Replace, hint);
        }

        var root = Path.GetFullPath(solution.SolutionDirectory);
        var applier = new PatchApplier(new SafetyPolicy { AutoRollbackOnVerifyFail = true });
        var controllo = new PatchApplyResult();
        var anteprima = applier.DryRun(root, blocchi, controllo);

        // Problemi rilevati in dry-run
        if (controllo.Problemi.Count > 0)
        {
            esito.MessaggioChat = "Non applico la modifica: il controllo preliminare ha rilevato problemi.\n- " +
                                  string.Join("\n- ", controllo.Problemi.Take(8));
            return esito;
        }

        // Blocco Manutenzione: solo correzioni su file esistenti
        if (contesto.Modalita == ModalitaLavoro.Manutenzione)
        {
            foreach (var voce in anteprima)
            {
                var motivo = VerificaPatchManutenzione.Controlla(voce.Key, voce.Value.Orig?.Text, voce.Value.Nuovo);
                if (motivo == null)
                    continue;

                esito.MessaggioChat = "Modifica bloccata in Manutenzione per " + NomeFileLeggibile(voce.Key) + ". " + motivo;
                return esito;
            }
        }

        // Checkpoint Git prima modifica
        var checkpointGit = GitCheckpointPrimaModifica.Crea(root, anteprima.Keys.ToList());
        if (!checkpointGit.Ok)
        {
            esito.MessaggioChat = "Non applico la modifica perché non sono riuscito a creare un punto di ripristino Git.\n" +
                                  checkpointGit.Messaggio;
            return esito;
        }

        // Cattura snapshot file originali per transazione ripristino
        var originaliTransazione = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach (var voce in anteprima)
        {
            if (voce.Value.Orig == null)
            {
                // Nuovo file
                if (File.Exists(voce.Key))
                {
                    esito.MessaggioChat = "Non applico la modifica: " + NomeFileLeggibile(voce.Key) +
                                          " è comparso dopo l'analisi. Ricarica il contesto e riprova.";
                    return esito;
                }

                originaliTransazione[voce.Key] = null;
                continue;
            }

            // File esistente: verifica non cambiato
            if (!File.Exists(voce.Key))
            {
                esito.MessaggioChat = "Non applico la modifica: " + NomeFileLeggibile(voce.Key) +
                                      " è stato spostato o eliminato dopo l'analisi.";
                return esito;
            }

            var snapshotAttuale = AnalysisLayerAI.Text.TextFile.Read(voce.Key);
            var stessoContenuto = string.Equals(snapshotAttuale.Text, voce.Value.Orig.Text, StringComparison.Ordinal)
                               && string.Equals(snapshotAttuale.NewLine, voce.Value.Orig.NewLine, StringComparison.Ordinal)
                               && snapshotAttuale.HadBom == voce.Value.Orig.HadBom
                               && snapshotAttuale.Encoding.CodePage == voce.Value.Orig.Encoding.CodePage;

            if (!stessoContenuto)
            {
                esito.MessaggioChat = "Non applico la modifica: " + NomeFileLeggibile(voce.Key) +
                                      " è cambiato dopo l'analisi. Ricarica il contesto e riproponi la correzione.";
                return esito;
            }

            originaliTransazione[voce.Key] = File.ReadAllBytes(voce.Key);
        }

        // Commit transazione Git
        var commitTransazione = checkpointGit.Commit ?? GitHelper.CommitCorrente(root) ?? "";
        if (originaliTransazione.Any(x => x.Value != null) && string.IsNullOrWhiteSpace(commitTransazione))
        {
            esito.MessaggioChat = "Non applico la modifica: Git non ha reso verificabile il punto iniziale.";
            return esito;
        }

        // Prepara transazione ripristino
        var modificatiAttesi = anteprima.ToDictionary(
            voce => voce.Key,
            voce => CodificaModificaAttesa(voce.Value.Orig, voce.Value.Nuovo),
            StringComparer.OrdinalIgnoreCase);

        if (!GitPatchTransactionStore.CreaPreparata(
                root,
                commitTransazione,
                originaliTransazione,
                modificatiAttesi,
                out var idTransazione,
                out var erroreTransazione))
        {
            esito.MessaggioChat = "Non applico la modifica perché non sono riuscito a preparare la transazione di ripristino.\n" +
                                  erroreTransazione;
            return esito;
        }

        // Applica patch con verifica build
        PatchApplyResult res;
        try
        {
            var solutionFile = RisolviSolutionFile(solution, root);
            var buildTargets = string.IsNullOrWhiteSpace(solutionFile)
                ? Array.Empty<string>()
                : new[] { solutionFile };

            res = await applier.ApplyAsync(
                    root,
                    blocchi,
                    buildTargets,
                    ct,
                    snapshotBeforeWrite: path => VerificaPreimmagineCorrente(path, originaliTransazione))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var erroreRecupero = "";
            if (!GitPatchTransactionStore.EliminaPreparata(root, idTransazione))
            {
                GitPatchTransactionStore.Completa(root, idTransazione, recuperoNecessario: true, out erroreRecupero);
                esito.IdTransazione = idTransazione;
            }

            esito.MessaggioChat = "Non sono riuscito a salvare le modifiche" +
                                 (string.IsNullOrWhiteSpace(ex.Message) ? "." : ": " + ex.Message.Trim()) +
                                 (string.IsNullOrWhiteSpace(esito.IdTransazione)
                                     ? ""
                                     : "\nHo conservato una transazione di ripristino per i file coinvolti.") +
                                 (string.IsNullOrWhiteSpace(erroreRecupero) ? "" : "\nDettaglio copia di sicurezza: " + erroreRecupero);
            return esito;
        }

        // Gestione risultato applicazione
        if (res.Applicata && res.FileModificati.Count > 0)
        {
            if (!GitPatchTransactionStore.Completa(root, idTransazione, recuperoNecessario: false, out var erroreCompleta))
            {
                var ripristinoTransazione = GitPatchTransactionStore.Ripristina(root, idTransazione);
                esito.MessaggioChat = "La modifica è stata scritta, ma non ho potuto completare il registro della transazione.\n" +
                                      erroreCompleta + "\n" + ripristinoTransazione.Messaggio;

                if (!ripristinoTransazione.Ok)
                    esito.IdTransazione = idTransazione;

                return esito;
            }

            esito.IdTransazione = idTransazione;

            // Registra nuovi file in Git
            var nuoviFile = anteprima.Where(kv => kv.Value.Orig == null).Select(kv => kv.Key).ToList();
            if (nuoviFile.Count > 0)
            {
                var registrazione = GitCheckpointPrimaModifica.RegistraNuoviFile(root, nuoviFile);
                if (!registrazione.Ok)
                {
                    var ripristino = GitPatchTransactionStore.Ripristina(root, idTransazione);
                    esito.MessaggioChat = "Git non ha registrato i nuovi file; ho tentato il ripristino della patch.\n" +
                                         registrazione.Messaggio + "\n" + ripristino.Messaggio;

                    if (!ripristino.Ok)
                        esito.IdTransazione = idTransazione;
                    else
                        esito.IdTransazione = "";

                    return esito;
                }

                checkpointGit = registrazione;
            }

            esito.Ok = true;
            var n = res.FileModificati.Count;
            var sb = new StringBuilder();

            sb.AppendLine(n == 1
                ? "Ho salvato la modifica in questo file:"
                : "Ho salvato le modifiche in questi file:");

            foreach (var f in res.FileModificati)
            {
                esito.FileModificati.Add(f);
                sb.AppendLine("• " + NomeFileLeggibile(f));
            }

            if (res.Build == null)
                sb.AppendLine("Non ho trovato un file di soluzione .sln o .slnx per verificare la compilazione.");
            else if (res.Build.Success)
                sb.AppendLine("Verifica completata: la compilazione non ha segnalato errori.");
            else
                sb.AppendLine("Le modifiche sono state salvate; la compilazione ha segnalato problemi già presenti o non correlati. Li controllo prima di un altro intervento.");

            sb.AppendLine(checkpointGit.Messaggio);
            sb.AppendLine("Prossimo passo: usa «Compila ed esegui» per provare il progetto interessato; " +
                          "per una web app seleziona il progetto Web e aprilo nel browser. Ripeti l'azione che hai corretto.");
            sb.AppendLine("Quando il test è superato, dimmelo per passare al prossimo errore. " +
                          "Se non funziona, usa «Ripristina questa correzione» qui sotto: " +
                          "CMAI controllerà che i file non siano cambiati dopo la patch.");
            sb.Append(n == 1
                ? "Fatto: la modifica è stata applicata."
                : "Fatto: tutte le modifiche sono state applicate.");

            esito.MessaggioChat = sb.ToString().Trim();
            return esito;
        }

        // Fallimento applicazione
        var sbErr = new StringBuilder();
        sbErr.AppendLine("Non ho potuto salvare le modifiche.");

        if (!GitPatchTransactionStore.EliminaPreparata(root, idTransazione))
        {
            GitPatchTransactionStore.Completa(root, idTransazione, recuperoNecessario: true, out _);
            esito.IdTransazione = idTransazione;
        }

        if (res.Problemi.Count > 0)
        {
            sbErr.AppendLine("Motivo:");
            foreach (var p in res.Problemi.Take(8))
                sbErr.AppendLine("• " + SemplificaProblema(p));
        }
        else if (!string.IsNullOrWhiteSpace(res.Riepilogo))
            sbErr.AppendLine(SemplificaProblema(res.Riepilogo));

        esito.MessaggioChat = sbErr.ToString().Trim();
        return esito;
    }

    /// <summary>
    /// Risolve il file .sln/.slnx dalla SolutionInfo o dalla root directory.
    /// </summary>
    private static string? RisolviSolutionFile(SolutionInfo? solution, string root)
    {
        if (!string.IsNullOrWhiteSpace(solution?.SolutionPath)
            && File.Exists(solution.SolutionPath)
            && (solution.SolutionPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
                || solution.SolutionPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)))
        {
            return solution.SolutionPath;
        }

        if (!Directory.Exists(root))
            return null;

        return Directory.EnumerateFiles(root, "*.sln", SearchOption.TopDirectoryOnly).FirstOrDefault()
            ?? Directory.EnumerateFiles(root, "*.slnx", SearchOption.TopDirectoryOnly).FirstOrDefault();
    }

    /// <summary>Calcola i byte attesi con le stesse regole di codifica di PatchApplier.</summary>
    internal static byte[] CodificaModificaAttesa(TextFile.Snapshot? originale, string testo)
    {
        if (originale == null)
        {
            var utf8 = new UTF8Encoding(true);
            return utf8.GetPreamble().Concat(utf8.GetBytes(testo)).ToArray();
        }

        var normalizzato = testo.Replace("\r\n", "\n").Replace('\r', '\n');
        if (originale.NewLine != "\n")
            normalizzato = normalizzato.Replace("\n", originale.NewLine);

        var bom = originale.HadBom ? originale.Encoding.GetPreamble() : Array.Empty<byte>();
        return bom.Concat(originale.Encoding.GetBytes(normalizzato)).ToArray();
    }

    /// <summary>Blocca la scrittura se un file differisce dalla copia catturata per la transazione.</summary>
    private static void VerificaPreimmagineCorrente(string path, IReadOnlyDictionary<string, byte[]?> originali)
    {
        if (!originali.TryGetValue(path, out var prima))
            throw new InvalidOperationException("Il file non era incluso nella transazione di ripristino.");

        if (prima == null)
        {
            if (File.Exists(path))
                throw new InvalidOperationException("Il file è comparso dopo la preparazione della correzione.");
            return;
        }

        if (!File.Exists(path)
            || !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(File.ReadAllBytes(path)),
                SHA256.HashData(prima)))
        {
            throw new InvalidOperationException("Il file è cambiato durante la preparazione della correzione.");
        }
    }

    /// <summary>Restituisce solo il nome file da un percorso completo.</summary>
    private static string NomeFileLeggibile(string full)
    {
        try
        {
            var nome = Path.GetFileName(full);
            return string.IsNullOrWhiteSpace(nome) ? full : nome;
        }
        catch
        {
            return full;
        }
    }

    /// <summary>Semplifica messaggi tecnici per l'utente finale.</summary>
    private static string SemplificaProblema(string? grezzo)
    {
        var p = (grezzo ?? "").Trim();
        if (p.Length == 0)
            return "Qualcosa non ha funzionato.";

        if (p.IndexOf("SEARCH", StringComparison.OrdinalIgnoreCase) >= 0
            || p.IndexOf("non trovato", StringComparison.OrdinalIgnoreCase) >= 0
            || p.IndexOf("0 occorrenze", StringComparison.OrdinalIgnoreCase) >= 0
            || p.IndexOf("più di una", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "Il testo da sostituire non corrisponde più al file (forse è già cambiato).";
        }

        if (p.IndexOf("fuori dalla solution", StringComparison.OrdinalIgnoreCase) >= 0
            || p.IndexOf("scrittura non consentita", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "Non posso modificare quel file.";
        }

        if (p.IndexOf("inesistente", StringComparison.OrdinalIgnoreCase) >= 0)
            return "Il file indicato non esiste.";

        if (p.StartsWith("Patch", StringComparison.OrdinalIgnoreCase))
            return "Le modifiche non sono state salvate.";

        // Tieni solo il nome file se inizia con path tecnico
        var duePunti = p.IndexOf(':');
        if (duePunti > 0 && duePunti < 80)
        {
            var sinistra = p.Substring(0, duePunti).Trim();
            try
            {
                var soloNome = Path.GetFileName(sinistra);
                if (!string.IsNullOrWhiteSpace(soloNome) && soloNome.IndexOf('.') >= 0)
                    return soloNome + ": " + p.Substring(duePunti + 1).Trim();
            }
            catch { /* lascia grezzo */ }
        }

        return p;
    }
}