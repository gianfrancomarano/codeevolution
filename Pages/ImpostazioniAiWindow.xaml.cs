using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AgentAiHelper;
using AgentAiHelper.Interni;
using AgentAiHelper.Models;
using AgentAiHelper.Services;
using AgentAiHelper.Wpf;

namespace CodeMasterAI.Pages;

public partial class ImpostazioniAiWindow : Window
{
    private static readonly string[] PresetPrestazioni = { "Bilanciato", "Reattivo", "Qualita" };

    private readonly ConsultaAiPreferenzeHostCallbacks? _callbacks;
    private readonly bool _soloCloud;
    private bool _inizializzazione;
    private ProviderCloudPreset? _presetCorrente;
    /// <summary>Modelli extra da Connetti (sessione finestra), uniti al popup completamento.</summary>
    private readonly List<string> _modelliExtraVerifica = new List<string>();

    private ImpostazioniAiWindow(ConsultaAiPreferenzeHostCallbacks? callbacks, bool soloCloud)
    {
        _callbacks = callbacks;
        _soloCloud = soloCloud;
        InitializeComponent();
        if (_soloCloud && TabModelloLocaleGguf != null)
            TabImpostazioni.Items.Remove(TabModelloLocaleGguf);
        if (_callbacks?.CaricaPromptUtente == null || _callbacks.SalvaPromptUtente == null)
        {
            if (TabPromptUtente != null)
                TabImpostazioni.Items.Remove(TabPromptUtente);
        }
        else if (TabPromptUtente != null)
            TabPromptUtente.Visibility = Visibility.Visible;
        ComboProviderType.ItemsSource = ServizioCatalogoProviderCloudConsultaAi.ElencoPreset();
        ComboPresetPrestazioni.ItemsSource = PresetPrestazioni;
        // Il servizio cloud non ha più un interruttore manuale: lo stato si aggiorna dai campi.
        CampoBaseUrl.TextChanged += CampoConfigCloud_Changed;
        CampoModelId.TextChanged += CampoModelId_TextChanged;
        CampoApiKey.PasswordChanged += CampoConfigCloud_Changed;
    }

    /// <param name="soloCloud">
    /// true = nasconde il tab modelli GGUF locali (host solo API online, es. CodeMasterAI).
    /// </param>
    public static bool? MostraDialogo(
        Window? owner,
        ConsultaAiPreferenzeHostCallbacks? callbacks = null,
        bool soloCloud = false,
        bool apriTabPrompt = false)
    {
        var finestra = new ImpostazioniAiWindow(callbacks, soloCloud) { Owner = owner };
        finestra.CaricaCampi();
        if (apriTabPrompt
            && finestra.TabPromptUtente != null
            && finestra.TabImpostazioni != null
            && finestra.TabImpostazioni.Items.Contains(finestra.TabPromptUtente))
        {
            finestra.TabImpostazioni.SelectedItem = finestra.TabPromptUtente;
            finestra.CampoPromptUtente?.Focus();
        }
        return finestra.ShowDialog();
    }

