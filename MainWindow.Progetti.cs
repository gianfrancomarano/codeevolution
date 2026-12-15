using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using CodeMasterAI.Helper;
using CodeMasterAI.Pages;

namespace CodeMasterAI;

/// <summary>Gestisce i comandi di progetto riservati al profilo Sviluppo.</summary>
public partial class MainWindow
{
    private bool _creazioneProgettoInCorso;

    /// <summary>Verifica che il profilo Sviluppo sia selezionato e abilitato.</summary>
    private bool PuoUsareComandiProgetto()
        => !AvvioSessioneHost.AppBloccataSenzaLicenza && _contestoUtente.ModalitaScelta
            && ModalitaLavoroPolicy.PuoCreare(_contestoUtente.Modalita);

    /// <summary>Apre la finestra di creazione e mostra l’esito del comando di menu.</summary>
    private async void AggiungiProgetto_OnClick(object sender, RoutedEventArgs e)
    {
        var esito = await CreaProgettoConConfermaAsync(libreria: false, nomeIniziale: "", dallaChat: false);
        ImpostaStatus(esito, busy: false);
    }

    /// <summary>Riconosce il comando chat per creare una libreria senza contattare il modello.</summary>
    private static bool ProvaComandoLibreria(string testo, out string nome)
    {
        var match = Regex.Match(testo, @"^(?:/libreria|(?:crea|aggiungi)\s+(?:una\s+)?libreria(?:\s+di\s+classi)?)(?:\s+([\p{L}\p{Nd}_.-]+))?[.!]?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        nome = match.Groups[1].Value.TrimEnd('.');
        return match.Success;
    }

    /// <summary>Conferma la creazione, aggiorna i dati della soluzione e seleziona il nuovo nodo.</summary>
    private async Task<string> CreaProgettoConConfermaAsync(bool libreria, string nomeIniziale, bool dallaChat)
    {
        if (!PuoUsareComandiProgetto() || !_contestoUtente.PuoApplicareModifiche)
            return "Per creare progetti serve il profilo Sviluppo con stato Modifica.";
        if (_creazioneProgettoInCorso || _busyAttivo || _invioInCorso && !dallaChat)
            return "Attendi la fine dell’operazione corrente.";
        if (_messaggiPersistiti.Any(m => m.Tipo is "patch_transazione" or "patch_transazione_recupero"))
            return "Conferma il test o ripristina la correzione in sospeso prima di creare un progetto.";
        var soluzione = _solutionInfo;
        if (soluzione == null || !CreazioneProgettoCli.ESoluzione(soluzione.SolutionPath))
            return "Apri una soluzione .sln o .slnx prima di aggiungere un progetto.";

        _creazioneProgettoInCorso = true;
        try
        {
            var riferimenti = CreazioneProgettoCli.LeggiRiferimenti(soluzione.ProjectPaths);
            if (riferimenti.Count == 0)
                return "La soluzione non contiene un progetto .NET SDK con un framework compatibile.";

            var nodo = NodoTreeCorrente();
            var percorsoSelezionato = nodo?.Kind == ExplorerNodeKind.Project ? nodo.FullPath : null;
            if (percorsoSelezionato == null && !string.IsNullOrWhiteSpace(nodo?.ProjectDirectory))
                percorsoSelezionato = riferimenti.FirstOrDefault(r =>
                    string.Equals(Path.GetDirectoryName(r.Percorso), nodo.ProjectDirectory, StringComparison.OrdinalIgnoreCase))?.Percorso;
            var dialogo = new NuovoProgettoWindow(riferimenti, percorsoSelezionato, libreria, nomeIniziale) { Owner = this };
            if (dialogo.ShowDialog() != true)
                return "Creazione annullata.";
            var titolo = "Creo " + dialogo.Nome + "…";
            ImpostaStatus(titolo, busy: true, allowCancel: false);
            var progetto = await CreazioneProgettoCli.CreaAsync(soluzione.SolutionPath, dialogo.Riferimento, dialogo.Tipo, dialogo.Nome);
            var esito = "Progetto " + dialogo.Nome + " aggiunto alla soluzione.";
            AggiungiLogServizio(esito + " " + progetto);
            if (ReferenceEquals(_solutionInfo, soluzione))
            {
                HostWorkspaceSession.Invalida();
                SolutionRoslynIndex.InvalidaCache();
                ContestoSolutionSessione.Invalida();
                ExplorerContestoCache.Chiudi();
                AggiornaSoluzioneTree();
                EspandiESelezionaInTree(progetto);
                AggiornaSystemPromptBootstrap();
            }
            return esito;
        }
        catch (Exception ex)
        {
            var errore = "Creazione progetto: " + ex.Message;
            AggiungiLogServizio(errore);
            if (!dallaChat)
                MessageBox.Show(this, errore, "Aggiungi progetto", MessageBoxButton.OK, MessageBoxImage.Warning);
            return errore;
        }
        finally
        {
            _creazioneProgettoInCorso = false;
            if (_busyAttivo)
                ImpostaStatus(StatoFooterUtente.Pronto, busy: false);
        }
    }
}
