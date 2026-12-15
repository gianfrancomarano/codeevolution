using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using Microsoft.Web.WebView2.Core;

namespace CodeMasterAI.Pages;

public partial class LetturaChatWindow : Window
{
    private readonly string _html;
    private readonly string _nomeEsporta;

    public LetturaChatWindow(SessioneArchivioDto sessione)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        if (sessione == null)
        {
            TxtTitolo.Text = "Sessione non disponibile";
            _html = ChatTranscriptHtml.DocumentoVuoto();
            _nomeEsporta = ChatEsportaStampa.NomeSuggeritoDaTitolo("chat");
            return;
        }
        var titoloPieno = string.IsNullOrWhiteSpace(sessione.Titolo) ? "Chat archiviate" : sessione.Titolo.Trim();
        TxtTitolo.Text = TroncaTitoloHeader(titoloPieno);
        TxtTitolo.ToolTip = titoloPieno;
        _nomeEsporta = ChatEsportaStampa.NomeSuggeritoDaTitolo(titoloPieno);
        var inizio = sessione.InizioUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
        var fine = sessione.FineUtc.HasValue
            ? sessione.FineUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm")
            : "in corso";
        TxtPeriodo.Text = "Dal " + inizio + " al " + fine
                          + " · sola lettura · se vedi sezioni «Dopo questo backup», quelle andrebbero perse col ripristino";
        _html = ChatArchivioHtml.DaSessione(sessione);
    }

    private async void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var userData = Path.Combine(AppPaths.WebView2UserDataFolder, "lettura");
            Directory.CreateDirectory(userData);
            var env = await CoreWebView2Environment.CreateAsync(null, userData).ConfigureAwait(true);
            await VistaChat.EnsureCoreWebView2Async(env).ConfigureAwait(true);
            var core = VistaChat.CoreWebView2;
            if (core == null)
                return;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.WebMessageReceived -= VistaChat_WebMessageReceived;
            core.WebMessageReceived += VistaChat_WebMessageReceived;
            // Stesso _html costruito all’apertura: solo scrittura file, nessuna riformattazione
            Directory.CreateDirectory(userData);
            var path = Path.Combine(userData, "lettura-" + DateTime.UtcNow.Ticks + ".html");
            File.WriteAllText(path, _html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            core.Navigate(new Uri(path).AbsoluteUri);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "WebView2 non disponibile per la lettura formattata.\n" + ex.Message,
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

    private void Esporta_OnClick(object sender, RoutedEventArgs e)
    {
        var cursorePrec = Cursor;
        Cursor = Cursors.Wait;
        try
        {
            ChatEsportaStampa.EsportaHtml(this, _html, _nomeEsporta);
        }
        finally
        {
            Cursor = cursorePrec;
        }
    }

    private void Stampa_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (VistaChat?.CoreWebView2 != null)
            {
                VistaChat.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.System);
                return;
            }
        }
        catch
        {
            // fallback sotto
        }
        ChatEsportaStampa.StampaHtml(this, _html);
    }

    private void Chiudi_OnClick(object sender, RoutedEventArgs e) => Close();

    private static string TroncaTitoloHeader(string titolo)
    {
        const int max = 80;
        if (string.IsNullOrWhiteSpace(titolo))
            return "Chat";
        var t = titolo.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        while (t.Contains("  ", StringComparison.Ordinal))
            t = t.Replace("  ", " ", StringComparison.Ordinal);
        if (t.Length <= max)
            return t;
        return t.Substring(0, max - 1).TrimEnd() + "…";
    }
}
