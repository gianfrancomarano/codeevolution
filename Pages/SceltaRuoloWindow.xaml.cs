using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using Microsoft.Win32;

namespace CodeMasterAI.Pages;

/// <summary>
/// Consente di scegliere la cartella di Produzione e un profilo incluso nella licenza.
/// </summary>
public partial class SceltaRuoloWindow : Window
{
    private bool _confermato;
    private readonly bool _obbligatorio;

    /// <summary>Path .sln/.slnx oppure cartella di produzione scelti.</summary>
    public string PercorsoProduzione { get; private set; } = "";

    /// <summary>True se il path è una cartella (non un file solution).</summary>
    public bool ECartella { get; private set; }

    public ModalitaLavoro ModalitaScelta { get; private set; } = ModalitaLavoro.Analisi;

    /// <summary>Inizializza la scelta del percorso e del profilo.</summary>
    /// <param name="obbligatorio">True = non si può chiudere senza Conferma (primo avvio / gate).</param>
    /// <param name="percorsoProduzioneIniziale">Path già noto da precompilare.</param>
    public SceltaRuoloWindow(bool obbligatorio = true, string? percorsoProduzioneIniziale = null)
    {
        _obbligatorio = obbligatorio;
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        BtnAnnulla.Visibility = obbligatorio ? Visibility.Collapsed : Visibility.Visible;

        var iniziale = (percorsoProduzioneIniziale ?? "").Trim();
        if (string.IsNullOrWhiteSpace(iniziale))
            iniziale = PreferenzeHostStore.CaricaProduzionePercorso();
        if (!string.IsNullOrWhiteSpace(iniziale))
            TxtProduzione.Text = iniziale;

        ApplicaLimitiLicenza();
        PreselezionaModalitaSalvataSePossibile();
    }

