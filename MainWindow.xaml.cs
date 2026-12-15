using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CheckUpdate;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using CodeMasterAI.Pages;
using AgentAiHelper;
using AgentAiHelper.Models;
using AgentAiHelper.Services;
using AgentAiHelper.Wpf;
using CustomWPFControls;
using SolutionInfo = CodeMasterAI.Helper.SolutionInfo;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace CodeMasterAI;

/// <summary>Finestra principale con i comandi del workspace, della chat e della licenza.</summary>
public partial class MainWindow : ThemedWindow, IChatTurnHost
{
    private enum AzioneConfermaChat
    {
        Nessuna,
        ConfermaModifiche,
        Continua,
        Riprova,
        TestSuperato
    }

    internal SolutionInfo? _solutionInfo;
    private LogWindow? _logWindow;
    internal GitIgnoreFilter? _gitIgnore;
    private readonly ObservableCollection<FileItem> _treeRoots = new ObservableCollection<FileItem>();
    internal readonly ObservableCollection<ChatCronologiaVoce> _cronologia = new ObservableCollection<ChatCronologiaVoce>();
    private readonly List<ComunicazioneConsultaAi> _storicoApi = new List<ComunicazioneConsultaAi>();
    /// <summary>Massimo numero di scambi domanda/risposta mantenuti come storico API (per non perdere il tema).</summary>
    private const int StoricoApiMax = 6;
    internal readonly List<MessaggioChatDto> _messaggiPersistiti = new List<MessaggioChatDto>();
    /// <summary>True se l'ultima risposta attende una conferma tramite il pulsante Conferma.</summary>
    private bool _richiestaUtenteInAttesa;
    private AzioneConfermaChat _azioneConfermaInAttesa;
    private CancellationTokenSource? _cts;
    private bool _cronologiaVisibile = false;
    private GridLength _cronologiaWidth = new GridLength(240);
    private bool _treeVisibile = true;
    private GridLength _treeWidth = new GridLength(300);
    private const string TreePathFormat = "CodeMasterAI.TreePath";
    private const string TreePathListFormat = "CodeMasterAI.TreePathList";
    private readonly DialogoChatScope _dialogoScope = new DialogoChatScope();
    private readonly ChatAllegatiStore _allegati = new ChatAllegatiStore();
    /// <summary>Modalità, stato comunicazione e gate scrittura (non spargere in Chat/Tree).</summary>
    internal readonly ContestoUtenteHost _contestoUtente = new ContestoUtenteHost();
    private bool _defaultStatoUtenteApplicato;
    private CancellationTokenSource? _ctsManuale;
    private bool _manualeInCorso;
    private bool _avvisoTrialScaduta;
    private readonly ObservableCollection<string> _logServizio = new ObservableCollection<string>();
    private bool _busyAttivo;
    internal bool _chatWebViewPronto;
    private string? _htmlChatPending;
    /// <summary>Ultimo documento HTML navigato in chat (stesso oggetto per export/stampa).</summary>
    private string? _htmlChatCorrente;
    private bool _chatNavigazioneInCorso;
    private string? _htmlChatInCoda;
    private bool _streamUiInCoda;
    private string? _streamTestoPendente;
    /// <summary>Testo già mostrato nel turno (round tool precedenti): lo stream nuovo si appende, non cancella.</summary>
    private string _streamPrefissoTurno = "";
    /// <summary>Delta incrementali AgentFacade accumulati tra un FissaPrefisso e il successivo.</summary>
    private string _streamAgenteAccumulo = "";
    /// <summary>Nasconde le fasi temporanee dopo che la risposta dell'assistente è visibile.</summary>
    private bool _fasiPreparazioneNascoste;
    /// <summary>Righe attività utente mostrate in chat in questo turno (tetto anti-flood).</summary>
    private int _noteAttivitaTurno;
    /// <summary>File «Leggo …» accumulati in un solo elenco in chat.</summary>
    private readonly List<string> _leggoBatchChat = new List<string>();
    /// <summary>True se il blocco «### Leggo» è già in stream e va solo aggiornato.</summary>
    private bool _leggoBatchLiveAperto;
    /// <summary>Chiavi note già emesse in chat nel turno (anti-duplicato).</summary>
    private readonly HashSet<string> _noteChatEmesso = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    /// <summary>Diario pratico del turno (Professionale): inventario/file/tool interi, senza stati interni.</summary>
    private readonly System.Text.StringBuilder _diarioElaborazione = new System.Text.StringBuilder();
    /// <summary>Chip Moduli (allegati VS-like) per id scambio utente.</summary>
    internal readonly Dictionary<string, List<string>> _allegatiModuliPerScambio =
        new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    private int _streamLenApplicato;
    /// <summary>Testo già accodato in pagina (per calcolare delta senza riscrivere).</summary>
    private string _streamTestoGiaInUi = "";
    private DateTime _ultimoFlushStreamUtc = DateTime.MinValue;
    private DateTime _ultimoStatusStreamUtc = DateTime.MinValue;
    private DateTime _ultimoScrollStreamUtc = DateTime.MinValue;
    private DateTime _ultimoScrollLogUtc = DateTime.MinValue;
    /// <summary>Corpo ultima riga log (senza data/ora) per evitare ripetizioni consecutive.</summary>
    private string _ultimaRigaLogCorpo = "";
    private int _ultimoCaratteriLogStatus = -1;
    private Stopwatch? _swInvio;
    private string? _scrollDopoNavigateId;
    private bool _primoTokenUiSegnalato;
    private DispatcherTimer? _timerAttesa;
    private DispatcherTimer? _timerBackupAlert;
    private bool _backupAlertLampeggioAlto;
    private string _etichettaBusy = "";
    private bool _invioInCorso;
    /// <summary>True mentre si inserisce una Domanda Guida (evita popup suggerimenti che spostano il focus).</summary>
    /// <summary>PC senza internet: chat AI disabilitata, header Offline sola lettura.</summary>
    private bool _offlineSolaLettura;
    private DispatcherTimer? _timerConnettivita;
    private bool _backupWorkspaceInCorso;
    /// <summary>ZIP creato dal pulsante Backup in questa sessione chat; eliminato a modifica sorgenti.</summary>
    private string? _pathBackupChatCorrente;
    /// <summary>True dopo un Backup manuale riuscito in questa chat (legacy gate editor).</summary>
    private bool _backupFattoPerChatCorrente;
    /// <summary>Timeline + elaborazioni progetto persistenti per la chat corrente.</summary>
    private readonly ElaborazioneSessione _elaborazione = new ElaborazioneSessione();
    /// <summary>Progresso unica barra: fatto/totale per canale (fs+ai) + step enumerati, tutto monotòno durante la risposta.</summary>
    private int _fattoFs;
    private int _totaleFs;
    private int _fattoAi;
    private int _totaleAi;
    /// <summary>Avanzamento complessivo monotono della richiesta, esclusa l'attesa AI.</summary>
    private double _pctBusy;
    private string _ultimaFaseProgressione = "";
    private string _faseBusy = "";
    private bool _placeholderInCorsoChatFatto;
    private bool _dotBusyAlto = true;
    private List<string> _filePrioritariProssimoInvio = new List<string>();

    /// <summary>Sorgenti rifiutati con «No, basta così»: restano fuori dalla conferma nei giri di chiusura.</summary>
    private List<string> _fileScartatiProssimoInvio = new List<string>();
    private readonly TreeEsclusiStore _treeEsclusi = new TreeEsclusiStore();

    /// <summary>File suggeriti per il contesto di ogni scambio, mostrati come elenco sotto la risposta.</summary>
    private readonly Dictionary<string, List<string>> _elencoFileContesto =
        new Dictionary<string, List<string>>(StringComparer.Ordinal);

    /// <summary>HTML conferma focus (legacy, vuoto durante rifacimento agente).</summary>
    internal readonly Dictionary<string, string> _focusConfermaPerScambio =
        new Dictionary<string, string>(StringComparer.Ordinal);

    // --- Helper per separazione responsabilità ---
    private ChatNavigazione? _chatNavigazione;
    private ChatCronologiaManager? _chatCronologiaManager;
    private ChatHtmlRenderer? _chatHtmlRenderer;
    private TreeManager? _treeManager;

    public MainWindow()
    {
        InitializeComponent();
        // Non assegnare Icon=null: azzera il logo ThemedWindow (PART_Logo) e la taskbar.
        IconHelper.AssicuraIconaFinestra(this);
        if (Icon != null)
            LogoSource = Icon;
        TreeSoluzione.ItemsSource = _treeRoots;
        ListaCronologia.ItemsSource = _cronologia;
        CaricaLogServizioPersistito();
        Loaded += MainWindow_OnLoaded;
        Activated += (_, __) => AggiornaModalitaConnettivita(invalidaCache: true);
        _timerConnettivita = new DispatcherTimer { Interval = TimeSpan.FromSeconds(50) };
        _timerConnettivita.Tick += (_, __) => AggiornaModalitaConnettivita(invalidaCache: false);
        _timerConnettivita.Start();
    }

    private void VediLog_OnClick(object sender, RoutedEventArgs e)
    {
        if (_logWindow != null)
        {
            if (_logWindow.WindowState == WindowState.Minimized)
                _logWindow.WindowState = WindowState.Normal;
            _logWindow.Activate();
            _logWindow.ScrollInFondo();
            return;
        }
        _logWindow = new LogWindow(_logServizio, PulisciLogServizio) { Owner = this };
        _logWindow.Closed += (_, __) => _logWindow = null;
        _logWindow.Show();
    }

    private DispatcherTimer? _timerWatchdogAnnulla;

    private void AnnullaOperazione_OnClick(object sender, RoutedEventArgs e)
    {
        // L'annullamento viene mantenuto attivo fino alla chiusura effettiva del turno.
        try { _ctsManuale?.Cancel(); } catch { /* ignore */ }
        try { _cts?.Cancel(); } catch { /* ignore */ }
        AggiungiLogServizio("Operazione: annullo richiesto dall'utente");
        ImpostaStatus(StatoFooterUtente.Annullato, busy: false);
        // Se HTTP/agente non reagisce subito, spegne comunque busy dopo ~2 s.
        AvviaWatchdogAnnulla();
    }

