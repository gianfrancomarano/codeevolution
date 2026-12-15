using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Pages;

public partial class CompilaSoluzioneWindow : Window
{
    private readonly SolutionInfo? _info;
    private CancellationTokenSource? _cts;
    private bool _inCorso;

    public CompilaSoluzioneWindow(SolutionInfo? info)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _info = info;
        Loaded += CompilaSoluzioneWindow_OnLoaded;
        Closing += CompilaSoluzioneWindow_OnClosing;
    }

    private void CompilaSoluzioneWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= CompilaSoluzioneWindow_OnLoaded;
        PreparaElenco();
    }

    private void CompilaSoluzioneWindow_OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_inCorso && _cts != null && !_cts.IsCancellationRequested)
            _cts.Cancel();
    }

    private void PreparaElenco()
    {
        TxtLog.Clear();
        if (string.IsNullOrWhiteSpace(SoluzioneCompilaHelper.TrovaMsBuild(_info?.SolutionPath ?? _info?.SolutionDirectory)))
        {
            if (!MsBuildPercorsoHelper.AssicuraMsBuildConDialog(this))
            {
                ImpostaStato("Serve il percorso di MSBuild (Visual Studio) per compilare.");
                AccodaLog("MSBuild non trovato. Installa Visual Studio con il carico di lavoro .NET desktop.");
                BtnCompilaAvvia.IsEnabled = false;
                return;
            }

            AccodaLog("MSBuild individuato automaticamente per la solution attiva.");
        }

        var lista = SoluzioneCompilaHelper.ElencaAvviabili(_info);
        LstEseguibili.ItemsSource = lista;
        if (lista.Count == 0)
        {
            ImpostaStato("Nessun progetto eseguibile o web nella solution.");
            AccodaLog("Nell’elenco compaiono solo applicazioni Desktop (WinExe/Exe) e Web, non le librerie.");
            BtnCompilaAvvia.IsEnabled = false;
            return;
        }

        var avvio = ProgettoAvvioStore.Carica();
        var idx = 0;
        if (!string.IsNullOrWhiteSpace(avvio))
        {
            for (var i = 0; i < lista.Count; i++)
            {
                if (string.Equals(lista[i].PercorsoProj, avvio, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
        }
        LstEseguibili.SelectedIndex = idx;
        BtnCompilaAvvia.IsEnabled = true;
        ImpostaStato(lista.Count == 1
            ? "Un solo progetto avviabile. Verifica l'ambiente di test, poi premi Compila e avvia test."
            : "Seleziona il progetto, verifica l'ambiente di test, poi premi Compila e avvia test.");
        AggiornaAbilitazioneAvvio();
    }

    private async void CompilaAvvia_OnClick(object sender, RoutedEventArgs e)
    {
        await EseguiCompilaEAvviaAsync().ConfigureAwait(true);
    }

    private async Task EseguiCompilaEAvviaAsync()
    {
        if (_inCorso)
            return;
        if (ChkAmbienteTest.IsChecked != true)
        {
            ImpostaStato("Avvio bloccato: verifica e conferma prima l'ambiente di test.");
            return;
        }
        var voce = LstEseguibili.SelectedItem as SoluzioneCompilaHelper.EseguibileVoce;
        if (voce == null || string.IsNullOrWhiteSpace(voce.PercorsoProj))
        {
            MessageBox.Show(this, "Seleziona un progetto dall’elenco.", "Compila ed esegui",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (string.IsNullOrWhiteSpace(SoluzioneCompilaHelper.TrovaMsBuild(voce.PercorsoProj)))
        {
            if (!MsBuildPercorsoHelper.AssicuraMsBuildConDialog(this))
                return;
        }

        ImpostaStato("Compilazione in corso…");
        AccodaLog("---");
        AccodaLog("Progetto: " + voce.Nome + " (" + voce.EtichettaTipo + ")");
        AccodaLog("File: " + voce.PercorsoProj);
        AccodaLog("Configurazione: Debug");
        AccodaLog("---");

        _cts = new CancellationTokenSource();
        _inCorso = true;
        BtnAnnulla.IsEnabled = true;
        ChkAmbienteTest.IsEnabled = false;
        BtnCompilaAvvia.IsEnabled = false;
        LstEseguibili.IsEnabled = false;
        try
        {
            var esito = await SoluzioneCompilaHelper.CompilaAsync(
                voce.PercorsoProj,
                riga => Dispatcher.BeginInvoke(new Action(() => AccodaLog(riga))),
                _cts.Token).ConfigureAwait(true);
            if (!esito.Ok)
            {
                ImpostaStato("Compilazione non riuscita.");
                AccodaLog("---");
                AccodaLog(esito.Messaggio);
                return;
            }

            ImpostaStato("Compilazione riuscita — avvio…");
            AccodaLog("---");
            AccodaLog(esito.Messaggio);
            var avvio = await SoluzioneCompilaHelper.AvviaProgettoAsync(
                voce,
                riga => Dispatcher.BeginInvoke(new Action(() => AccodaLog(riga))),
                _cts.Token).ConfigureAwait(true);
            if (avvio.Ok)
            {
                ImpostaStato(avvio.Messaggio);
                AccodaLog(avvio.Messaggio);
            }
            else
            {
                ImpostaStato("Avvio non riuscito.");
                AccodaLog(avvio.Messaggio);
                MessageBox.Show(this, avvio.Messaggio, "Compila ed esegui",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            ImpostaStato("Operazione annullata.");
            AccodaLog("---");
            AccodaLog("Hai interrotto l’operazione.");
        }
        catch (Exception ex)
        {
            ImpostaStato("Operazione non riuscita.");
            AccodaLog("---");
            AccodaLog(ex.Message);
        }
        finally
        {
            _inCorso = false;
            BtnAnnulla.IsEnabled = false;
            ChkAmbienteTest.IsEnabled = true;
            AggiornaAbilitazioneAvvio();
            LstEseguibili.IsEnabled = true;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void ImpostaStato(string testo)
    {
        TxtStato.Text = testo ?? "";
    }

    private void AccodaLog(string riga)
    {
        if (string.IsNullOrEmpty(riga))
            return;
        if (TxtLog.Text.Length > 0)
            TxtLog.AppendText(Environment.NewLine);
        TxtLog.AppendText(riga);
        TxtLog.CaretIndex = TxtLog.Text.Length;
        TxtLog.ScrollToEnd();
    }

    private void Annulla_OnClick(object sender, RoutedEventArgs e)
    {
        if (_cts != null && !_cts.IsCancellationRequested)
            _cts.Cancel();
    }

    private void Chiudi_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void LstEseguibili_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        AggiornaAbilitazioneAvvio();
    }

    /// <summary>Abilita l'avvio soltanto con un progetto scelto e la verifica esplicita dei dati di test.</summary>
    private void ChkAmbienteTest_OnChanged(object sender, RoutedEventArgs e)
    {
        AggiornaAbilitazioneAvvio();
    }

    /// <summary>Centralizza i requisiti minimi per avviare l'applicazione selezionata.</summary>
    private void AggiornaAbilitazioneAvvio()
    {
        BtnCompilaAvvia.IsEnabled = !_inCorso
                                    && LstEseguibili.SelectedItem != null
                                    && ChkAmbienteTest.IsChecked == true;
    }

    private async void LstEseguibili_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_inCorso || LstEseguibili.SelectedItem == null)
            return;
        await EseguiCompilaEAvviaAsync().ConfigureAwait(true);
    }
}