    private void PreselezionaModalitaSalvataSePossibile()
    {
        try
        {
            if (!SolutionDatabase.IsBound || !PreferenzeHostStore.EModalitaLavoroScelta())
                return;
            var c = HostLivelloOperativo.Clampa(PreferenzeHostStore.CaricaModalitaLavoro());
            RadioAnalisi.IsChecked = c == ModalitaLavoro.Analisi;
            RadioManutenzione.IsChecked = c == ModalitaLavoro.Manutenzione && RadioManutenzione.IsEnabled;
            RadioSviluppo.IsChecked = c == ModalitaLavoro.Sviluppo && RadioSviluppo.IsEnabled;
            if (RadioAnalisi.IsChecked != true && RadioManutenzione.IsChecked != true && RadioSviluppo.IsChecked != true)
                RadioAnalisi.IsChecked = true;
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>Abilita le modalità consentite dalla licenza.</summary>
    private void ApplicaLimitiLicenza()
    {
        var okManut = HostLivelloOperativo.EConsentita(ModalitaLavoro.Manutenzione);
        var okSvil = HostLivelloOperativo.EConsentita(ModalitaLavoro.Sviluppo);

        RadioManutenzione.IsEnabled = okManut;
        CardManutenzione.IsEnabled = okManut;
        CardManutenzione.Opacity = okManut ? 1.0 : 0.45;
        CardManutenzione.Cursor = okManut ? Cursors.Hand : Cursors.Arrow;

        RadioSviluppo.IsEnabled = okSvil;
        CardSviluppo.IsEnabled = okSvil;
        CardSviluppo.Opacity = okSvil ? 1.0 : 0.45;
        CardSviluppo.Cursor = okSvil ? Cursors.Hand : Cursors.Arrow;
        if (!okSvil && RadioSviluppo.IsChecked == true)
        {
            if (okManut)
                RadioManutenzione.IsChecked = true;
            else
                RadioAnalisi.IsChecked = true;
        }

        if (RadioAnalisi.IsChecked != true && RadioManutenzione.IsChecked != true && RadioSviluppo.IsChecked != true)
        {
            var max = HostLivelloOperativo.ModalitaMassima();
            if (max == ModalitaLavoro.Sviluppo && !okSvil)
                max = okManut ? ModalitaLavoro.Manutenzione : ModalitaLavoro.Analisi;
            RadioAnalisi.IsChecked = max == ModalitaLavoro.Analisi;
            RadioManutenzione.IsChecked = max == ModalitaLavoro.Manutenzione && okManut;
            RadioSviluppo.IsChecked = max == ModalitaLavoro.Sviluppo && okSvil;
            if (RadioAnalisi.IsChecked != true && RadioManutenzione.IsChecked != true && RadioSviluppo.IsChecked != true)
                RadioAnalisi.IsChecked = true;
        }

        var msg = HostLivelloOperativo.MessaggioLimiteUtente();
        if (string.IsNullOrWhiteSpace(msg))
        {
            TxtLimiteLicenza.Visibility = Visibility.Collapsed;
            TxtLimiteLicenza.Text = "";
        }
        else
        {
            TxtLimiteLicenza.Text = msg;
            TxtLimiteLicenza.Visibility = Visibility.Visible;
        }
    }

    private void SfogliaProduzione_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Seleziona solution di produzione (.sln) oppure un file nella cartella",
            Filter = "Soluzioni (*.sln;*.slnx)|*.sln;*.slnx|Tutti i file|*.*",
            CheckFileExists = true
        };
        var attuale = (TxtProduzione.Text ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(attuale))
        {
            try
            {
                var dir = Directory.Exists(attuale) ? attuale : Path.GetDirectoryName(attuale);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                    dlg.InitialDirectory = dir;
            }
            catch
            {
                // ignore
            }
        }
        if (dlg.ShowDialog(this) != true)
            return;
        var path = dlg.FileName ?? "";
        if (path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            TxtProduzione.Text = path;
        else
            TxtProduzione.Text = Path.GetDirectoryName(path) ?? path;
    }

    private void CardAnalisi_OnClick(object sender, MouseButtonEventArgs e)
    {
        RadioAnalisi.IsChecked = true;
    }

    private void CardManutenzione_OnClick(object sender, MouseButtonEventArgs e)
    {
        if (!RadioManutenzione.IsEnabled)
            return;
        RadioManutenzione.IsChecked = true;
    }

    private void CardSviluppo_OnClick(object sender, MouseButtonEventArgs e)
    {
        if (!RadioSviluppo.IsEnabled)
            return;
        RadioSviluppo.IsChecked = true;
    }

    /// <summary>Conferma il percorso di Produzione e la modalità scelta.</summary>
    private void Conferma_OnClick(object sender, RoutedEventArgs e)
    {
        var path = (TxtProduzione.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(path)
            || (!File.Exists(path) && !Directory.Exists(path)))
        {
            MessageBox.Show(this,
                "Seleziona una Cartella di Produzione valida (file .sln/.slnx oppure cartella esistente).",
                "Produzione e modalità", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ECartella = Directory.Exists(path)
                    && !path.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
                    && !path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase);
        if (!ECartella && !File.Exists(path))
        {
            MessageBox.Show(this, "File solution non trovato.", "Produzione e modalità",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PercorsoProduzione = Path.GetFullPath(path);
        ModalitaScelta = LeggiScelta();

        var prodDir = CopiaLavoroSync.CartellaProduzioneDaPath(PercorsoProduzione);
        PreferenzeHostStore.SalvaProduzionePercorso(prodDir);

        // Bind .cmai sulla destinazione effettiva di lavoro (produzione o area lavoro già esistente).
        var dirBind = prodDir;
        if (CopiaLavoroSync.EAreaLavoroRichiesta(ModalitaScelta))
        {
            var lavoro = CopiaLavoroSync.CalcolaPercorsoLavoro(prodDir);
            if (Directory.Exists(lavoro))
                dirBind = lavoro;
        }
        try
        {
            SolutionDatabase.Bind(dirBind);
            SolutionManualStore.EnsureCmaiDir(new SolutionInfo { SolutionDirectory = dirBind });
        }
        catch
        {
            // bind best-effort; ApriProduzione rifarà bind
        }
        PreferenzeHostStore.SalvaModalitaLavoro(ModalitaScelta);

        _confermato = true;
        DialogResult = true;
        Close();
    }

    private ModalitaLavoro LeggiScelta()
    {
        if (RadioSviluppo.IsChecked == true && RadioSviluppo.IsEnabled)
            return ModalitaLavoro.Sviluppo;
        if (RadioManutenzione.IsChecked == true && RadioManutenzione.IsEnabled)
            return ModalitaLavoro.Manutenzione;
        return ModalitaLavoro.Analisi;
    }

    private void Annulla_OnClick(object sender, RoutedEventArgs e)
    {
        _confermato = true; // consente chiusura
        DialogResult = false;
        Close();
    }

    private void Window_OnClosing(object sender, CancelEventArgs e)
    {
        if (_confermato || !_obbligatorio)
            return;
        e.Cancel = true;
        MessageBox.Show(this,
            "Devi indicare la Cartella di Produzione e la modalità di lavoro consentita dalla licenza per usare CodeMasterAI.",
            "Scelta obbligatoria",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