    private void CaricaCampi()
    {
        _inizializzazione = true;
        var dto = _callbacks?.Carica?.Invoke() ?? new ConsultaAiPreferenzeDto
        {
            UsaServizioPersonalizzato = ConsultaAiHostBootstrap.Settings.UseCustomConsultaAi,
            Servizio = ConsultaAiHostBootstrap.Settings.UserConfig
                ?? ConsultaAiDefaultsDaRisorse.CreaConfigPredefinita()
        };

        var s = dto.Servizio;

        var preset = ServizioCatalogoProviderCloudConsultaAi.TrovaPerTipo(s.ProviderType)
                     ?? ServizioCatalogoProviderCloudConsultaAi.PresetPredefinito();
        ComboProviderType.SelectedItem = ServizioCatalogoProviderCloudConsultaAi.ElencoPreset()
            .FirstOrDefault(p => string.Equals(p.ProviderType, preset.ProviderType, StringComparison.OrdinalIgnoreCase))
            ?? ServizioCatalogoProviderCloudConsultaAi.PresetPredefinito();

        if (string.IsNullOrWhiteSpace(s.BaseUrl) && string.IsNullOrWhiteSpace(s.ModelId))
            ServizioCatalogoProviderCloudConsultaAi.ApplicaPresetSuConfig(s, preset, sovrascriviUrlEModello: true);

        CampoBaseUrl.Text = s.BaseUrl;
        CampoModelId.Text = s.ModelId;
        CampoApiKey.Password = s.ApiKey;
        SliderTemperature.Value = LimitaIntervallo.Float(s.Temperature, 0f, 1f);
        RunTemperatureValore.Text = SliderTemperature.Value.ToString("0.0");
        CampoTimeoutSeconds.Text = s.TimeoutSeconds > 0 ? s.TimeoutSeconds.ToString() : "120";
        CampoMaxTokens.Text = s.MaxTokens is > 0 ? s.MaxTokens.Value.ToString() : string.Empty;
        if (CampoContextWindowTokens != null)
            CampoContextWindowTokens.Text = s.ContextWindowTokens is > 0
                ? s.ContextWindowTokens.Value.ToString()
                : string.Empty;
        CampoCustomHeaders.Text = s.CustomHeaders ?? string.Empty;
        ComboPresetPrestazioni.SelectedItem = PresetPrestazioni.FirstOrDefault(p =>
            string.Equals(p, s.PresetPrestazioni, StringComparison.OrdinalIgnoreCase)) ?? "Bilanciato";
        CampoLocalGpuLayerCountOverride.Text = s.LocalGpuLayerCountOverride?.ToString() ?? string.Empty;
        CampoLocalContextMinTokensOverride.Text = s.LocalContextMinTokensOverride?.ToString() ?? string.Empty;
        CampoLocalContextHeadroomTokensOverride.Text = s.LocalContextHeadroomTokensOverride?.ToString() ?? string.Empty;
        CheckMostraMetricheChat.IsChecked = s.MostraMetricheChat;
        CampoLocalServerPort.Text = ConsultaAiHostBootstrap.Settings.LocalServerPort.ToString();
        var fallback = ConsultaAiHostBootstrap.Settings.LocalServerPortFallback;
        TestoLocalServerFallback.Text = fallback is { Count: > 0 }
            ? "Alternative se occupata: " + string.Join(", ", fallback)
            : "Nessuna porta alternativa configurata.";
        CaricaTabPromptUtente();
        AggiornaIndicatoreGpu();
        AggiornaUiPreset();
        _inizializzazione = false;
        AggiornaStatoServizioCloud();
    }

    private void CaricaTabPromptUtente()
    {
        if (CampoPromptUtente == null || TabPromptUtente == null
            || _callbacks?.CaricaPromptUtente == null)
            return;
        var modificabile = _callbacks.PromptUtenteModificabile?.Invoke() ?? true;
        CampoPromptUtente.Text = _callbacks.CaricaPromptUtente() ?? "";
        CampoPromptUtente.IsEnabled = modificabile;
        if (TestoAvvisoPromptUtente != null)
        {
            TestoAvvisoPromptUtente.Text = string.IsNullOrWhiteSpace(_callbacks.MessaggioPromptUtente)
                ? (modificabile
                    ? "Scrivi qui le preferenze di questa soluzione, poi Salva. Restano sotto le regole di prodotto e i limiti della modalità (Preferenze)."
                    : "Apri una soluzione per modificare le istruzioni in Prompt soluzione.")
                : _callbacks.MessaggioPromptUtente!;
        }
        if (BtnMostraEsempioPrompt != null)
        {
            var haEsempio = _callbacks.EsempioPromptUtente != null;
            BtnMostraEsempioPrompt.Visibility = haEsempio ? Visibility.Visible : Visibility.Collapsed;
            BtnMostraEsempioPrompt.IsEnabled = modificabile && haEsempio;
        }
    }

