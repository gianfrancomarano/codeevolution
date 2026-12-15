using System;
using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using SoftStoreHelper;

namespace CodeMasterAI.Helper;

/// <summary>
/// Errori runtime: messaggio breve all'utente + traccia completa in log servizio / file / Vedi Log.
/// Non termina l'app (il caller marca Handled / SetObserved).
/// </summary>
public static class RuntimeErrorHost
{
    static readonly ConcurrentQueue<string> CodaUiPrimaDiMain = new ConcurrentQueue<string>();
    static Action<string>? _scriviLogUi;

    /// <summary>Collegare da MainWindow a AggiungiLogServizio (così Vedi Log riceve RUNTIME|).</summary>
    public static void CollegaLogUi(Action<string> scrivi)
    {
        _scriviLogUi = scrivi ?? throw new ArgumentNullException(nameof(scrivi));
        while (CodaUiPrimaDiMain.TryDequeue(out var riga))
        {
            try { _scriviLogUi(riga); }
            catch { /* ignore */ }
        }
    }

    public static void Segnala(Exception? ex, string origine, bool mostraDialog = true, bool alertSoftStore = true)
    {
        if (ex == null)
            return;

        var origineSafe = string.IsNullOrWhiteSpace(origine) ? "runtime" : origine.Trim();
        var breve = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message.Trim();
        var traccia = ex.ToString();

        try { AppLogger.Error(origineSafe + ": " + breve, ex); }
        catch { /* ignore */ }

        ScriviLogLinea("RUNTIME| " + origineSafe + " — " + breve);
        foreach (var riga in traccia.Replace("\r\n", "\n").Split('\n'))
        {
            if (!string.IsNullOrWhiteSpace(riga))
                ScriviLogLinea("RUNTIME| " + riga.TrimEnd());
        }

        if (alertSoftStore)
        {
            try { RuntimeAlertReporter.Segnala(ex, origineSafe); }
            catch { /* ignore */ }
        }

        if (!mostraDialog)
            return;

        // CheckUpdate mancante: dettagli in Vedi Log; niente MessageBox spaventoso all'avvio.
        if (EErroreCheckUpdateAssente(ex, breve))
            return;

        try
        {
            var app = Application.Current;
            if (app?.Dispatcher == null)
                return;

            void Mostra()
            {
                try
                {
                    MessageBox.Show(
                        breve + Environment.NewLine + Environment.NewLine
                        + "I dettagli sono in Vedi Log e nel file di log dell'app. L'applicazione resta aperta.",
                        "CodeMasterAI",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
                catch { /* ignore */ }
            }

            if (app.Dispatcher.CheckAccess())
                Mostra();
            else
                _ = app.Dispatcher.BeginInvoke(Mostra);
        }
        catch { /* ignore */ }
    }

    static void ScriviLogLinea(string riga)
    {
        try { LogServizioStore.Appendi(riga); }
        catch { /* DB solution può non essere pronto */ }

        var ui = _scriviLogUi;
        if (ui != null)
        {
            try { ui(riga); }
            catch { /* ignore */ }
            return;
        }

        CodaUiPrimaDiMain.Enqueue(riga);
    }

    static bool EErroreCheckUpdateAssente(Exception ex, string breve)
    {
        if (ex is FileNotFoundException fnf
            && (fnf.FileName?.IndexOf("CheckUpdate", StringComparison.OrdinalIgnoreCase) >= 0
                || fnf.Message.IndexOf("CheckUpdate", StringComparison.OrdinalIgnoreCase) >= 0))
            return true;

        if (breve.IndexOf("CheckUpdate", StringComparison.OrdinalIgnoreCase) >= 0
            && (breve.IndexOf("Could not load file or assembly", StringComparison.OrdinalIgnoreCase) >= 0
                || breve.IndexOf("Impossibile trovare il file", StringComparison.OrdinalIgnoreCase) >= 0
                || breve.IndexOf("not observed", StringComparison.OrdinalIgnoreCase) >= 0))
            return true;

        // Aggregate / Unobserved wrapping
        if (ex is AggregateException agg)
        {
            foreach (var inner in agg.Flatten().InnerExceptions)
            {
                if (EErroreCheckUpdateAssente(inner, inner.Message ?? ""))
                    return true;
            }
        }

        return ex.InnerException != null && EErroreCheckUpdateAssente(ex.InnerException, ex.InnerException.Message ?? "");
    }
}
