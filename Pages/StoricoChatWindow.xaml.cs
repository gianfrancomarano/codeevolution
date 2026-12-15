using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace CodeMasterAI.Pages;

public partial class StoricoChatWindow : Window
{
    private readonly string _percorsoSoluzione;
    private readonly DateTime? _filtraGiornoLocale;
    private SessioneArchivioDto? _selezionata;
    private bool _haRegistroSelezionata;
    private bool _webviewPronto;
    private string _htmlCorrente = ChatTranscriptHtml.DocumentoVuoto();
    private string? _cartellaWebView;

    public StoricoChatWindow(string percorsoSoluzione, DateTime? filtraGiornoLocale = null)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _percorsoSoluzione = percorsoSoluzione ?? "";
        _filtraGiornoLocale = filtraGiornoLocale;
        DpSoglia.SelectedDate = DateTime.Today.AddDays(-30);
        if (filtraGiornoLocale.HasValue)
            Title = "Storico del " + filtraGiornoLocale.Value.ToString("dd/MM/yyyy") + " — CodeMasterAI";
        RicaricaLista();
    }

    private async void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _cartellaWebView = Path.Combine(AppPaths.WebView2UserDataFolder, "storico");
            Directory.CreateDirectory(_cartellaWebView);
            var env = await CoreWebView2Environment.CreateAsync(null, _cartellaWebView).ConfigureAwait(true);
            await VistaChat.EnsureCoreWebView2Async(env).ConfigureAwait(true);
            var core = VistaChat.CoreWebView2;
            if (core == null)
                return;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.WebMessageReceived -= VistaChat_WebMessageReceived;
            core.WebMessageReceived += VistaChat_WebMessageReceived;
            _webviewPronto = true;
            MostraHtmlCorrente();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "WebView2 non disponibile per l’anteprima chat nello Storico.\n" + ex.Message,
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void VistaChat_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString() ?? "");
            if (!doc.RootElement.TryGetProperty("t", out var t))
                return;
            if (t.GetString() != "mermaid_preview")
                return;
            var src = doc.RootElement.TryGetProperty("src", out var srcEl) ? srcEl.GetString() : null;
            var tipoGrafico = doc.RootElement.TryGetProperty("tipo", out var tipoEl) ? tipoEl.GetString() : null;
            Dispatcher.BeginInvoke(new Action(() => AnteprimaMermaidWindow.ApriDaSorgente(this, src, tipoGrafico)));
        }
        catch
        {
            // messaggio non pertinente
        }
    }

    private void RicaricaLista()
    {
        var elenco = ChatSessioneArchivioStore.ElencaArchiviate(_percorsoSoluzione, _filtraGiornoLocale).ToList();
        foreach (var s in elenco)
        {
            var n = LogServizioArchivioStore.ContaRighePerChat(s.Id);
            s.EtichettaRegistro = n > 0
                ? "Con registro (" + n + " righe)"
                : "Senza registro";
        }

        ListaSessioni.ItemsSource = elenco;
        if (elenco.Count > 0)
        {
            MostraListaVuota(false);
            ListaSessioni.SelectedIndex = 0;
        }
        else
        {
            ListaSessioni.SelectedIndex = -1;
            MostraDettaglio(null);
            MostraListaVuota(true);
        }
    }

    private void MostraListaVuota(bool vuota)
    {
        TxtListaVuota.Visibility = vuota ? Visibility.Visible : Visibility.Collapsed;
        TabsDettaglio.Visibility = vuota ? Visibility.Collapsed : Visibility.Visible;
        BtnApri.IsEnabled = !vuota;
        BtnEliminaSelezionata.IsEnabled = !vuota;
        AggiornaPulsanteEsporta();
    }

    private void AggiornaPulsanteEsporta()
    {
        BtnEsportaLog.IsEnabled = _selezionata != null && _selezionata.Id > 0 && _haRegistroSelezionata;
    }

    private void ListaSessioni_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selezionata = ListaSessioni.SelectedItem as SessioneArchivioDto;
        MostraDettaglio(_selezionata);
    }

    private void MostraDettaglio(SessioneArchivioDto? voce)
    {
        _haRegistroSelezionata = false;
        if (voce == null || voce.Id <= 0)
        {
            _htmlCorrente = ChatTranscriptHtml.DocumentoVuoto();
            MostraHtmlCorrente();
            TxtLog.Text = "";
            AggiornaPulsanteEsporta();
            return;
        }

        var full = ChatSessioneArchivioStore.CaricaCompleta(voce.Id) ?? voce;
        _htmlCorrente = ChatArchivioHtml.DaSessione(full);
        MostraHtmlCorrente();

        var log = LogServizioArchivioStore.CaricaTestoPerChat(voce.Id);
        if (string.IsNullOrWhiteSpace(log))
        {
            TxtLog.Text = "(Nessun registro servizio collegato a questa sessione.)";
            _haRegistroSelezionata = false;
        }
        else
        {
            TxtLog.Text = log;
            _haRegistroSelezionata = true;
        }

        AggiornaPulsanteEsporta();
    }

    private void MostraHtmlCorrente()
    {
        if (!_webviewPronto || VistaChat?.CoreWebView2 == null)
            return;

        try
        {
            var dir = _cartellaWebView ?? Path.Combine(AppPaths.WebView2UserDataFolder, "storico");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "storico-" + DateTime.UtcNow.Ticks + ".html");
            File.WriteAllText(path, _htmlCorrente ?? ChatTranscriptHtml.DocumentoVuoto(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            VistaChat.CoreWebView2.Navigate(new Uri(path).AbsoluteUri);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Storico WebView Navigate: " + ex.Message);
        }
    }

    private void Apri_OnClick(object sender, RoutedEventArgs e) => ApriSelezionata();

    private void ApriSelezionata()
    {
        if (_selezionata == null || _selezionata.Id <= 0)
        {
            MessageBox.Show(this, "Seleziona una sessione a sinistra.", "Storico",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var full = ChatSessioneArchivioStore.CaricaCompleta(_selezionata.Id);
        if (full == null)
        {
            MessageBox.Show(this, "Impossibile leggere questa sessione.", "Storico",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var win = new LetturaChatWindow(full) { Owner = this };
        win.ShowDialog();
    }

    private void EsportaLog_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selezionata == null || _selezionata.Id <= 0)
        {
            MessageBox.Show(this, "Seleziona una sessione.", "Esporta registro",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var testo = LogServizioArchivioStore.CaricaTestoPerChat(_selezionata.Id);
        if (string.IsNullOrWhiteSpace(testo))
        {
            MessageBox.Show(this, "Nessun registro da esportare per questa sessione.", "Esporta registro",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Esporta registro servizio",
            Filter = "Markdown (*.md)|*.md|Testo (*.txt)|*.txt",
            FileName = "registro-" + _selezionata.InizioUtc.ToLocalTime().ToString("yyyyMMdd-HHmm") + ".md"
        };
        if (dlg.ShowDialog(this) != true)
            return;

        var md = new StringBuilder();
        md.AppendLine("# Registro servizio — " + _selezionata.TitoloLista);
        md.AppendLine();
        md.AppendLine("- Sessione: " + _selezionata.PeriodoLista);
        md.AppendLine();
        md.AppendLine("```");
        md.AppendLine(testo);
        md.AppendLine("```");
        File.WriteAllText(dlg.FileName, md.ToString(), Encoding.UTF8);
    }

    private void EliminaSelezionate_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selezionata == null || _selezionata.Id <= 0)
        {
            MessageBox.Show(this, "Seleziona una sessione da eliminare.", "Storico",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var selezionate = new List<SessioneArchivioDto> { _selezionata };
        var giorni = new List<DateTime>
        {
            (_selezionata.FineUtc ?? _selezionata.InizioUtc).ToLocalTime().Date
        };
        var nZip = WorkspaceBackupStore.ContaNeiGiorni(_percorsoSoluzione, giorni);
        var msg = "Eliminare questa sessione dallo Storico (chat + registro)"
                  + (nZip > 0 ? " e " + nZip + " copia/e ZIP dello stesso giorno" : "")
                  + "?\n\nOperazione irreversibile.";
        if (MessageBox.Show(this, msg, "Conferma eliminazione",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var nSess = ChatSessioneArchivioStore.EliminaPerId(selezionate.Select(s => s.Id));
        var nZipDel = WorkspaceBackupStore.EliminaNeiGiorni(_percorsoSoluzione, giorni);
        RicaricaLista();
        MessageBox.Show(this,
            "Eliminate " + nSess + " sessione/i"
            + (nZipDel > 0 ? " e " + nZipDel + " ZIP" : "") + ".",
            "Storico", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void EliminaPrecedenti_OnClick(object sender, RoutedEventArgs e)
    {
        if (!DpSoglia.SelectedDate.HasValue)
        {
            MessageBox.Show(this, "Scegli una data.", "Storico",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var soglia = DpSoglia.SelectedDate.Value.Date;
        var nSess = ChatSessioneArchivioStore.ContaPrecedentiA(_percorsoSoluzione, soglia);
        var nZip = WorkspaceBackupStore.ContaPrecedentiA(_percorsoSoluzione, soglia);
        if (nSess == 0 && nZip == 0)
        {
            MessageBox.Show(this,
                "Niente da eliminare prima del " + soglia.ToString("dd/MM/yyyy") + ".",
                "Storico", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var msg = "Eliminare tutto ciò che è precedente al " + soglia.ToString("dd/MM/yyyy") + "?\n\n"
                  + "• " + nSess + " sessione/i archiviate (chat + registro)\n"
                  + "• " + nZip + " copia/e ZIP\n\n"
                  + "Operazione irreversibile.";
        if (MessageBox.Show(this, msg, "Conferma eliminazione",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        var nSessDel = ChatSessioneArchivioStore.EliminaPrecedentiA(_percorsoSoluzione, soglia);
        var nZipDel = WorkspaceBackupStore.EliminaPrecedentiA(_percorsoSoluzione, soglia);
        RicaricaLista();
        MessageBox.Show(this,
            "Eliminate " + nSessDel + " sessione/i e " + nZipDel + " ZIP.",
            "Storico", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ChkACapo_OnChanged(object sender, RoutedEventArgs e) =>
        ApplicaACapo(ChkACapo.IsChecked == true);

    private void ApplicaACapo(bool aCapo)
    {
        if (TxtLog == null)
            return;
        if (aCapo)
        {
            TxtLog.TextWrapping = TextWrapping.Wrap;
            TxtLog.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        }
        else
        {
            TxtLog.TextWrapping = TextWrapping.NoWrap;
            TxtLog.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
    }

    private void Chiudi_OnClick(object sender, RoutedEventArgs e) => Close();
}