    private void AvviaWatchdogAnnulla()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(AvviaWatchdogAnnulla));
            return;
        }
        _timerWatchdogAnnulla?.Stop();
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timerWatchdogAnnulla = t;
        t.Tick += (_, __) =>
        {
            t.Stop();
            if (_timerWatchdogAnnulla == t)
                _timerWatchdogAnnulla = null;
            if (_busyAttivo || _invioInCorso)
            {
                ImpostaStatus(StatoFooterUtente.Annullato, busy: false);
                _invioInCorso = false;
                ImpostaBottoniInvioAbilitati(
                    !_offlineSolaLettura
                    && !AvvioSessioneHost.AppBloccataSenzaLicenza
                    && PreferenzeHostStore.ELivelloScelto());
            }
        };
        t.Start();
    }

    /// <summary>Chiamato da App prima di Show: SoftStore è già concluso nello splash.</summary>
    public void ApplicaEsitoAvvioAllApertura(Exception? errore)
    {
        _avvisoTrialScaduta = false;
        AggiornaUiLicenzaTrial();
        AggiornaModalitaConnettivita(invalidaCache: true);
        if (errore != null)
        {
            ImpostaStatus("Avvio SoftStore: " + (errore.Message ?? ""), busy: false);
            AggiungiLogServizio("Avvio SoftStore fallito: " + (errore.Message ?? ""));
            return;
        }
        if (AvvioSessioneHost.Modalita == ModalitaLicenzaHost.TrialScaduta)
        {
            _avvisoTrialScaduta = true;
            ImpostaStatus(AvvioSessioneHost.MessaggioStato, busy: false);
            AggiungiLogServizio("Sessione: prova terminata — " + AvvioSessioneHost.MessaggioStato);
            return;
        }
        if (AvvioSessioneHost.ModalitaSviluppo)
        {
            // DEBUG: licenza non valutata; niente riga nel Registro (confonde e ripete a ogni avvio).
            if (SessioneAiRuntime.Config == null)
            {
                ImpostaStatus(
                    "Pronto. Configura AI (Provider, URL, modello, chiave) per analizzare.",
                    busy: false);
                AggiungiLogServizio(
                    "AI non pronta: " + (SessioneAiRuntime.MessaggioErrore ?? "manca configurazione"),
                    aggiornaBarraChat: false);
            }
            else
                ImpostaStatus("Pronto.", busy: false);
        }
        else if (!string.IsNullOrWhiteSpace(AvvioSessioneHost.MessaggioStato))
        {
            ImpostaStatus(AvvioSessioneHost.MessaggioStato, busy: false);
            AggiungiLogServizio("Sessione OK — " + AvvioSessioneHost.MessaggioStato);
        }
        else
        {
            ImpostaStatus("Pronto.", busy: false);
            AggiungiLogServizio("Sessione SoftStore completata · Pronto");
        }
        // AssicuraSceltaRuolo: solo dopo Show + chiusura splash (MostraAvvisiPostAvvio).
    }

    /// <summary>Con una solution prepara produzione e modalità; senza solution la finestra resta aperta.</summary>
    private void AssicuraSceltaRuoloAllAvvio()
    {
        if (_solutionInfo == null || !SolutionDatabase.IsBound)
        {
            ImpostaSoluzioneSelezionata(null);
            ImpostaStatus(StatoFooterUtente.Pronto, busy: false);
            ImpostaBottoniInvioAbilitati(!_offlineSolaLettura && !AvvioSessioneHost.AppBloccataSenzaLicenza);
            AggiornaVisibilitaEsporta();
            return;
        }

        if (!ProduzionePercorsoValido() || !PreferenzeHostStore.EModalitaLavoroScelta())
        {
            if (!ProvaGateProduzioneERuolo(obbligatorio: true))
            {
                ImpostaStatus("Indica Cartella di Produzione e modalità per iniziare.", busy: false);
                ImpostaBottoniInvioAbilitati(false);
                AggiornaVisibilitaEsporta();
            }
            // Apertura avviata in async: lo stato chat lo aggiorna ApriProduzione a fine sync.
            return;
        }

        // Carica già clampa e riscrive se la modalità salvata supera il tetto licenza.
        var modalita = PreferenzeHostStore.CaricaModalitaLavoro();
        if (!_defaultStatoUtenteApplicato)
        {
            _contestoUtente.ImpostaDefaultDopoSceltaModalita();
            _defaultStatoUtenteApplicato = true;
        }
        else
        {
            _contestoUtente.ClampStatoAllaModalita();
        }
        ImpostaStatus(StatoFooterUtente.Pronto, busy: false);
        ImpostaBottoniInvioAbilitati(!_offlineSolaLettura && !AvvioSessioneHost.AppBloccataSenzaLicenza);
        AggiungiLogServizio("Modalità: " + ModalitaLavoroPolicy.Etichetta(modalita)
                            + " · Licenza: " + HostLivelloOperativo.EtichettaTettoBreve());
        AggiornaVisibilitaEsporta();
    }

    private static bool ProduzionePercorsoValido()
    {
        var p = PreferenzeHostStore.CaricaProduzionePercorso();
        return !string.IsNullOrWhiteSpace(p) && (Directory.Exists(p) || File.Exists(p));
    }

    /// <summary>Finestra Produzione + modalità. True se confermata.</summary>
    private bool MostraProduzioneERuolo(
        bool obbligatorio,
        string? percorsoIniziale,
        out string percorsoProduzione,
        out bool eCartella,
        out ModalitaLavoro modalita)
    {
        percorsoProduzione = "";
        eCartella = false;
        modalita = ModalitaLavoro.Analisi;
        var dlg = new SceltaRuoloWindow(obbligatorio, percorsoIniziale)
        {
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        if (dlg.ShowDialog() != true)
            return false;
        percorsoProduzione = dlg.PercorsoProduzione;
        eCartella = dlg.ECartella;
        modalita = dlg.ModalitaScelta;
        return !string.IsNullOrWhiteSpace(percorsoProduzione);
    }

    /// <summary>Gate obbligatorio o cambio solution: dialog → sync/apertura.</summary>
    private bool ProvaGateProduzioneERuolo(bool obbligatorio, string? percorsoIniziale = null)
    {
        if (!MostraProduzioneERuolo(obbligatorio, percorsoIniziale, out var path, out var eCartella, out var modalita))
            return false;
        _ = ApriProduzioneConAreaLavoroSeServeAsync(path, eCartella, modalita);
        return true;
    }

    /// <summary>Associa .cmai della solution; applica modalità già scelta o apre il dialog se manca.</summary>
    private bool AssicuraDbEModalitaSolution(string solutionDirectory, ModalitaLavoro? modalitaGiaScelta = null)
    {
        SolutionDatabase.Bind(solutionDirectory);
        SolutionManualStore.EnsureCmaiDir(new SolutionInfo { SolutionDirectory = solutionDirectory });
        if (modalitaGiaScelta.HasValue)
        {
            PreferenzeHostStore.SalvaModalitaLavoro(modalitaGiaScelta.Value);
            _contestoUtente.ImpostaDefaultDopoSceltaModalita();
            _defaultStatoUtenteApplicato = true;
            return true;
        }
        if (PreferenzeHostStore.EModalitaLavoroScelta())
            return true;

        var prod = PreferenzeHostStore.CaricaProduzionePercorso();
        if (!MostraProduzioneERuolo(obbligatorio: true, prod, out var path, out var eCartella, out var modalita))
            return false;
        PreferenzeHostStore.SalvaModalitaLavoro(modalita);
        _contestoUtente.ImpostaDefaultDopoSceltaModalita();
        _defaultStatoUtenteApplicato = true;
        // Path produzione eventualmente cambiato nel dialog: riparte apertura completa.
        if (!string.IsNullOrWhiteSpace(path)
            && !string.Equals(CopiaLavoroSync.CartellaProduzioneDaPath(path),
                CopiaLavoroSync.CartellaProduzioneDaPath(solutionDirectory),
                StringComparison.OrdinalIgnoreCase))
        {
            _ = ApriProduzioneConAreaLavoroSeServeAsync(path, eCartella, modalita);
        }
        return PreferenzeHostStore.EModalitaLavoroScelta();
    }

    /// <summary>
    /// Solo stato internet Windows + header. Nessun ping al servizio AI (quello è «Connetti» in Impostazioni).
    /// </summary>
    private void AggiornaModalitaConnettivita(bool invalidaCache)
    {
        // Evita conflitti DB/UI mentre è aperta Impostazioni AI o altra modale.
        if (OwnedWindows != null && OwnedWindows.Count > 0)
            return;
        if (invalidaCache)
            ServizioConnettivitaConsultaAi.InvalidaCache();
        var online = ServizioConnettivitaConsultaAi.IsInternetDisponibile();
        var eraOffline = _offlineSolaLettura;
        _offlineSolaLettura = !online;
        AggiornaIntestazioneServizioAi();
        if (!_invioInCorso && (eraOffline != _offlineSolaLettura || invalidaCache))
            ImpostaBottoniInvioAbilitati(!_offlineSolaLettura && !AvvioSessioneHost.AppBloccataSenzaLicenza);
        if (_offlineSolaLettura && !eraOffline)
            ImpostaStatus("Offline: sola lettura. Serve internet per usare l'assistente AI.", busy: false);
        else if (!_offlineSolaLettura && eraOffline)
        {
            // Dopo un buco di rete: ripreparare la config se era rimasta null.
            if (SessioneAiRuntime.Config == null)
            {
                SessioneAiRuntime.Invalida();
                try { SessioneAiRuntime.Prepara(); }
                catch { /* non bloccare */ }
            }
            ImpostaStatus("Di nuovo online. Puoi usare l'assistente AI.", busy: false);
        }
    }

    /// <summary>
    /// Header da config già in bootstrap. Nessuna lettura DB e nessun test HTTP del servizio.
    /// Verde = AI disponibile (PC online); arancione = offline / non disponibile.
    /// </summary>
    private void AggiornaIntestazioneServizioAi()
    {
        if (TxtHeaderOnline == null)
            return;

        // Stessi toni del semaforo modalità (leggibili sul guscio scuro Plus).
        var verde = System.Windows.Media.Color.FromRgb(0x27, 0xAE, 0x60);
        var arancione = System.Windows.Media.Color.FromRgb(0xD4, 0xA0, 0x17);

        if (_offlineSolaLettura)
        {
            TxtHeaderOnline.Text = "Offline : SOLO LETTURA";
            TxtHeaderOnline.ToolTip =
                "Nessuna connessione internet: puoi consultare soluzione e file, ma non inviare richieste AI.";
            TxtHeaderOnline.Foreground = new System.Windows.Media.SolidColorBrush(arancione);
            if (IcoHeaderOnline != null)
                IcoHeaderOnline.Foreground = new System.Windows.Media.SolidColorBrush(arancione);
            return;
        }

        TxtHeaderOnline.Foreground = new System.Windows.Media.SolidColorBrush(verde);
        if (IcoHeaderOnline != null)
            IcoHeaderOnline.Foreground = new System.Windows.Media.SolidColorBrush(verde);

        var cfg = ConsultaAiHostBootstrap.Settings.UserConfig;
        if (PreferenzeAiStore.ConfigHostAttiva(cfg))
        {
            var nome = NomeServizioAiHeader(cfg!.ProviderType);
            TxtHeaderOnline.Text = "OnLine : Servizio AI " + nome;
            TxtHeaderOnline.ToolTip = "Servizio AI disponibile. Configurazione Impostazioni AI: " + nome
                + (string.IsNullOrWhiteSpace(cfg.ModelId) ? "" : " · " + cfg.ModelId);
        }
        else
        {
            TxtHeaderOnline.Text = "OnLine : Servizio AI di Prova";
            TxtHeaderOnline.ToolTip =
                "Servizio AI disponibile. Nessuna config host completa: in prova si usano le credenziali SoftStore se disponibili.";
        }
    }

    private static string NomeServizioAiHeader(string? providerType)
    {
        var tipo = (providerType ?? "").Trim();
        if (string.IsNullOrWhiteSpace(tipo))
            return "Personalizzato";
        var preset = ServizioCatalogoProviderCloudConsultaAi.TrovaPerTipo(tipo);
        if (preset != null && !string.IsNullOrWhiteSpace(preset.Etichetta))
            return preset.Etichetta;
        return tipo;
    }

    /// <summary>Collega errori runtime (CheckUpdate, Dispatcher, …) a Vedi Log.</summary>
    public void CollegaLogRuntimeUi()
    {
        RuntimeErrorHost.CollegaLogUi(riga => AggiungiLogServizio(riga));
    }

    public void MostraAvvisiPostAvvio(bool gitDisponibile)
    {
        if (!gitDisponibile)
        {
            AggiungiLogServizio("Git non disponibile: ripristino delle modifiche non configurato.");
            ImpostaStatus("Git è necessario per ripristinare le modifiche. Installa Git e riavvia CMAI.");
        }

        Activate();

        if (_avvisoTrialScaduta)
        {
            MessageBox.Show(
                this,
                AvvioSessioneHost.MessaggioStato
                + "\n\nL'applicazione è bloccata finché non attivi una licenza SoftStore.",
                "Periodo di prova terminato",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        // Il ripristino del workspace può aprire altri dialoghi: solo dopo questi avvisi.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(RipristinaWorkspaceDopoAvvio));
    }

    private void MainWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        SchedaSessioneRuntime.ChatOccupata = () => _invioInCorso;
        ApplicaLayoutSplitPersistito();
        AggiornaMinLarghezzaTree();

        // Inizializza helper separati per separazione responsabilità
        _chatNavigazione = new ChatNavigazione(this, _cronologia, ListaCronologia);
        _chatCronologiaManager = new ChatCronologiaManager(
            this, _messaggiPersistiti, _cronologia, _allegatiModuliPerScambio, _focusConfermaPerScambio);
        _chatHtmlRenderer = new ChatHtmlRenderer(this, _chatCronologiaManager);
        _treeManager = new TreeManager(this, _treeRoots, _treeEsclusi);

        _chatCronologiaManager.CaricaCronologiaPersistita();
        _treeManager.ProvaRipristinoSelezioneTreeDaDb();

        _ = InitChatWebViewAsync();
        AvvioServiziBackground.QuandoCheckUpdateCompletato(Dispatcher, () =>
            BtnAggiornamenti.Visibility = Visibility.Visible);
        AggiornaUiLicenzaTrial();
        AggiornaModalitaConnettivita(invalidaCache: true);
        AggiornaEtichettaApriIde();
        RicaricaComboComandi();
    }

    private void RipristinaWorkspaceDopoAvvio()
    {
        if (SessioneWorkspaceStore.ProvaRipristino(out var percorso, out var tipo))
        {
            if (tipo == TipoWorkspace.Cartella)
                ApriCartellaPath(percorso);
            else
                ApriSoluzionePath(percorso);
            // Apri* → AssicuraDbEModalita / AssicuraSceltaRuoloAllAvvio
            FocusCasellaInput();
            return;
        }

        // Nessun workspace: la finestra principale resta utilizzabile, senza il gate di selezione.
        AssicuraSceltaRuoloAllAvvio();
        FocusCasellaInput();
    }

    /// <summary>Floor sotto la misura barra: con icone la toolbar è stretta; resta usabile l’albero.</summary>
    private const double TreeMinWidthFloor = 200;

    /// <summary>ColTree non può restringersi sotto titolo + icone (Ricerca/Contenuto/Aggiorna).</summary>
    private void AggiornaMinLarghezzaTree()
    {
        if (ColTree == null)
            return;
        double min = TreeMinWidthFloor;
        if (BarraEsploraSoluzione != null)
        {
            BarraEsploraSoluzione.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var barra = Math.Ceiling(BarraEsploraSoluzione.DesiredSize.Width);
            // Padding del PannelloTree (8+8).
            min = Math.Max(min, barra + 16);
        }
        ColTree.MinWidth = min;
        if (_treeVisibile && ColTree.Width.IsAbsolute && ColTree.Width.Value < min)
            ColTree.Width = new GridLength(min);
        if (_treeWidth.IsAbsolute && _treeWidth.Value < min)
            _treeWidth = new GridLength(min);
    }

    private void MainWindow_OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        SalvaSelezioneTreePersistita();
        SalvaLayoutSplit();
        _cts?.Cancel();
        _ctsManuale?.Cancel();
    }

    /// <summary>Riga input: pulsanti + slot allegati (anche vuoto) + 1 riga testo; non scendere sotto.</summary>
    private const double InputChatRowMinHeight = 168;

    private void SplitLayout_OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        AggiornaMinLarghezzaTree();
        AssicuraAltezzaMinimaInputChat();
        SalvaLayoutSplit();
    }

    private void AssicuraAltezzaMinimaInputChat()
    {
        if (RowInputChat == null)
            return;
        if (RowInputChat.MinHeight < InputChatRowMinHeight)
            RowInputChat.MinHeight = InputChatRowMinHeight;
        var h = MisuraRiga(RowInputChat);
        if (h > 0 && h < InputChatRowMinHeight)
            RowInputChat.Height = new GridLength(InputChatRowMinHeight, GridUnitType.Pixel);
    }

    private double LarghezzaMinTreeCorrente() =>
        ColTree != null && ColTree.MinWidth > 0 ? ColTree.MinWidth : TreeMinWidthFloor;

    internal void SalvaLayoutSplit()
    {
        try
        {
            var minTree = LarghezzaMinTreeCorrente();
            var dto = new SessioneLayoutDto
            {
                TreeWidth = _treeVisibile && ColTree != null && ColTree.Width.IsAbsolute ? ColTree.Width.Value
                    : (_treeWidth.IsAbsolute ? _treeWidth.Value : Math.Max(300, minTree)),
                CronologiaWidth = _cronologiaVisibile && ColCronologia != null && ColCronologia.Width.IsAbsolute
                    ? ColCronologia.Width.Value
                    : (_cronologiaWidth.IsAbsolute ? _cronologiaWidth.Value : 240),
                ElaborazioneRowHeight = 0,
                FileContestoRowHeight = 0,
                InputHeight = RowInputChat != null
                    ? Math.Max(InputChatRowMinHeight, MisuraRiga(RowInputChat))
                    : InputChatRowMinHeight,
                CronologiaVisibile = _cronologiaVisibile,
                TreeVisibile = _treeVisibile,
                ElaborazioneEspansa = false,
                WindowWidth = Width,
                WindowHeight = Height,
                WindowLeft = Left,
                WindowTop = Top,
                WindowState = WindowState == WindowState.Maximized ? 2
                    : (WindowState == WindowState.Minimized ? 1 : 0),
                MermaidAltezzaPx = ChatTranscriptHtml.MermaidAltezzaPx
            };
            if (dto.TreeWidth < minTree)
                dto.TreeWidth = minTree;
            if (dto.CronologiaWidth < 0)
                dto.CronologiaWidth = 240;
            SessioneLayoutStore.Salva(dto);
        }
        catch
        {
            // ignore
        }
    }

    private static double MisuraRiga(RowDefinition row)
    {
        if (row == null)
            return 0;
        if (row.Height.IsAbsolute)
            return row.Height.Value;
        if (row.ActualHeight > 0)
            return row.ActualHeight;
        if (row.Height.IsStar)
            return row.Height.Value; // fattore star come fallback
        return 0;
    }

    private void ApplicaLayoutSplitPersistito()
    {
        var dto = SessioneLayoutStore.Carica();
        if (dto == null)
            return;
        var minTree = LarghezzaMinTreeCorrente();
        if (dto.TreeWidth > 0)
        {
            if (dto.TreeWidth < minTree)
                dto.TreeWidth = minTree;
            _treeWidth = new GridLength(dto.TreeWidth);
            if (ColTree != null && _treeVisibile)
                ColTree.Width = new GridLength(dto.TreeWidth);
        }
        if (dto.CronologiaWidth > 0)
            _cronologiaWidth = new GridLength(dto.CronologiaWidth);
        if (dto.InputHeight > 0 && RowInputChat != null)
        {
            var h = Math.Max(InputChatRowMinHeight, dto.InputHeight);
            RowInputChat.MinHeight = InputChatRowMinHeight;
            RowInputChat.Height = new GridLength(h, GridUnitType.Pixel);
        }
        AssicuraAltezzaMinimaInputChat();
        ChatTranscriptHtml.MermaidAltezzaPx =
            SessioneLayoutStore.NormalizzaMermaidAltezza(dto.MermaidAltezzaPx);
        _elaborazione.PannelloEspanso = false;
        if (!dto.TreeVisibile && _treeVisibile)
            ToggleTree_OnClick(this, new RoutedEventArgs());
        if (dto.CronologiaVisibile && !_cronologiaVisibile)
            ToggleCronologia_OnClick(this, new RoutedEventArgs());
        else if (dto.CronologiaVisibile && ColCronologia != null && dto.CronologiaWidth > 0)
            ColCronologia.Width = new GridLength(dto.CronologiaWidth);
        if (dto.WindowWidth >= MinWidth && dto.WindowHeight >= MinHeight
            && dto.WindowState != 2)
        {
            WindowState = WindowState.Normal;
            Width = dto.WindowWidth;
            Height = dto.WindowHeight;
            if (dto.WindowLeft > -10000 && dto.WindowTop > -10000)
            {
                Left = dto.WindowLeft;
                Top = dto.WindowTop;
            }
        }
        else if (dto.WindowState == 2)
            WindowState = WindowState.Maximized;
    }

    private void ApriSoluzione_OnClick(object sender, RoutedEventArgs e)
    {
        if (!ConsentiCambioSoluzione(null))
            return;
        var iniziale = PreferenzeHostStore.CaricaProduzionePercorso();
        if (string.IsNullOrWhiteSpace(iniziale) && _solutionInfo != null)
            iniziale = _solutionInfo.SolutionPath;
        if (!MostraProduzioneERuolo(obbligatorio: false, iniziale, out var path, out var eCartella, out var modalita))
            return;
        if (!ConsentiCambioSoluzione(path))
            return;
        _ = ApriProduzioneConAreaLavoroSeServeAsync(path, eCartella, modalita);
    }

    private async void ImportaProduzione_OnClick(object sender, RoutedEventArgs e)
    {
        await EseguiImportaProduzioneAsync().ConfigureAwait(true);
    }

    private async void EsportaProduzione_OnClick(object sender, RoutedEventArgs e)
    {
        await EseguiEsportaProduzioneAsync().ConfigureAwait(true);
    }

    private void ApriCartella_OnClick(object sender, RoutedEventArgs e)
    {
        // Stessa finestra Produzione + modalità (Sfoglia può indicare cartella o .sln).
        ApriSoluzione_OnClick(sender, e);
    }

    /// <summary>
    /// Apre la produzione. Con cartella temporanea impostata, in Manutenzione/Sviluppo sincronizza la copia e apre quella.
    /// </summary>
    private async Task ApriProduzioneConAreaLavoroSeServeAsync(
        string percorsoProduzione,
        bool eCartella,
        ModalitaLavoro? modalitaGiaScelta = null)
    {
        PreferenzeHostStore.SalvaProduzionePercorso(CopiaLavoroSync.CartellaProduzioneDaPath(percorsoProduzione));

        var modalita = modalitaGiaScelta ?? (PreferenzeHostStore.EModalitaLavoroScelta()
            ? PreferenzeHostStore.CaricaModalitaLavoro()
            : (ModalitaLavoro?)null);

        // Manutenzione/Sviluppo: sync subito e apri la copia (modalità già nota dal dialog).
        if (modalita.HasValue && CopiaLavoroSync.EAreaLavoroRichiesta(modalita.Value))
        {
            await EseguiSyncImportaEApriAsync(percorsoProduzione, eCartella, modalita).ConfigureAwait(true);
            AggiornaVisibilitaEsporta();
            return;
        }

        // Analisi (o modalità ancora da scegliere sul path aperto): apri produzione diretta.
        if (eCartella)
            ApriCartellaPath(percorsoProduzione, modalitaGiaScelta);
        else
            ApriSoluzionePath(percorsoProduzione, modalitaGiaScelta);

        AggiornaVisibilitaEsporta();
    }

    private async Task EseguiSyncImportaEApriAsync(
        string percorsoProduzione,
        bool eCartella,
        ModalitaLavoro? modalitaGiaScelta = null)
    {
        var prog = new ProgressoOperazioneWindow("Preparazione area di lavoro") { Owner = this };
        prog.Show();
        try
        {
            var progress = new Progress<(int Percent, string Msg)>(p => prog.ImpostaProgresso(p.Percent, p.Msg));
            var esito = await CopiaLavoroSync.ImportaDaProduzioneAsync(percorsoProduzione, progress, CancellationToken.None)
                .ConfigureAwait(true);
            if (!esito.Ok)
            {
                MessageBox.Show(this, esito.Messaggio, "Area di lavoro", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            AggiungiLogServizio("Area di lavoro: " + esito.PercorsoLavoro + " (" + esito.FileCopiati + " file).");
            if (eCartella)
                ApriCartellaPath(esito.PercorsoLavoro, modalitaGiaScelta);
            else
                ApriSoluzionePath(esito.PercorsoSoluzioneLavoro, modalitaGiaScelta);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Area di lavoro", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            prog.ChiudiSicuro();
        }
    }

    private async Task EseguiImportaProduzioneAsync()
    {
        if (!PreferenzeHostStore.EModalitaLavoroScelta()
            || !CopiaLavoroSync.EAreaLavoroRichiesta(PreferenzeHostStore.CaricaModalitaLavoro()))
        {
            MessageBox.Show(this, "Importa è disponibile in Manutenzione e Sviluppo.",
                "Importa", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var prod = PreferenzeHostStore.CaricaProduzionePercorso();
        if (string.IsNullOrWhiteSpace(prod) || !Directory.Exists(prod))
        {
            MessageBox.Show(this, "Cartella di Produzione non impostata o assente.",
                "Importa", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var conferma = MessageBox.Show(this,
            "Aggiornare l’area di lavoro dalla Cartella di Produzione?\n\n"
            + "I file già presenti nell’area di lavoro verranno sovrascritti con quelli di produzione.\n"
            + "Chat e dati in .cmai restano. Continuare?",
            "Importa", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (conferma != MessageBoxResult.Yes)
            return;

        var eCartella = _solutionInfo != null
                        && string.Equals(_solutionInfo.SolutionPath, _solutionInfo.SolutionDirectory,
                            StringComparison.OrdinalIgnoreCase);
        var pathProd = CopiaLavoroSync.RisolviSlnInCartella(prod) ?? prod;
        if (eCartella || !File.Exists(pathProd))
            pathProd = prod;

        var eraCartella = eCartella || !File.Exists(pathProd);
        await EseguiSyncImportaEApriAsync(eraCartella ? prod : pathProd, eraCartella,
            PreferenzeHostStore.CaricaModalitaLavoro()).ConfigureAwait(true);
        AggiornaVisibilitaEsporta();
        ImpostaStatus("Importazione completata.", busy: false);
    }

    private async Task EseguiEsportaProduzioneAsync()
    {
        if (!PreferenzeHostStore.EModalitaLavoroScelta()
            || !CopiaLavoroSync.EAreaLavoroRichiesta(PreferenzeHostStore.CaricaModalitaLavoro()))
        {
            MessageBox.Show(this, "Esporta è disponibile in Manutenzione e Sviluppo.",
                "Esporta", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var prod = PreferenzeHostStore.CaricaProduzionePercorso();
        var lavoro = PreferenzeHostStore.CaricaLavoroPercorso();
        var anteprima = CopiaLavoroSync.CalcolaAnteprimaEsporta();
        if (!anteprima.Ok)
        {
            MessageBox.Show(this, anteprima.Messaggio, "Esporta", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dlg = new AnteprimaEsportaWindow(
            anteprima,
            prod,
            lavoro,
            onBackup: () => BackupWorkspace_OnClick(this, new RoutedEventArgs()))
        {
            Owner = this
        };
        var ok = dlg.ShowDialog() == true;
        if (!ok || dlg.Scelta == AnteprimaEsportaScelta.Annulla)
            return;
        if (dlg.Scelta == AnteprimaEsportaScelta.SoloAnteprima)
        {
            ImpostaStatus(anteprima.Messaggio, busy: false);
            AggiungiLogServizio("Esporta dry-run: " + anteprima.Messaggio);
            return;
        }
        if (anteprima.FileDaCopiare == 0)
        {
            MessageBox.Show(this, anteprima.Messaggio, "Esporta", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var riepilogo =
            "Stai per sovrascrivere la Cartella di Produzione (" + anteprima.FileDaCopiare + " file).\n\n"
            + "Operazione irreversibile senza un Backup precedente.";
        if (!ConfermaFraseHost.Chiedi(this, "Esporta in produzione", riepilogo, ConfermaFraseHost.FraseEsporta))
            return;

        var prog = new ProgressoOperazioneWindow("Esportazione verso produzione") { Owner = this };
        prog.Show();
        try
        {
            var progress = new Progress<(int Percent, string Msg)>(p => prog.ImpostaProgresso(p.Percent, p.Msg));
            var esito = await CopiaLavoroSync.EsportaVersoProduzioneAsync(progress, CancellationToken.None)
                .ConfigureAwait(true);
            if (esito.Messaggio == "CONFERMA_CONFLITTO")
            {
                prog.ChiudiSicuro();
                var r = MessageBox.Show(this,
                    "La cartella di produzione è cambiata dopo l’ultimo aggiornamento dell’area di lavoro.\n\n"
                    + "Vuoi esportare comunque (sovrascrive la produzione)?",
                    "Esporta", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes)
                    return;
                prog = new ProgressoOperazioneWindow("Esportazione verso produzione") { Owner = this };
                prog.Show();
                progress = new Progress<(int Percent, string Msg)>(p => prog.ImpostaProgresso(p.Percent, p.Msg));
                esito = await CopiaLavoroSync.EsportaForzaAsync(progress, CancellationToken.None)
                    .ConfigureAwait(true);
            }
            if (!esito.Ok)
            {
                MessageBox.Show(this, esito.Messaggio, "Esporta", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            AggiungiLogServizio("Esportazione produzione: " + esito.FileCopiati + " file.");
            ImpostaStatus("Esportazione completata.", busy: false);
            MessageBox.Show(this, esito.Messaggio, "Esporta", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Esporta", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            prog.ChiudiSicuro();
        }
    }

    private void Menu_OnClick(object sender, RoutedEventArgs e)
    {
        if (BtnMenu?.ContextMenu == null)
            return;
        BtnMenu.ContextMenu.PlacementTarget = BtnMenu;
        BtnMenu.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        BtnMenu.ContextMenu.HorizontalOffset = 0;
        BtnMenu.ContextMenu.IsOpen = true;
    }

    /// <summary>Aggiorna le azioni di soluzione e rende disponibili i comandi del profilo Sviluppo.</summary>
    private void MenuPrincipale_OnOpened(object sender, RoutedEventArgs e)
    {
        if (MiApriSoluzione != null)
            MiApriSoluzione.IsEnabled = BtnApriSoluzione == null || BtnApriSoluzione.IsEnabled;
        var importaOk = BtnImportaProduzione != null
                        && BtnImportaProduzione.Visibility == Visibility.Visible;
        if (MiImporta != null)
            MiImporta.IsEnabled = importaOk;
        var esportaOk = BtnEsportaProduzione != null
                        && BtnEsportaProduzione.Visibility == Visibility.Visible;
        if (MiEsporta != null)
            MiEsporta.IsEnabled = esportaOk;
        if (MiBackup != null)
            MiBackup.IsEnabled = BtnBackupWorkspace != null && BtnBackupWorkspace.IsEnabled;
        if (MiRipristina != null)
            MiRipristina.IsEnabled = BtnRipristinaVersioneBarra != null && BtnRipristinaVersioneBarra.IsEnabled;
        if (MiCompila != null)
            MiCompila.IsEnabled = BtnCompila != null && BtnCompila.IsEnabled;
        var sviluppatore = PuoUsareComandiProgetto();
        if (MiApriInVs != null)
        {
            MiApriInVs.Visibility = sviluppatore ? Visibility.Visible : Visibility.Collapsed;
            MiApriInVs.IsEnabled = _solutionInfo != null;
        }
        if (MiAggiungiProgetto != null)
        {
            MiAggiungiProgetto.Visibility = sviluppatore ? Visibility.Visible : Visibility.Collapsed;
            MiAggiungiProgetto.IsEnabled = CreazioneProgettoCli.ESoluzione(_solutionInfo?.SolutionPath)
                && _contestoUtente.PuoApplicareModifiche && !_creazioneProgettoInCorso && !_invioInCorso;
        }
        AggiornaEtichettaMenuLicenza();
    }

    private void AggiornaVisibilitaEsporta()
    {
        var mostra = PreferenzeHostStore.EModalitaLavoroScelta()
                     && CopiaLavoroSync.EAreaLavoroRichiesta(PreferenzeHostStore.CaricaModalitaLavoro())
                     && !string.IsNullOrWhiteSpace(PreferenzeHostStore.CaricaProduzionePercorso());
        var vis = mostra ? Visibility.Visible : Visibility.Collapsed;
        // Importa solo nel Menu: flag Visibility sul bottone nascosto per enable voce menu.
        if (BtnImportaProduzione != null)
            BtnImportaProduzione.Visibility = vis;
        if (BtnEsportaProduzione != null)
            BtnEsportaProduzione.Visibility = vis;
        AggiornaSemaforoModalita();
        AggiornaUiStatoComunicazione();
        RicaricaComboComandi();
    }

    private void AggiornaSemaforoModalita()
    {
        if (EllisseSemaforoModalita == null || TxtSemaforoModalita == null)
            return;

        PanelSemaforoModalita.Visibility = Visibility.Visible;

        var m = PreferenzeHostStore.CaricaModalitaLavoro();
        string etichetta;
        System.Windows.Media.Color colore;
        string tip;

        switch (m)
        {
            case ModalitaLavoro.Manutenzione:
                etichetta = "Manutenzione";
                colore = System.Windows.Media.Color.FromRgb(0xD4, 0xA0, 0x17);
                tip = CopiaLavoroSync.EGestioneAttiva()
                    ? "Lavori sulla copia (cartella di lavoro temporanea). Esporta richiede la frase ESPORTA. Stato: Analizza, Modifica o campi scheda."
                    : "Lavori direttamente sulla cartella di produzione. Stato: Analizza, Modifica o campi scheda.";
                break;
            case ModalitaLavoro.Sviluppo:
                etichetta = "Sviluppo";
                colore = System.Windows.Media.Color.FromRgb(0xC0, 0x39, 0x2B);
                tip = CopiaLavoroSync.EGestioneAttiva()
                    ? "Modalità avanzata sulla copia. Esporta richiede la frase ESPORTA. Stato: Analizza, Modifica o campi scheda."
                    : "Modalità avanzata sulla cartella di produzione. Stato: Analizza, Modifica o campi scheda.";
                break;
            default:
                etichetta = "Analisi";
                colore = System.Windows.Media.Color.FromRgb(0x27, 0xAE, 0x60);
                tip = "Analisi sulla produzione: niente scrittura né Esporta. Puoi usare Analizza o i campi scheda (non Modifica).";
                break;
        }

        if (!PreferenzeHostStore.EModalitaLavoroScelta())
        {
            etichetta += " (non scelta)";
            tip += "\nScegli la modalità in Preferenze per confermare.";
        }

        EllisseSemaforoModalita.Fill = new System.Windows.Media.SolidColorBrush(colore);
        TxtSemaforoModalita.Text = etichetta;
        PanelSemaforoModalita.ToolTip = tip;
    }

    /// <summary>Tendina Analizza / Modifica / campi scheda — stato da <see cref="ContestoUtenteHost"/>.</summary>
    private void AggiornaUiStatoComunicazione()
    {
        if (ComboStatoComunicazione == null)
            return;

        _contestoUtente.ClampStatoAllaModalita();
        var puoModifica = _contestoUtente.PuoSelezionareModifica;

        _sospendiEventoStatoComunicazione = true;
        try
        {
            if (ComboStatoComunicazione.Items.Count == 0)
            {
                void Add(string content, StatoComunicazione tag)
                    => ComboStatoComunicazione.Items.Add(new ComboBoxItem { Content = content, Tag = tag });

                Add("Analizza", StatoComunicazione.Analizza);
                Add("Modifica", StatoComunicazione.Modifica);
                Add("Obiettivo", StatoComunicazione.Obiettivo);
                Add("Decisioni", StatoComunicazione.Decisioni);
                Add("Vincoli", StatoComunicazione.Vincoli);
                Add("Punti aperti", StatoComunicazione.PuntiAperti);
                Add("File in lavoro", StatoComunicazione.FileInLavoro);
            }

            foreach (var obj in ComboStatoComunicazione.Items)
            {
                if (obj is not ComboBoxItem item || item.Tag is not StatoComunicazione s)
                    continue;
                item.IsEnabled = s != StatoComunicazione.Modifica || puoModifica;
                if (s == _contestoUtente.Stato)
                    ComboStatoComunicazione.SelectedItem = item;
            }

            // Sempre abilitata: in Analisi si possono scegliere i campi scheda; Modifica resta gated.
            ComboStatoComunicazione.IsEnabled = true;
            ComboStatoComunicazione.ToolTip = _contestoUtente.TooltipStato;
        }
        finally
        {
            _sospendiEventoStatoComunicazione = false;
        }

        AggiornaPlaceholderInput();
    }

    private void ComboStatoComunicazione_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sospendiEventoStatoComunicazione)
            return;
        if (ComboStatoComunicazione?.SelectedItem is not ComboBoxItem item
            || item.Tag is not StatoComunicazione scelto)
            return;

        if (!_contestoUtente.ProvaImpostaStato(scelto, out var err))
        {
            MessageBox.Show(this, err ?? "Stato non consentito.",
                "Stato comunicazione", MessageBoxButton.OK, MessageBoxImage.Information);
            AggiornaUiStatoComunicazione();
            return;
        }

        AggiungiLogServizio("Stato comunicazione: " + _contestoUtente.EtichettaStato);
        AggiornaPlaceholderInput();
    }

    /// <summary>Apre una soluzione e mostra le correzioni rimaste in sospeso.</summary>
    private void ApriSoluzionePath(string path, ModalitaLavoro? modalitaGiaScelta = null)
    {
        try
        {
            if (!ConsentiCambioSoluzione(path))
                return;
            // Svuota solo se c'è già un workspace diverso (non al primo ripristino avvio).
            var cambioWorkspace = _solutionInfo != null && WorkspaceDiverso(_solutionInfo, path);
            if (cambioWorkspace)
                EseguiSvuotaGenerale(archiviaInStorico: true, riapriSessioneArchivio: false);
            SessioneWorkspaceStore.Salva(path, TipoWorkspace.Soluzione);
            ExplorerContestoCache.Chiudi();
            HostWorkspaceSession.Invalida();
            SolutionRoslynIndex.InvalidaCache();
            ContestoSolutionSessione.Invalida();
            _solutionInfo = SolutionExplorerService.LoadSolution(path);
            if (!AssicuraDbEModalitaSolution(_solutionInfo.SolutionDirectory, modalitaGiaScelta))
            {
                ImpostaStatus("Modalità non scelta: chat disabilitata finché non la imposti.", busy: false);
                ImpostaBottoniInvioAbilitati(false);
            }
            try
            {
                if (ProjectIndexStore.Enabled)
                {
                    ProjectIndexStore.OpenForSolution(_solutionInfo.SolutionDirectory);
                    Task.Run(() => ProjectIndexStore.RunIndexNow(_solutionInfo, _gitIgnore));
                }
            }
            catch
            {
                // non bloccare l'apertura se l'indice non è disponibile
            }
            _gitIgnore = SolutionExplorerService.CreateGitIgnore(_solutionInfo.SolutionDirectory);
            _treeEsclusi.Carica(_solutionInfo.SolutionDirectory);
            RicaricaTree();
            ProvaRipristinoSelezioneTreeDaDb();
            ImpostaSoluzioneSelezionata(_solutionInfo.SolutionPath);
            SessioneWorkspaceStore.Salva(_solutionInfo.SolutionPath, TipoWorkspace.Soluzione);
            CaricaLogServizioPersistito();
            ApplicaLayoutSplitPersistito();
            if (cambioWorkspace)
            {
                ChatSessioneArchivioStore.AssicuraSessioneAperta(_solutionInfo.SolutionPath);
                RecuperaTransazioniPatchDaDisco();
                if (_messaggiPersistiti.Count > 0)
                    MostraUltimoScambio();
            }
            else
                CaricaConversazionePersistita(_solutionInfo.SolutionPath);
#if DEBUG
            ImportaRisultatoScenarioInChatELogSeDev();
#endif
            SchedaSessioneRuntime.Carica(_solutionInfo);
            AggiornaUiLicenzaTrial();
            AggiornaStatusDopoApertura();
            AggiornaSystemPromptBootstrap();
            AssicuraSceltaRuoloAllAvvio();
            ContestoSolutionSessione.AvviaWarmInBackground(
                _solutionInfo,
                s => Dispatcher.BeginInvoke(() => AggiungiLogServizio(s)));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Apertura soluzione", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Apre una cartella e mostra le correzioni rimaste in sospeso.</summary>
    private void ApriCartellaPath(string folder, ModalitaLavoro? modalitaGiaScelta = null)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            if (!ConsentiCambioSoluzione(full))
                return;
            var cambioWorkspace = _solutionInfo != null && WorkspaceDiverso(_solutionInfo, full);
            if (cambioWorkspace)
                EseguiSvuotaGenerale(archiviaInStorico: true, riapriSessioneArchivio: false);
            SessioneWorkspaceStore.Salva(full, TipoWorkspace.Cartella);
            ExplorerContestoCache.Chiudi();
            HostWorkspaceSession.Invalida();
            SolutionRoslynIndex.InvalidaCache();
            ContestoSolutionSessione.Invalida();
            _solutionInfo = new SolutionInfo
            {
                SolutionPath = full,
                SolutionDirectory = full,
                SolutionName = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                ProjectPaths = Directory.Exists(full)
                    ? ElencaProgettiVsNellaCartella(full)
                    : new List<string>()
            };
            SolutionExplorerService.AggiungiProjectReferenceMancanti(_solutionInfo);
            if (!AssicuraDbEModalitaSolution(_solutionInfo.SolutionDirectory, modalitaGiaScelta))
            {
                ImpostaStatus("Modalità non scelta: chat disabilitata finché non la imposti.", busy: false);
                ImpostaBottoniInvioAbilitati(false);
            }
            _gitIgnore = SolutionExplorerService.CreateGitIgnore(full);
            _treeEsclusi.Carica(full);
            RicaricaTreeCartella(full);
            ProvaRipristinoSelezioneTreeDaDb();
            ImpostaSoluzioneSelezionata(full);
            SessioneWorkspaceStore.Salva(full, TipoWorkspace.Cartella);
            CaricaLogServizioPersistito();
            ApplicaLayoutSplitPersistito();
            if (cambioWorkspace)
            {
                ChatSessioneArchivioStore.AssicuraSessioneAperta(full);
                RecuperaTransazioniPatchDaDisco();
                if (_messaggiPersistiti.Count > 0)
                    MostraUltimoScambio();
            }
            else
                CaricaConversazionePersistita(full);
#if DEBUG
            ImportaRisultatoScenarioInChatELogSeDev();
#endif
            SchedaSessioneRuntime.Carica(_solutionInfo);
            AggiornaUiLicenzaTrial();
            AggiornaStatusDopoApertura();
            AggiornaSystemPromptBootstrap();
            AssicuraSceltaRuoloAllAvvio();
            ContestoSolutionSessione.AvviaWarmInBackground(
                _solutionInfo,
                s => Dispatcher.BeginInvoke(() => AggiungiLogServizio(s)));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Apertura cartella", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AggiornaSystemPromptBootstrap()
    {
        // Prompt senior fisso: i provider che supportano prompt caching lo riusano tra i turni.
        ConsultaAiHostBootstrap.Settings.SystemPrompt =
            PromptSistemaCodeMaster.TestoCompleto(ModalitaLavoroPolicy.Attuale());
    }

    /// <summary>Progetti VS nella cartella: .csproj e .vbproj (C# + VB.NET).</summary>
    private static List<string> ElencaProgettiVsNellaCartella(string cartella)
    {
        var lista = new List<string>();
        if (string.IsNullOrWhiteSpace(cartella) || !Directory.Exists(cartella))
            return lista;
        try
        {
            lista.AddRange(FileSorgente.ElencaProgettiVs(cartella));
        }
        catch { /* best effort */ }
        return lista
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Prova scaduta: non si apre/cambia solution finché non si attiva la licenza.</summary>
    private bool ConsentiCambioSoluzione(string? nuovoPercorso)
    {
        _ = nuovoPercorso;
        if (!AvvioSessioneHost.AppBloccataSenzaLicenza)
            return true;
        MessageBox.Show(
            this,
            AvvioSessioneHost.MessaggioStato,
            "Licenza richiesta",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        return false;
    }

    private void AggiornaUiLicenzaTrial()
    {
        var blocco = AvvioSessioneHost.AppBloccataSenzaLicenza;
        if (BtnApriSoluzione != null)
        {
            BtnApriSoluzione.IsEnabled = !blocco;
            BtnApriSoluzione.ToolTip = blocco
                ? "Periodo di prova terminato. Attiva una licenza SoftStore."
                : "Apri una soluzione Visual Studio (.sln / .slnx)";
        }
        if (BtnApriCartella != null)
        {
            BtnApriCartella.IsEnabled = !blocco;
            BtnApriCartella.ToolTip = BtnApriSoluzione?.ToolTip;
        }
        if (BtnBackupWorkspace != null && blocco)
            BtnBackupWorkspace.IsEnabled = false;
        if (BtnRipristinaVersioneBarra != null && blocco)
            BtnRipristinaVersioneBarra.IsEnabled = false;
        var commerciale = HostLicenza.HaLicenzaCommerciale();
        if (BtnAttivaLicenza != null)
        {
            BtnAttivaLicenza.Visibility = Visibility.Visible;
            BtnAttivaLicenza.IsEnabled = true;
            BtnAttivaLicenza.ToolTip = commerciale
                ? "Anteprima licenza attiva"
                : "Attiva una licenza SoftStore";
        }
        // Stato tecnico (tooltip / nascosto): non come etichetta del Menu.
        string statoLicenza;
        if (commerciale)
            statoLicenza = "Licenza · " + HostLivelloOperativo.EtichettaTettoBreve();
        else if (AvvioSessioneHost.Modalita == ModalitaLicenzaHost.TrialAttiva
                 || HostLicenza.ETrialAttivo())
            statoLicenza = "Prova · Solo Analisi";
        else
            statoLicenza = "Nessuna licenza attiva";
        if (TxtLicenzaHeader != null)
            TxtLicenzaHeader.Text = statoLicenza;
        AggiornaEtichettaMenuLicenza();
        if (blocco)
            ImpostaBottoniInvioAbilitati(false);
        else if (AvvioSessioneHost.ModalitaSviluppo
                 || AvvioSessioneHost.Modalita != ModalitaLicenzaHost.TrialScaduta)
            ImpostaBottoniInvioAbilitati(true);
    }

    /// <summary>Mostra «Licenza Attivata» con una licenza commerciale e «Attiva Licenza» negli altri casi.</summary>
    private void AggiornaEtichettaMenuLicenza()
    {
        if (MiLicenza == null)
            return;
        var commerciale = HostLicenza.HaLicenzaCommerciale();
        MiLicenza.Header = commerciale ? "Licenza Attivata" : "Attiva Licenza";
        MiLicenza.ToolTip = commerciale
            ? (TxtLicenzaHeader?.Text ?? "Mostra lo stato della licenza SoftStore")
            : "Attiva una licenza SoftStore (in prova: Solo Analisi)";
    }

    private void ImpostaBottoniInvioAbilitati(bool abilitati)
    {
        if (AvvioSessioneHost.AppBloccataSenzaLicenza)
            abilitati = false;
        if (_offlineSolaLettura)
            abilitati = false;
        if (!PreferenzeHostStore.ELivelloScelto())
            abilitati = false;
        if (BtnInvia != null)
            BtnInvia.IsEnabled = abilitati;
        if (BtnConferma != null)
        {
            BtnConferma.IsEnabled = abilitati && _richiestaUtenteInAttesa;
            BtnConferma.Content = "Conferma";
            BtnConferma.ToolTip = _offlineSolaLettura
                ? "Non disponibile offline (sola lettura)"
                : _azioneConfermaInAttesa switch
                {
                    AzioneConfermaChat.ConfermaModifiche => "Autorizza l'applicazione delle modifiche proposte dall'assistente.",
                    AzioneConfermaChat.Continua => "Invia la tua conferma e continua la conversazione con l'assistente.",
                    AzioneConfermaChat.Riprova => "Invia un nuovo tentativo con il contesto della chat; non riprende la chiamata scaduta.",
                    AzioneConfermaChat.TestSuperato => "Conferma che hai provato la correzione e che il test è riuscito; CMAI passerà al prossimo errore.",
                    _ => "Si abilita quando CMAI attende una tua conferma, una continuazione o un nuovo tentativo."
                };
        }
        if (TxtInput != null)
        {
            TxtInput.IsEnabled = abilitati;
            TxtInput.ToolTip = _offlineSolaLettura
                ? "Offline: sola lettura — ripristina internet per chiedere all'AI"
                : null;
        }
    }

    /// <summary>Focus sulla casella chat. Ritenta (Idle + delay) se WebView/bottoni rubano il focus.</summary>
    internal void FocusCasellaInput()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusCasellaInput));
            return;
        }
        ApplicaFocusCasellaOra();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(ApplicaFocusCasellaSePerso));
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(ApplicaFocusCasellaSePerso));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        timer.Tick += (_, __) =>
        {
            timer.Stop();
            ApplicaFocusCasellaSePerso();
        };
        timer.Start();
    }

    private void ApplicaFocusCasellaOra()
    {
        if (TxtInput == null || !TxtInput.IsEnabled)
            return;
        try
        {
            TxtInput.Focus();
            Keyboard.Focus(TxtInput);
            TxtInput.CaretIndex = (TxtInput.Text ?? "").Length;
        }
        catch
        {
            /* ignora */
        }
    }

    private void ApplicaFocusCasellaSePerso()
    {
        if (TxtInput == null || !TxtInput.IsEnabled || TxtInput.IsKeyboardFocusWithin)
            return;
        ApplicaFocusCasellaOra();
    }

#if DEBUG
    /// <summary>
    /// Solo DEBUG: se è aperta WpfApp2 area di lavoro e c’è un nuovo risultato scenario,
    /// lo carica in chat e registro come una conversazione normale CMAI.
    /// </summary>
    private void ImportaRisultatoScenarioInChatELogSeDev()
    {
        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
            return;
        var pacchetto = ScenarioChatImportDev.ProvaCaricaSeNuovo(_solutionInfo.SolutionPath);
        if (pacchetto == null)
            return;

        _messaggiPersistiti.Clear();
        _cronologia.Clear();
        _allegatiModuliPerScambio.Clear();
        _focusConfermaPerScambio.Clear();
        _allegati.Pulisci();
        AggiornaUiAllegati();
        _storicoApi.Clear();
        IdScambioVisibile = null;
        _pathBackupChatCorrente = null;
        _backupFattoPerChatCorrente = false;
        _elaborazione.AzzeraTutto();
        AggiornaUiElaborazione();

        foreach (var m in pacchetto.Messaggi)
        {
            if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                continue;
            var isUser = ScenarioChatImportDev.IsUserAutore(m.Autore);
            var id = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id;
            _messaggiPersistiti.Add(new MessaggioChatDto
            {
                Id = id,
                Autore = isUser ? "Tu" : "CodeMasterAI",
                Testo = m.Testo,
                IsUser = isUser
            });
            if (isUser)
            {
                _cronologia.Insert(0, new ChatCronologiaVoce
                {
                    Id = id,
                    Domanda = m.Testo,
                    QuandoUtc = m.QuandoUtc == default ? DateTime.UtcNow : m.QuandoUtc
                });
            }
        }

        _logServizio.Clear();
        _ultimaRigaLogCorpo = "";
        LogServizioStore.Svuota();
        foreach (var riga in pacchetto.RigheLog)
        {
            if (string.IsNullOrWhiteSpace(riga))
                continue;
            _logServizio.Add(riga);
            LogServizioStore.Appendi(riga);
        }

        SalvaConversazioneCorrente();
        RicostruisciStoricoApiDaPersistiti();
        RicostruisciScopeDialogoDaCronologia();
        MostraUltimoScambio();
        ScenarioChatImportDev.SegnaImportato(pacchetto.Stamp);
        ImpostaStatus("Scenario test caricato in chat e registro (DEBUG).");
        AggiungiLogServizio("Import scenario DEBUG da " + pacchetto.Cartella);
    }
#endif

    /// <summary>Carica la conversazione e rende visibili le correzioni interrotte.</summary>
    private void CaricaConversazionePersistita(string percorsoSoluzione)
    {
        ImpostaAzioneConfermaChat(AzioneConfermaChat.Nessuna);
        _messaggiPersistiti.Clear();
        _allegatiModuliPerScambio.Clear();
        _cronologia.Clear();
        _focusConfermaPerScambio.Clear();
        _allegati.Pulisci();
        AggiornaUiAllegati();
        _storicoApi.Clear();
        IdScambioVisibile = null;
        _pathBackupChatCorrente = null;
        _elaborazione.AzzeraTutto();
        AggiornaUiElaborazione();
        var dto = SessioneChatStore.Carica(percorsoSoluzione);
        if (dto?.Messaggi != null)
        {
            foreach (var m in dto.Messaggi)
            {
                if (m == null || string.IsNullOrWhiteSpace(m.Testo))
                    continue;
                _messaggiPersistiti.Add(new MessaggioChatDto
                {
                    Id = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id,
                    Autore = m.Autore ?? "",
                    Testo = m.Testo ?? "",
                    IsUser = m.IsUser,
                    Tipo = m.Tipo ?? "",
                    FileCandidati = m.FileCandidati ?? "",
                    PercorsiAllegati = m.PercorsiAllegati ?? ""
                });
            }
        }
        RecuperaTransazioniPatchDaDisco();
        AggiornaRichiestaUtenteInAttesaDaUltimoMessaggio();
        if (dto?.Cronologia != null && dto.Cronologia.Count > 0)
        {
            foreach (var c in dto.Cronologia)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Domanda) || EDomandaSyncSistema(c.Domanda)
                    || string.Equals((c.Domanda ?? "").Trim(), "Continua", StringComparison.OrdinalIgnoreCase))
                    continue;
                _cronologia.Add(new ChatCronologiaVoce
                {
                    Id = string.IsNullOrWhiteSpace(c.Id) ? Guid.NewGuid().ToString("N") : c.Id,
                    Domanda = c.Domanda ?? "",
                    QuandoUtc = c.QuandoUtc == default ? DateTime.UtcNow : c.QuandoUtc
                });
            }
        }
        else
        {
            foreach (var m in _messaggiPersistiti)
            {
                var domanda = m?.Testo;
                if (m == null || !m.IsUser || string.IsNullOrWhiteSpace(domanda) || EDomandaSyncSistema(domanda)
                    || string.Equals(m.Tipo, "conferma_pulsante", StringComparison.Ordinal)
                    || string.Equals(domanda.Trim(), "Continua", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(domanda.Trim(), "Conferma", StringComparison.OrdinalIgnoreCase))
                    continue;
                _cronologia.Insert(0, new ChatCronologiaVoce
                {
                    Id = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N") : m.Id,
                    Domanda = domanda
                });
            }
        }
        // ContestoFile legacy (Moduli persistenti): ignorato — gli allegati sono per domanda.
        if (RimuoviVociEMessaggiSistemaInterni())
            SalvaConversazioneCorrente();
        // Backup fatto solo se collegato in DB (o banner già in chat).
        _pathBackupChatCorrente = string.IsNullOrWhiteSpace(dto?.PathBackupZip) ? null : dto.PathBackupZip;
        _backupFattoPerChatCorrente = dto?.BackupArchivioId > 0
            || HaMessaggioBackupInChat();
        RicostruisciStoricoApiDaPersistiti();
        RicostruisciScopeDialogoDaCronologia();
        MostraUltimoScambio();
    }

    /// <summary>Ripropone nella chat le transazioni sospese senza una voce utilizzabile.</summary>
    private void RecuperaTransazioniPatchDaDisco()
    {
        if (_solutionInfo?.SolutionDirectory is not { } root)
            return;

        try
        {
            foreach (var messaggio in _messaggiPersistiti.Where(m =>
                         m.Tipo is "patch_transazione" or "patch_transazione_recupero"))
            {
                if (GitPatchTransactionStore.LeggiDettagli(root, messaggio.FileCandidati)?.Stato == "Ripristinata")
                    messaggio.Tipo = "patch_transazione_ripristinata";
            }

            foreach (var transazione in GitPatchTransactionStore.TrovaDaRecuperare(root))
            {
                if (_messaggiPersistiti.Any(m => string.Equals(m.FileCandidati, transazione.Id, StringComparison.OrdinalIgnoreCase)))
                    continue;
                _messaggiPersistiti.Add(new MessaggioChatDto
                {
                    Id = "recupero_" + transazione.Id,
                    Autore = "assistente",
                    Testo = "Ho trovato una correzione in sospeso. Usa «Ripristina questa correzione» per annullarla.",
                    Tipo = "patch_transazione_recupero",
                    FileCandidati = transazione.Id
                });
            }
        }
        catch (IOException ex) { AggiungiLogServizio("Ricerca delle transazioni in sospeso: " + ex.Message); }
        catch (UnauthorizedAccessException ex) { AggiungiLogServizio("Ricerca delle transazioni in sospeso: " + ex.Message); }
    }

    private void AggiornaRichiestaUtenteInAttesaDaUltimoMessaggio()
    {
        ImpostaAzioneConfermaChat(AzioneConfermaChat.Nessuna);
        for (var i = _messaggiPersistiti.Count - 1; i >= 0; i--)
        {
            var messaggio = _messaggiPersistiti[i];
            if (messaggio == null)
                continue;
            if (messaggio.IsUser)
                return;
            if (SessioneModoChat.ContienePropostaPatch(messaggio.Testo))
            {
                if (_contestoUtente.Stato != StatoComunicazione.Modifica)
                {
                    AggiungiLogServizio("Patch proposta ma stato = " + _contestoUtente.EtichettaStato
                        + ". Passa a Modifica per confermare.");
                    ImpostaAzioneConfermaChat(AzioneConfermaChat.Nessuna);
                }
                else
                {
                    ImpostaAzioneConfermaChat(AzioneConfermaChat.ConfermaModifiche);
                }
            }
            else if (messaggio.Tipo == "patch_transazione"
                     && _solutionInfo?.SolutionDirectory is { } root
                     && GitPatchTransactionStore.LeggiDettagli(root, messaggio.FileCandidati)?.Stato is "Applicata" or "Test superato")
                ImpostaAzioneConfermaChat(AzioneConfermaChat.TestSuperato);
            else if (ChatLayerAI.Llm.ServizioAiAvvisi.ETimeout(messaggio.Testo))
                ImpostaAzioneConfermaChat(AzioneConfermaChat.Riprova);
            else if (SessioneModoChat.ERichiestaRispostaUtente(messaggio.Testo))
                ImpostaAzioneConfermaChat(AzioneConfermaChat.Continua);
            return;
        }
    }

    private void ImpostaAzioneConfermaChat(AzioneConfermaChat azione)
    {
        _azioneConfermaInAttesa = azione;
        _richiestaUtenteInAttesa = azione != AzioneConfermaChat.Nessuna;
    }

    private bool HaMessaggioBackupInChat()
    {
        foreach (var m in _messaggiPersistiti)
        {
            if (m != null && string.Equals(m.Tipo, "backup", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void RicostruisciScopeDialogoDaCronologia()
    {
        _dialogoScope.Azzera();
        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
            return;
        var fp = ChatCacheDialogoStore.FingerprintSolution(_solutionInfo);
        ChatCacheDialogoStore.Carica(_solutionInfo.SolutionPath, fp, _dialogoScope);
    }

    private void SalvaConversazioneCorrente()
    {
        if (_solutionInfo == null || string.IsNullOrWhiteSpace(_solutionInfo.SolutionPath))
            return;
        SessioneChatStore.Salva(
            _solutionInfo.SolutionPath,
            _messaggiPersistiti,
            _cronologia,
            null);
        ChatCacheDialogoStore.Salva(
            _solutionInfo.SolutionPath,
            ChatCacheDialogoStore.FingerprintSolution(_solutionInfo),
            _dialogoScope);
    }

    private const string DomandaSyncProgetto = "Aggiornamento PROGETTO.md";

    private static bool EDomandaSyncSistema(string? domanda)
    {
        var t = (domanda ?? "").Trim();
        if (t.Length == 0)
            return false;
        return string.Equals(t, DomandaSyncProgetto, StringComparison.OrdinalIgnoreCase)
               || t.StartsWith("Elaborazione analisi", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Domande di sync interne: solo log, mai cronologia/messaggi chat.</summary>
    private bool RimuoviVociEMessaggiSistemaInterni()
    {
        var cambiato = false;
        var voci = _cronologia.Where(c => c != null && EDomandaSyncSistema(c.Domanda)).ToList();
        foreach (var c in voci)
        {
            _cronologia.Remove(c);
            RimuoviMessaggiCollegatiAllaVoce(c.Id);
            cambiato = true;
        }
        var msgSistema = _messaggiPersistiti
            .Where(m => m != null && m.IsUser && EDomandaSyncSistema(m.Testo))
            .Select(m => m.Id)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToList();
        foreach (var id in msgSistema)
        {
            RimuoviMessaggiCollegatiAllaVoce(id!);
            cambiato = true;
        }
        return cambiato;
    }

    private void SvuotaConversazione_OnClick(object sender, RoutedEventArgs e)
    {
        // Svuota chat + Moduli del contesto (nuova chat senza focus precedente).
        EseguiSvuotaGenerale(archiviaInStorico: true, riapriSessioneArchivio: true, conservaModuli: false, pulisciLog: true);
        ImpostaStatus("Conversazione e Moduli svuotati; chat conservata nello Storico. L'input resta.", busy: false);
    }

    /// <summary>
    /// Svuota chat, storico API, elaborazione. Usato da Svuota e al cambio solution/cartella.
    /// Log: clear solo con <paramref name="pulisciLog"/> (Svuota / Pulisci log), non al cambio solution.
    /// </summary>
    private void EseguiSvuotaGenerale(
        bool archiviaInStorico, bool riapriSessioneArchivio, bool conservaModuli = false, bool pulisciLog = false)
    {
        try { _cts?.Cancel(); } catch { /* ignore */ }
        _cts = null;
        ResetStatoStreamChat();
        _invioInCorso = false;
        var infoUscita = _solutionInfo;
        if (archiviaInStorico && infoUscita != null && _messaggiPersistiti.Count > 0)
        {
            string? titolo = null;
            foreach (var c in _cronologia)
            {
                if (c != null && !string.IsNullOrWhiteSpace(c.Domanda))
                {
                    titolo = c.Domanda;
                    break;
                }
            }
            ChatSessioneArchivioStore.ChiudiESalva(
                infoUscita.SolutionPath ?? infoUscita.SolutionDirectory,
                _messaggiPersistiti,
                titolo);
        }
        _messaggiPersistiti.Clear();
        _allegatiModuliPerScambio.Clear();
        _cronologia.Clear();
        _elencoFileContesto.Clear();
        _focusConfermaPerScambio.Clear();
        if (!conservaModuli)
        {
            _allegati.Pulisci();
            AggiornaUiAllegati();
        }
        _storicoApi.Clear();
        _dialogoScope.Azzera();
        IdScambioVisibile = null;
        _pathBackupChatCorrente = null;
        _backupFattoPerChatCorrente = false;
        if (infoUscita != null && !string.IsNullOrWhiteSpace(infoUscita.SolutionPath))
            SessioneChatStore.AzzeraBackup(infoUscita.SolutionPath);
        _elaborazione.AzzeraTutto();
        AggiornaUiElaborazione();
        if (pulisciLog)
            PulisciLogServizio();
        NavigaChatHtml(ChatTranscriptHtml.DocumentoVuoto());
        try { SchedaSessioneRuntime.Azzera(infoUscita); }
        catch { /* non bloccare */ }
        if (infoUscita != null)
            SalvaConversazioneCorrente();
        if (riapriSessioneArchivio && infoUscita != null)
            ChatSessioneArchivioStore.AssicuraSessioneAperta(
                infoUscita.SolutionPath ?? infoUscita.SolutionDirectory);
        AggiornaAvvisoBackupHeader();
        ImpostaBottoniInvioAbilitati(!_offlineSolaLettura && !AvvioSessioneHost.AppBloccataSenzaLicenza);
    }

    /// <summary>Sblocca lo stream UI se rimasto appeso (causa tipica di «nessun risultato» al secondo invio).</summary>
    private void ResetStatoStreamChat()
    {
        _streamUiInCoda = false;
        _streamTestoPendente = null;
        _streamPrefissoTurno = "";
        _streamAgenteAccumulo = "";
        _streamLenApplicato = 0;
        _streamTestoGiaInUi = "";
        _noteAttivitaTurno = 0;
        _leggoBatchChat.Clear();
        _leggoBatchLiveAperto = false;
        _noteChatEmesso.Clear();
        _diarioElaborazione.Clear();
        _primoTokenUiSegnalato = false;
        _ultimoFlushStreamUtc = DateTime.MinValue;
        _htmlChatPending = null;
        _htmlChatInCoda = null;
        _chatNavigazioneInCorso = false;
    }

    private static bool WorkspaceDiverso(SolutionInfo? attuale, string nuovoPercorso)
    {
        if (attuale == null || string.IsNullOrWhiteSpace(nuovoPercorso))
            return true;
        try
        {
            var a = Path.GetFullPath(attuale.SolutionPath ?? attuale.SolutionDirectory ?? "");
            var b = Path.GetFullPath(nuovoPercorso);
            return !string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    /// <summary>True se il path è sotto la directory della soluzione/cartella aperta.</summary>
    private bool EPathNellaSoluzione(string? path)
    {
        var radice = _solutionInfo?.SolutionDirectory;
        if (string.IsNullOrWhiteSpace(radice) || string.IsNullOrWhiteSpace(path))
            return false;
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(radice);
            if (!root.EndsWith(Path.DirectorySeparatorChar.ToString())
                && !root.EndsWith(Path.AltDirectorySeparatorChar.ToString()))
                root += Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(full.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>.sln/.slnx → directory soluzione (perimetro intera area).</summary>
    private string? NormalizzaPercorsoModuloContesto(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        string full;
        try { full = Path.GetFullPath(path.Trim()); }
        catch { return null; }
        if (Directory.Exists(full))
            return full;
        if (!File.Exists(full))
            return null;
        var ext = Path.GetExtension(full) ?? "";
        if (ext.Equals(".sln", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            if (_solutionInfo != null && !string.IsNullOrWhiteSpace(_solutionInfo.SolutionDirectory)
                && Directory.Exists(_solutionInfo.SolutionDirectory))
                return Path.GetFullPath(_solutionInfo.SolutionDirectory);
            var dir = Path.GetDirectoryName(full);
            return string.IsNullOrWhiteSpace(dir) ? null : Path.GetFullPath(dir);
        }
        return full;
    }

    /// <summary>Allega path alla domanda in corso (chip sull'input). eAllegato ignorato (compat call-site).</summary>
    internal int AggiungiFileDiContesto(IEnumerable<string>? paths, bool eAllegato)
    {
        _ = eAllegato;
        if (paths == null)
            return 0;
        var ammessi = new List<string>();
        var rifiutati = 0;
        foreach (var p in paths)
        {
            var full = NormalizzaPercorsoModuloContesto(p);
            if (string.IsNullOrWhiteSpace(full))
                continue;
            var eCartella = Directory.Exists(full);
            var eFile = File.Exists(full);
            if (!eCartella && !eFile)
                continue;
            if (!EPathNellaSoluzione(full)
                || (eFile && SecretRedactor.EFileSensibile(full))
                || (eFile && !FileSorgente.EAmmessoInAnalisi(full)))
            {
                rifiutati++;
                continue;
            }
            ammessi.Add(full!);
        }
        var aggiunti = _allegati.AggiungiPercorsi(ammessi, EtichettaModuloContesto);
        if (aggiunti > 0)
            AggiornaUiAllegati();
        if (rifiutati > 0 && aggiunti == 0)
            ImpostaStatus("Allegati: solo cartelle/progetti/sorgenti tipici della solution.");
        else if (rifiutati > 0)
            ImpostaStatus("Allegati " + aggiunti + "; " + rifiutati + " esclusi (fuori solution o non sorgenti).");
        return aggiunti;
    }

    internal static string EtichettaModuloContesto(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";
        string full;
        try { full = Path.GetFullPath(path); }
        catch { full = path; }
        if (Directory.Exists(full))
        {
            var n = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(n) ? full : n + "/";
        }
        if (File.Exists(full) && FileSorgente.EFileProgetto(Path.GetExtension(full)))
            return (Path.GetFileNameWithoutExtension(full) ?? Path.GetFileName(full) ?? full) + "/";
        return Path.GetFileName(full) ?? full;
    }

    private bool RimuoviFileDiContesto(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        string full;
        try { full = Path.GetFullPath(path); }
        catch { full = path!; }
        ChatAllegato? trovato = null;
        foreach (var v in _allegati.Voci)
        {
            if (v == null || string.IsNullOrWhiteSpace(v.Percorso))
                continue;
            if (string.Equals(SafeFullPath(v.Percorso), full, StringComparison.OrdinalIgnoreCase))
            {
                trovato = v;
                break;
            }
        }
        if (trovato == null)
            return false;
        _allegati.Rimuovi(trovato);
        AggiornaUiAllegati();
        return true;
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    /// <summary>Path sotto la soluzione → allegato della domanda in corso.</summary>
    private void AggiungiPathSoloSeContestoSoluzione(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        var norm = NormalizzaPercorsoModuloContesto(path);
        if (string.IsNullOrWhiteSpace(norm) || !EPathNellaSoluzione(norm)
            || (File.Exists(norm) && SecretRedactor.EFileSensibile(norm)))
        {
            ImpostaStatus("In allegato solo elementi della soluzione aperta.");
            return;
        }
        var n = AggiungiFileDiContesto(new[] { path! }, eAllegato: false);
        var nome = EtichettaModuloContesto(norm!);
        ImpostaStatus(n > 0
            ? "Allegato alla domanda: " + nome
            : "Già allegato: " + nome);
    }

    /// <summary>Elimina lo ZIP legato a questa chat (se creato col Backup), dopo modifica sorgenti.</summary>
    internal void EliminaBackupChatCorrenteSePresente()
    {
        var path = _pathBackupChatCorrente;
        if (string.IsNullOrWhiteSpace(path))
            return;
        _pathBackupChatCorrente = null;
        if (WorkspaceBackupStore.Elimina(path))
        {
            AggiungiLogServizio("Backup chat eliminato dopo modifica sorgenti: " + path);
            AggiornaAvvisoBackupHeader();
        }
    }

    private List<string> PercorsiFileContestoCorrenti() =>
        _allegati.PercorsiPath().ToList();

    /// <summary>Cartelle e progetti → perimetro; altri file → prioritari.</summary>
    private static void SeparaContestoFileECartelle(
        IEnumerable<string> percorsi,
        out List<string> file,
        out List<string> cartelle)
    {
        file = new List<string>();
        cartelle = new List<string>();
        foreach (var p in percorsi)
        {
            if (string.IsNullOrWhiteSpace(p))
                continue;
            string full;
            try { full = Path.GetFullPath(p); }
            catch { continue; }
            if (Directory.Exists(full))
                cartelle.Add(full);
            else if (File.Exists(full))
            {
                if (FileSorgente.EFileProgetto(Path.GetExtension(full)))
                    cartelle.Add(full);
                else
                    file.Add(full);
            }
        }
    }

}