    private void MostraEsempioPrompt_OnClick(object sender, RoutedEventArgs e)
    {
        var testo = _callbacks?.EsempioPromptUtente?.Invoke();
        if (string.IsNullOrWhiteSpace(testo))
            return;
        var dlg = new EsempioPromptWindow(testo!) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.UsaNelCampo && CampoPromptUtente != null)
        {
            if (!string.IsNullOrWhiteSpace(CampoPromptUtente.Text))
            {
                var ok = MessageBox.Show(this,
                    "Il campo Prompt soluzione non è vuoto. Sostituirlo con l'esempio?",
                    "Usa esempio",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (ok != MessageBoxResult.Yes)
                    return;
            }
            CampoPromptUtente.Text = dlg.TestoEsempio;
        }
    }

    private void AggiornaIndicatoreGpu()
    {
        if (ServizioRilevamentoGpu.GpuNvidiaCudaDisponibile())
        {
            BannerStatoGpu.Background = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
            TestoStatoGpu.Text = "Acceleratore grafico disponibile: i modelli locali useranno la massima velocità (GPU).";
            TestoAvvisoGpu.Visibility = Visibility.Collapsed;
        }
        else
        {
            BannerStatoGpu.Background = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
            TestoStatoGpu.Text = "Acceleratore grafico non disponibile: i modelli locali useranno solo il processore.";
            TestoAvvisoGpu.Visibility = Visibility.Visible;
        }
    }

    private void CampoConfigCloud_Changed(object sender, RoutedEventArgs e) =>
        AggiornaStatoServizioCloud();

    /// <summary>
    /// Il servizio cloud non ha più un interruttore manuale: è attivo solo con configurazione
    /// completa/valida e PC collegato a internet. Il riquadro mostra lo stato corrente.
    /// </summary>
    private void AggiornaStatoServizioCloud()
    {
        if (TestoStatoServizioCloud == null)
            return;

        var config = CreaConfigCloudDaiCampi();
        if (!ServizioValidazioneConfigConsultaAi.ConfigurazioneCloudCompleta(config))
        {
            TestoStatoServizioCloud.Text =
                "Inserisci URL e nome modello. Con «Connetti» scarichi i modelli dall'URL e controlli se il servizio risponde.";
            return;
        }

        var localeLan = ServizioValidazioneConfigConsultaAi.EProviderLocaleOLan(config.ProviderType);
        TestoStatoServizioCloud.Text = localeLan
            ? "Parametri accettati (Ollama o OmniRouter in rete locale). «Connetti» elenca i modelli. Chiave API non obbligatoria."
            : "Parametri accettati. «Connetti» elenca i modelli. Al salvataggio la chat userà questi valori.";
    }

    private ConsultaAiConfig CreaConfigCloudDaiCampi()
    {
        var preset = ComboProviderType.SelectedItem as ProviderCloudPreset
                     ?? ServizioCatalogoProviderCloudConsultaAi.PresetPredefinito();
        return new ConsultaAiConfig
        {
            ProviderType = preset.ProviderType,
            BaseUrl = CampoBaseUrl.Text.Trim(),
            ModelId = CampoModelId.Text.Trim(),
            ApiKey = CampoApiKey.Password.Trim()
        };
    }

