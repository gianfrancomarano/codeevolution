using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CodeMasterAI.AppCode;
using Microsoft.Win32;

namespace CodeMasterAI.Pages;

/// <summary>Mostra il registro in righe ordinate per ora, tipo ed esito con colori alternati discreti.</summary>
public partial class LogWindow : Window
{
    private readonly ObservableCollection<string> _log;
    private readonly ObservableCollection<LogRigaVista> _righeVista = new();
    private readonly Action _pulisci;
    private bool _syncInCorso;
    private int _aggiornamentoInCoda;

    /// <summary>Collega il registro dell'applicazione alla vista tabellare.</summary>
    public LogWindow(ObservableCollection<string> log, Action pulisci)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _pulisci = pulisci ?? throw new ArgumentNullException(nameof(pulisci));
        GridLog.ItemsSource = _righeVista;
        RicostruisciTesto(scrollInFondo: true);
        _log.CollectionChanged += Log_CollectionChanged;
        Closed += (_, __) => _log.CollectionChanged -= Log_CollectionChanged;
    }

    /// <summary>Porta la griglia sull'ultima riga del registro.</summary>
    public void ScrollInFondo()
    {
        if (GridLog == null || GridLog.Items.Count == 0)
            return;
        GridLog.ScrollIntoView(GridLog.Items[GridLog.Items.Count - 1]);
    }

    /// <summary>Accorpa gli aggiornamenti ravvicinati per evitare ricostruzioni ripetute della griglia.</summary>
    private void Log_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (Interlocked.Exchange(ref _aggiornamentoInCoda, 1) != 0)
            return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Interlocked.Exchange(ref _aggiornamentoInCoda, 0);
            RicostruisciTesto(scrollInFondo: true);
        }));
    }

    /// <summary>Trasforma le righe originali in campi tabellari leggibili e copiabili.</summary>
    private void RicostruisciTesto(bool scrollInFondo)
    {
        if (GridLog == null)
            return;
        _syncInCorso = true;
        try
        {
            _righeVista.Clear();
            foreach (var riga in _log)
            {
                if (riga == null)
                    continue;
                foreach (var linea in riga.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                    _righeVista.Add(LogRigaVista.DaTesto(linea));
            }
            if (scrollInFondo)
                ScrollInFondo();
        }
        finally
        {
            _syncInCorso = false;
        }
    }

    /// <summary>Svuota il registro usando l'azione fornita dalla finestra principale.</summary>
    private void Pulisci_OnClick(object sender, RoutedEventArgs e)
    {
        _pulisci();
        if (!_syncInCorso)
            RicostruisciTesto(scrollInFondo: false);
    }

    /// <summary>Esporta il testo originale del registro in un file Markdown.</summary>
    private void Esporta_OnClick(object sender, RoutedEventArgs e)
    {
        var sb = new StringBuilder();
        foreach (var riga in _log)
        {
            if (sb.Length > 0)
                sb.AppendLine();
            sb.Append(riga);
        }
        var t = sb.ToString();
        if (t.Length == 0)
        {
            MessageBox.Show(this, "Il registro è vuoto: non c’è nulla da esportare.",
                "Esporta registro", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Esporta registro",
            Filter = "Markdown (*.md)|*.md|Tutti i file (*.*)|*.*",
            DefaultExt = ".md",
            AddExtension = true,
            FileName = "registro_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".md",
            OverwritePrompt = true
        };
        if (dlg.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dlg.FileName))
            return;

        var cursorePrima = Cursor;
        try
        {
            Cursor = Cursors.Wait;
            File.WriteAllText(dlg.FileName, t, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossibile salvare il file:\n" + ex.Message,
                "Esporta registro", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            Cursor = cursorePrima;
        }
    }

    /// <summary>Chiude la finestra del registro.</summary>
    private void Chiudi_OnClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>Riga visuale del registro: ora, tipo e dettaglio.</summary>
    private sealed class LogRigaVista
    {
        public string Ora { get; private init; } = "";
        public string Tipo { get; private init; } = "";
        public string Dettaglio { get; private init; } = "";

        /// <summary>Separa data, tipo e descrizione da una riga del registro.</summary>
        public static LogRigaVista DaTesto(string? testo)
        {
            var t = testo ?? "";
            var ora = "";
            if (t.Length >= 21
                && DateTime.TryParseExact(t.Substring(0, 19), "yyyy-MM-dd HH:mm:ss",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out _)
                && t.Substring(19, 2) == "  ")
            {
                ora = t.Substring(0, 19);
                t = t.Substring(21);
            }

            var duePunti = t.IndexOf(':');
            var tipo = "dettaglio";
            var dettaglio = t;
            if (duePunti > 0 && duePunti <= 28)
            {
                tipo = t.Substring(0, duePunti).Trim();
                dettaglio = t.Substring(duePunti + 1).TrimStart();
            }

            return new LogRigaVista
            {
                Ora = ora,
                Tipo = tipo,
                Dettaglio = dettaglio
            };
        }
    }
}
