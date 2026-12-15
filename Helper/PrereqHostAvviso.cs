using System;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using SoftStoreHelper.Config;

namespace CodeMasterAI.Helper;

/// <summary>
/// Avvisi prerequisiti solo per host net8 (nessun launcher esterno).
/// Se manca .NET 8 Desktop l'app non parte: lì interviene SoftStore Runtime via email.
/// </summary>
public static class PrereqHostAvviso
{
    private const string EmailAssistenzaPredefinita = "info@unpuntoinformatico.it";
    private static bool _avvisoWebView2GiaMostrato;

    public static bool WebView2Disponibile()
    {
        try
        {
            var versione = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return !string.IsNullOrWhiteSpace(versione);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Controlla WebView2 e, se assente, mostra assistenza una sola volta per sessione.</summary>
    public static void ControllaWebView2AllAvvio(Window? owner)
    {
        if (_avvisoWebView2GiaMostrato)
            return;

        if (WebView2Disponibile())
            return;

        MostraAvvisoWebView2(owner, dettaglioTecnico: null);
    }

    /// <summary>Dopo un fallimento di init WebView2 (anche se il check versione era passato).</summary>
    public static void MostraDopoErroreInizializzazione(Window? owner, Exception? ex)
    {
        if (_avvisoWebView2GiaMostrato)
            return;

        MostraAvvisoWebView2(owner, ex?.Message);
    }

    private static void MostraAvvisoWebView2(Window? owner, string? dettaglioTecnico)
    {
        _avvisoWebView2GiaMostrato = true;

        var email = EmailAssistenza();
        var dettaglio = string.IsNullOrWhiteSpace(dettaglioTecnico)
            ? ""
            : "\n\nDettaglio: " + dettaglioTecnico.Trim();

        var testo =
            "La chat e lo storico richiedono Microsoft Edge WebView2, che non risulta disponibile su questo PC."
            + "\n\nCosa fare:"
            + "\n1. Installa SoftStore Runtime (il programma che ricevi per email o dal negozio SoftStore): "
            + "installa i componenti necessari, incluso WebView2."
            + "\n2. Oppure installa «WebView2 Runtime» dal sito Microsoft e riavvia CodeMasterAI."
            + "\n\nSe serve aiuto, scrivi a: "
            + email
            + dettaglio;

        if (owner != null)
        {
            MessageBox.Show(
                owner,
                testo,
                "Componente mancante — WebView2",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        else
        {
            MessageBox.Show(
                testo,
                "Componente mancante — WebView2",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    public static string EmailAssistenza()
    {
        var email = AppSettingsDocumento.Carica().Sezione("Supporto").Proprieta("Email", EmailAssistenzaPredefinita);
        return string.IsNullOrWhiteSpace(email) ? EmailAssistenzaPredefinita : email.Trim();
    }
}