    private void ComboProviderType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_inizializzazione)
            return;

        if (ComboProviderType.SelectedItem is not ProviderCloudPreset nuovo)
            return;

        var vecchio = _presetCorrente;
        _presetCorrente = nuovo;

        var urlDiverso = !string.IsNullOrWhiteSpace(CampoBaseUrl.Text)
                         && !ServizioCatalogoProviderCloudConsultaAi.HostBaseUrlCorrispondePreset(CampoBaseUrl.Text, nuovo)
                         && !nuovo.ConsenteUrlPersonalizzato;
        var modelloCompilato = !string.IsNullOrWhiteSpace(CampoModelId.Text);

        if (vecchio != null
            && !string.Equals(vecchio.ProviderType, nuovo.ProviderType, StringComparison.OrdinalIgnoreCase)
            && (urlDiverso || modelloCompilato))
        {
            var conferma = MessageBox.Show(
                this,
                "Applicare URL e modello predefiniti per il servizio selezionato? I valori attuali verranno sostituiti.",
                "Cambia servizio",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (conferma != MessageBoxResult.Yes)
            {
                _inizializzazione = true;
                ComboProviderType.SelectedItem = vecchio;
                _presetCorrente = vecchio;
                _inizializzazione = false;
                return;
            }
        }

        ApplicaPresetUi(nuovo, forzaUrlEModello: true);
        AggiornaUiPreset();
        ChiudiPopupSuggerimentiModello();
    }

    private void ApplicaPresetUi(ProviderCloudPreset preset, bool forzaUrlEModello)
    {
        if (forzaUrlEModello || string.IsNullOrWhiteSpace(CampoBaseUrl.Text))
            CampoBaseUrl.Text = preset.BaseUrlDefault;

        if (preset.ModelliSuggeriti.Count > 0
            && (forzaUrlEModello || string.IsNullOrWhiteSpace(CampoModelId.Text)))
            CampoModelId.Text = preset.ModelliSuggeriti[0];

        if (string.Equals(preset.ProviderType, ServizioCatalogoProviderCloudConsultaAi.TipoAnthropic, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(CampoMaxTokens.Text))
            CampoMaxTokens.Text = "8192";

        // URL sempre editabile (incolla Ctrl+V): Ollama/OmniRouter in LAN e override cloud.
        CampoBaseUrl.IsReadOnly = false;
        CampoBaseUrl.IsEnabled = true;
    }

    private void AggiornaUiPreset()
    {
        _presetCorrente = ComboProviderType.SelectedItem as ProviderCloudPreset
                          ?? ServizioCatalogoProviderCloudConsultaAi.PresetPredefinito();

        CampoModelId.IsReadOnly = false;
        CampoBaseUrl.IsReadOnly = false;
        CampoBaseUrl.IsEnabled = true;
        CampoBaseUrl.Tag = string.IsNullOrWhiteSpace(_presetCorrente.BaseUrlDefault)
            ? "Incolla URL (es. http://192.168.x.x:11434/v1)"
            : _presetCorrente.BaseUrlDefault;
        CampoModelId.Tag = _presetCorrente.ModelliSuggeriti.Count > 0
            ? _presetCorrente.ModelliSuggeriti[0]
            : "nome modello del provider";
    }

    private void CampoModelId_TextChanged(object sender, TextChangedEventArgs e)
    {
        AggiornaStatoServizioCloud();
        AggiornaPopupSuggerimentiModello();
    }

    private void CampoModelId_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        AggiornaPopupSuggerimentiModello();

    private void CampoModelId_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!CampoModelId.IsKeyboardFocusWithin
                && (ListaSuggerimentiModello == null || !ListaSuggerimentiModello.IsKeyboardFocusWithin))
                ChiudiPopupSuggerimentiModello();
        }));
    }

    private void CampoModelId_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (PopupSuggerimentiModello == null || !PopupSuggerimentiModello.IsOpen)
            return;
        if (e.Key == Key.Escape)
        {
            ChiudiPopupSuggerimentiModello();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Down)
        {
            if (ListaSuggerimentiModello.Items.Count == 0)
                return;
            ListaSuggerimentiModello.Focus();
            if (ListaSuggerimentiModello.SelectedIndex < 0)
                ListaSuggerimentiModello.SelectedIndex = 0;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && ListaSuggerimentiModello.SelectedItem is string scelto)
        {
            ApplicaSuggerimentoModello(scelto);
            e.Handled = true;
        }
    }

    private void ListaSuggerimentiModello_PreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var item = ItemsControl.ContainerFromElement(
            ListaSuggerimentiModello, e.OriginalSource as DependencyObject) as ListBoxItem;
        if (item?.Content is string scelto)
            ApplicaSuggerimentoModello(scelto);
    }

    private List<string> ElencoSuggerimentiModelloCompleto()
    {
        var baseLista = _presetCorrente?.ModelliSuggeriti ?? (IReadOnlyList<string>)Array.Empty<string>();
        return baseLista
            .Concat(_modelliExtraVerifica)
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void AggiornaPopupSuggerimentiModello()
    {
        if (_inizializzazione || PopupSuggerimentiModello == null || ListaSuggerimentiModello == null)
            return;
        if (!CampoModelId.IsKeyboardFocusWithin)
        {
            ChiudiPopupSuggerimentiModello();
            return;
        }
        var suggeriti = ElencoSuggerimentiModelloCompleto();
        if (suggeriti.Count == 0)
        {
            ChiudiPopupSuggerimentiModello();
            return;
        }
        var testo = (CampoModelId.Text ?? "").Trim();
        IList<string> filtrati;
        if (string.IsNullOrEmpty(testo))
            filtrati = suggeriti;
        else
            filtrati = suggeriti
                .Where(m => m.IndexOf(testo, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
        if (filtrati.Count == 0
            || (filtrati.Count == 1
                && string.Equals(filtrati[0], testo, StringComparison.OrdinalIgnoreCase)))
        {
            ChiudiPopupSuggerimentiModello();
            return;
        }
        ListaSuggerimentiModello.ItemsSource = filtrati;
        PopupSuggerimentiModello.IsOpen = true;
    }

    /// <summary>Apre il popup con tutti i suggerimenti (Connetti / pulsante ▼).</summary>
    private void MostraTuttiSuggerimentiModello()
    {
        if (PopupSuggerimentiModello == null || ListaSuggerimentiModello == null)
            return;
        var suggeriti = ElencoSuggerimentiModelloCompleto();
        if (suggeriti.Count == 0)
        {
            ChiudiPopupSuggerimentiModello();
            return;
        }
        ListaSuggerimentiModello.ItemsSource = suggeriti;
        PopupSuggerimentiModello.IsOpen = true;
        CampoModelId.Focus();
    }

    private void PulsanteElencoModelli_Click(object sender, RoutedEventArgs e)
    {
        if (PopupSuggerimentiModello != null && PopupSuggerimentiModello.IsOpen)
        {
            ChiudiPopupSuggerimentiModello();
            return;
        }
        MostraTuttiSuggerimentiModello();
    }

    private async void PulsanteConnetti_Click(object sender, RoutedEventArgs e)
    {
        var url = (CampoBaseUrl.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            MessageBox.Show(this,
                "Inserisci l'indirizzo servizio (URL) prima di Connetti.",
                "Connetti", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        PulsanteConnetti.IsEnabled = false;
        var testoPrima = TestoStatoServizioCloud?.Text;
        if (TestoStatoServizioCloud != null)
            TestoStatoServizioCloud.Text = "Connessione in corso: scarico l'elenco modelli…";
        try
        {
            var cfg = CreaConfigCloudDaiCampi();
            int.TryParse((CampoTimeoutSeconds.Text ?? "").Trim(), out var timeout);
            cfg.TimeoutSeconds = timeout > 0 ? timeout : 120;
            cfg.CustomHeaders = CampoCustomHeaders.Text ?? "";
            if (string.IsNullOrWhiteSpace(cfg.ModelId))
                cfg.ModelId = "—";
            var modelli = await ServizioVerificaServizioConsultaAi.ElencaModelliAsync(cfg)
                .ConfigureAwait(true);
            if (modelli.Count == 0)
            {
                if (TestoStatoServizioCloud != null)
                    TestoStatoServizioCloud.Text =
                        "Nessun modello restituito da /models. Controlla URL e chiave.";
                MessageBox.Show(this,
                    "Il servizio non ha restituito modelli (GET …/models). Controlla URL e chiave API.",
                    "Connetti", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            AggiungiModelliExtraDaVerifica(modelli);
            if (TestoStatoServizioCloud != null)
                TestoStatoServizioCloud.Text =
                    "Connesso: " + modelli.Count + " modelli disponibili. Scegline uno dal campo Nome modello (▼).";
            MostraTuttiSuggerimentiModello();
        }
        catch (Exception ex)
        {
            if (TestoStatoServizioCloud != null)
                TestoStatoServizioCloud.Text = testoPrima ?? "";
            MessageBox.Show(this,
                "Connessione non riuscita: " + ex.Message,
                "Connetti", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            PulsanteConnetti.IsEnabled = true;
        }
    }

    private void AggiungiModelliExtraDaVerifica(IEnumerable<string>? modelli)
    {
        if (modelli == null)
            return;
        foreach (var m in modelli)
        {
            var t = (m ?? "").Trim();
            if (t.Length == 0)
                continue;
            if (_modelliExtraVerifica.Exists(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase)))
                continue;
            _modelliExtraVerifica.Add(t);
        }
    }

    private void ApplicaSuggerimentoModello(string modello)
    {
        if (string.IsNullOrWhiteSpace(modello))
            return;
        CampoModelId.Text = modello;
        CampoModelId.CaretIndex = CampoModelId.Text.Length;
        ChiudiPopupSuggerimentiModello();
        CampoModelId.Focus();
        AggiornaStatoServizioCloud();
    }

    private void ChiudiPopupSuggerimentiModello()
    {
        if (PopupSuggerimentiModello != null)
            PopupSuggerimentiModello.IsOpen = false;
    }

    private void SliderTemperature_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RunTemperatureValore != null)
            RunTemperatureValore.Text = SliderTemperature.Value.ToString("0.0");
    }

    private void ComboPresetPrestazioni_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_inizializzazione)
            return;

        if (ComboPresetPrestazioni.SelectedItem is string preset)
            ApplicaPreset(preset);
    }

    private void ApplicaPreset(string preset)
    {
        var gpuLayers = ServizioRilevamentoGpu.GpuNvidiaCudaDisponibile() ? "999" : "0";
        CampoLocalGpuLayerCountOverride.Text = gpuLayers;

        switch (preset)
        {
            case "Reattivo":
                CampoLocalContextMinTokensOverride.Text = "2048";
                CampoLocalContextHeadroomTokensOverride.Text = "512";
                CampoMaxTokens.Text = "384";
                break;
            case "Qualita":
                CampoLocalContextMinTokensOverride.Text = "4096";
                CampoLocalContextHeadroomTokensOverride.Text = "1024";
                CampoMaxTokens.Text = "768";
                break;
            default:
                CampoLocalContextMinTokensOverride.Text = "2048";
                CampoLocalContextHeadroomTokensOverride.Text = "1024";
                CampoMaxTokens.Text = "512";
                break;
        }
    }

    private void PulsanteAnnulla_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void PulsanteSalva_Click(object sender, RoutedEventArgs e)
    {
        var preset = ComboProviderType.SelectedItem as ProviderCloudPreset
                     ?? ServizioCatalogoProviderCloudConsultaAi.PresetPredefinito();
        var providerType = preset.ProviderType;

        if (!int.TryParse(CampoTimeoutSeconds.Text.Trim(), out var timeout) || timeout is < 10 or > 600)
        {
            MessageBox.Show(this, "Timeout: intero tra 10 e 600.", "Validazione",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        int? maxTokens = null;
        var maxTokensText = CampoMaxTokens.Text.Trim();
        if (!string.IsNullOrWhiteSpace(maxTokensText))
        {
            if (!int.TryParse(maxTokensText, out var parsedMaxTokens) || parsedMaxTokens < 1)
            {
                MessageBox.Show(this, "Lunghezza massima risposta: intero maggiore di 0 (oppure vuoto).", "Validazione",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            maxTokens = parsedMaxTokens;
        }

        int? contextWindowTokens = null;
        var contextWindowText = CampoContextWindowTokens?.Text?.Trim() ?? "";
        if (!string.IsNullOrWhiteSpace(contextWindowText))
        {
            if (!int.TryParse(contextWindowText, out var parsedCw) || parsedCw < 2048 || parsedCw > 1048576)
            {
                MessageBox.Show(this, "Finestra contesto: intero tra 2048 e 1048576 (oppure vuoto = 32768).", "Validazione",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            contextWindowTokens = parsedCw;
        }

        int? localGpuLayersOverride = null;
        int? localContextMinOverride = null;
        int? localContextHeadroomOverride = null;
        var presetPrestazioni = "Bilanciato";
        var localServerPort = ConsultaAiHostBootstrap.Settings.LocalServerPort;
        if (!_soloCloud)
        {
            if (!TryParseInteroOpzionale(CampoLocalGpuLayerCountOverride.Text, 0, 999, out localGpuLayersOverride))
            {
                MessageBox.Show(this, "Uso GPU locale: intero tra 0 e 999 (oppure vuoto).", "Validazione",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!TryParseInteroOpzionale(CampoLocalContextMinTokensOverride.Text, 512, 131072, out localContextMinOverride))
            {
                MessageBox.Show(this, "Memoria minima contesto: intero tra 512 e 131072 (oppure vuoto).", "Validazione",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!TryParseInteroOpzionale(CampoLocalContextHeadroomTokensOverride.Text, 128, 32768, out localContextHeadroomOverride))
            {
                MessageBox.Show(this, "Margine contesto: intero tra 128 e 32768 (oppure vuoto).", "Validazione",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!int.TryParse(CampoLocalServerPort.Text.Trim(), out localServerPort) || localServerPort is < 1024 or > 65535)
            {
                MessageBox.Show(this, "Porta servizio locale GGUF: intero tra 1024 e 65535.", "Validazione",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            presetPrestazioni = ComboPresetPrestazioni.SelectedItem as string ?? "Bilanciato";
        }

        var configBozza = new ConsultaAiConfig
        {
            ProviderType = providerType,
            BaseUrl = CampoBaseUrl.Text.Trim(),
            ModelId = CampoModelId.Text.Trim(),
            ApiKey = CampoApiKey.Password.Trim(),
            Temperature = (float)SliderTemperature.Value,
            TimeoutSeconds = timeout,
            MaxTokens = maxTokens,
            ContextWindowTokens = contextWindowTokens,
            CustomHeaders = string.IsNullOrWhiteSpace(CampoCustomHeaders.Text.Trim())
                ? null
                : CampoCustomHeaders.Text.Trim(),
            LocalGpuLayerCountOverride = localGpuLayersOverride,
            LocalContextMinTokensOverride = localContextMinOverride,
            LocalContextHeadroomTokensOverride = localContextHeadroomOverride,
            PresetPrestazioni = presetPrestazioni,
            MostraMetricheChat = CheckMostraMetricheChat.IsChecked == true
        };

        // Config host attiva = URL+modello completi → ha precedenza su SoftStore.
        var servizioConfigurato = ServizioValidazioneConfigConsultaAi.ConfigurazioneCloudCompleta(configBozza);

        if (string.Equals(providerType, ServizioCatalogoProviderCloudConsultaAi.TipoAnthropic, StringComparison.OrdinalIgnoreCase)
            && servizioConfigurato
            && configBozza.MaxTokens is null or <= 0)
            configBozza.MaxTokens = 8192;

        var errori = ServizioValidazioneConfigConsultaAi.ValidaServizioCloud(configBozza, servizioConfigurato);
        if (errori.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine, errori), "Validazione",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dto = new ConsultaAiPreferenzeDto
        {
            UsaServizioPersonalizzato = servizioConfigurato,
            Servizio = configBozza
        };

        _callbacks?.Salva?.Invoke(dto);

        if (_callbacks?.SalvaPromptUtente != null
            && (_callbacks.PromptUtenteModificabile?.Invoke() ?? true)
            && CampoPromptUtente != null)
            _callbacks.SalvaPromptUtente(CampoPromptUtente.Text ?? "");

        ConsultaAiHostBootstrap.Settings.UseCustomConsultaAi = servizioConfigurato;
        ConsultaAiHostBootstrap.Settings.UserConfig = dto.Servizio;
        if (!_soloCloud)
            ConsultaAiHostBootstrap.Settings.LocalServerPort = localServerPort;

        DialogResult = true;
        Close();
    }

    private static bool TryParseInteroOpzionale(string? text, int min, int max, out int? value)
    {
        value = null;
        var t = text?.Trim();
        if (string.IsNullOrWhiteSpace(t))
            return true;

        if (!int.TryParse(t, out var parsed))
            return false;
        if (parsed < min || parsed > max)
            return false;

        value = parsed;
        return true;
    }
}

