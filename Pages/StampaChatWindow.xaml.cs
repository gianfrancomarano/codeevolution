using System;
using System.IO;
using System.Text;
using System.Windows;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using Microsoft.Web.WebView2.Core;

namespace CodeMasterAI.Pages;

/// <summary>Supporto stampa HTML chat: dialog stampante diretto (senza anteprima utente).</summary>
public partial class StampaChatWindow : Window
{
    private readonly string _html;
    private readonly bool _stampaDiretta;
    private bool _printAvviata;

    public StampaChatWindow(string? html, bool stampaDiretta = false)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _html = string.IsNullOrWhiteSpace(html)
            ? ChatTranscriptHtml.DocumentoVuoto()
            : html!;
        _stampaDiretta = stampaDiretta;
        if (_stampaDiretta)
        {
            // Finestra tecnica: fuori schermo, non in taskbar; tiene vivo WebView2 durante il dialog.
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000;
            Top = -32000;
            Width = 640;
            Height = 480;
            Title = "Stampa…";
        }
    }

    private async void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var userData = Path.Combine(AppPaths.WebView2UserDataFolder, "stampa");
            Directory.CreateDirectory(userData);
            var env = await CoreWebView2Environment.CreateAsync(null, userData).ConfigureAwait(true);
            await VistaStampa.EnsureCoreWebView2Async(env).ConfigureAwait(true);
            var core = VistaStampa.CoreWebView2;
            if (core == null)
                return;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            var path = Path.Combine(userData, "stampa-" + DateTime.UtcNow.Ticks + ".html");
            File.WriteAllText(path, _html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            core.NavigationCompleted += Core_NavigationCompleted;
            core.Navigate(new Uri(path).AbsoluteUri);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Owner ?? this,
                "WebView2 non disponibile per la stampa.\n" + ex.Message,
                "Stampa chat", MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
        }
    }

    private void Core_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess || _printAvviata)
            return;
        if (!_stampaDiretta)
            return;
        _printAvviata = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (VistaStampa.CoreWebView2 == null)
                {
                    Close();
                    return;
                }
                VistaStampa.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.System);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Owner ?? this,
                    "Impossibile aprire la stampa.\n" + ex.Message,
                    "Stampa chat", MessageBoxButton.OK, MessageBoxImage.Warning);
                Close();
            }
        }));
    }

    private void Stampa_OnClick(object sender, RoutedEventArgs e)
    {
        if (VistaStampa.CoreWebView2 == null)
        {
            MessageBox.Show(this, "Stampa non pronta. Attendi un istante.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            VistaStampa.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.System);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossibile aprire la stampa.\n" + ex.Message,
                Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Chiudi_OnClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        // Dopo il dialog stampante la finestra tecnica può chiudersi.
        if (_stampaDiretta && _printAvviata)
            Dispatcher.BeginInvoke(new Action(Close));
    }
}
