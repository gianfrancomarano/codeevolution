using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using Microsoft.Win32;

namespace CodeMasterAI.Pages;

/// <summary>Consente di gestire preferenze host (sorgenti, produzione, comandi progetto) e solution (.cmai).</summary>
public partial class ImpostazioniHostWindow : Window
{
    public bool ResetDbECacheEseguito { get; private set; }

    /// <summary>True se l’utente ha premuto «Cambia…»: MainWindow apre il wizard Produzione e modalità.</summary>
    public bool ApriWizardProduzioneDopoChiusura { get; private set; }


    /// <summary>Carica le preferenze, il percorso dei comandi e i profili inclusi nella licenza.</summary>
    public ImpostazioniHostWindow()
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        TxtComandiProgettoPath.Text = ComandiProgettoConfig.Percorso;
        var mode = PreferenzeHostStore.CaricaApriSorgenti();
        if (mode == ApriSorgentiDestinazione.EditorInterno)
            RadioInterno.IsChecked = true;
        else
            RadioSistema.IsChecked = true;

        if (PreferenzeHostStore.CaricaAmbienteIde() == AmbienteIde.VisualStudioCode)
            RadioIdeVsCode.IsChecked = true;
        else
            RadioIdeVs.IsChecked = true;
        TxtIdeVs.Text = PreferenzeHostStore.CaricaIdeVsPercorso();
        TxtIdeVsCode.Text = PreferenzeHostStore.CaricaIdeVsCodePercorso();

        TxtProduzione.Text = PreferenzeHostStore.CaricaProduzionePercorso();
        TxtLavoroTemporanea.Text = PreferenzeHostStore.CaricaCartellaLavoroTemporanea();
        TxtBackup.Text = PreferenzeHostStore.CaricaCartellaBackup();

        var haSolution = SolutionDatabase.IsBound;
        BtnResetCmai.IsEnabled = haSolution;

        if (haSolution)
        {
            TxtCmaiInfo.Text =
                "Cartella: " + SolutionDatabase.SolutionDirectory + "\\.cmai\n"
                + "Qui stanno chat, log, layout e cache di elaborazione di questa solution.";
        }
        else
        {
            TxtCmaiInfo.Text =
                "Apri una solution o una cartella: i dati di lavoro vivono in [solution]\\.cmai.";
        }
    }

    /// <summary>Apre il JSON nell’editor associato, anche quando deve essere corretto.</summary>
    private void ApriComandiProgetto_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = ComandiProgettoConfig.Percorso;
            if (!File.Exists(path))
                _ = ComandiProgettoConfig.Carica();
            using var processo = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            TxtComandiProgettoEsito.Text = ex.Message;
        }
    }

    /// <summary>Controlla la configurazione salvata senza avviare i comandi.</summary>
    private void VerificaComandiProgetto_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            _ = ComandiProgettoConfig.Carica();
            TxtComandiProgettoEsito.Text = "Configurazione valida.";
        }
        catch (Exception ex)
        {
            TxtComandiProgettoEsito.Text = ex.Message;
        }
    }

    /// <summary>Salva la destinazione dei sorgenti e l’ambiente IDE.</summary>
    private void Salva_OnClick(object sender, RoutedEventArgs e)
    {
        var mode = RadioInterno.IsChecked == true
            ? ApriSorgentiDestinazione.EditorInterno
            : ApriSorgentiDestinazione.Sistema;
        if (!ProvaSalvaCartellePreferenze())
            return;
        if (!ProvaSalvaAmbienteIde())
            return;
        PreferenzeHostStore.SalvaApriSorgenti(mode);
        DialogResult = true;
        Close();
    }

    private void SfogliaIdeVs_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Seleziona devenv.exe",
            Filter = "Visual Studio|devenv.exe|Eseguibili|*.exe|Tutti i file|*.*",
            CheckFileExists = true
        };
        var attuale = (TxtIdeVs.Text ?? "").Trim();
        if (File.Exists(attuale))
            dlg.InitialDirectory = Path.GetDirectoryName(attuale);
        if (dlg.ShowDialog(this) == true)
            TxtIdeVs.Text = dlg.FileName ?? "";
    }

    private void SfogliaIdeVsCode_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Seleziona Code.exe",
            Filter = "VS Code|Code.exe|Eseguibili|*.exe|Tutti i file|*.*",
            CheckFileExists = true
        };
        var attuale = (TxtIdeVsCode.Text ?? "").Trim();
        if (File.Exists(attuale))
            dlg.InitialDirectory = Path.GetDirectoryName(attuale);
        if (dlg.ShowDialog(this) == true)
            TxtIdeVsCode.Text = dlg.FileName ?? "";
    }

    private bool ProvaSalvaAmbienteIde()
    {
        var ambiente = RadioIdeVsCode.IsChecked == true
            ? AmbienteIde.VisualStudioCode
            : AmbienteIde.VisualStudio;
        if (!ProvaLeggiEseguibileOpzionale(TxtIdeVs.Text, "Percorso Visual Studio", out var vs))
            return false;
        if (!ProvaLeggiEseguibileOpzionale(TxtIdeVsCode.Text, "Percorso Visual Studio Code", out var code))
            return false;
        PreferenzeHostStore.SalvaAmbienteIde(ambiente);
        PreferenzeHostStore.SalvaIdeVsPercorso(vs);
        PreferenzeHostStore.SalvaIdeVsCodePercorso(code);
        return true;
    }

    private bool ProvaLeggiEseguibileOpzionale(string? testo, string titolo, out string percorso)
    {
        percorso = (testo ?? "").Trim();
        if (percorso.Length == 0)
            return true;
        try
        {
            percorso = Path.GetFullPath(Environment.ExpandEnvironmentVariables(percorso));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Percorso non valido: " + ex.Message, titolo,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!File.Exists(percorso))
        {
            MessageBox.Show(this, "File non trovato:\n" + percorso, titolo,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        return true;
    }

    private void SfogliaLavoroTemporanea_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Cartella di Lavoro Temporanea",
            Multiselect = false
        };
        var attuale = (TxtLavoroTemporanea.Text ?? "").Trim();
        if (Directory.Exists(attuale))
            dlg.InitialDirectory = attuale;
        if (dlg.ShowDialog(this) != true)
            return;
        TxtLavoroTemporanea.Text = dlg.FolderName ?? "";
    }

    private void SvuotaLavoroTemporanea_OnClick(object sender, RoutedEventArgs e)
    {
        TxtLavoroTemporanea.Text = "";
    }

    private void SfogliaBackup_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Cartella di Backup",
            Multiselect = false
        };
        var attuale = (TxtBackup.Text ?? "").Trim();
        if (Directory.Exists(attuale))
            dlg.InitialDirectory = attuale;
        if (dlg.ShowDialog(this) != true)
            return;
        TxtBackup.Text = dlg.FolderName ?? "";
    }

    /// <summary>La cartella di lavoro può restare vuota. La cartella di backup è obbligatoria.</summary>
    private bool ProvaSalvaCartellePreferenze()
    {
        if (!ProvaLeggiCartella(TxtLavoroTemporanea.Text, false, "Cartella di Lavoro Temporanea", out var lavoro))
            return false;
        if (!ProvaLeggiCartella(TxtBackup.Text, true, "Cartella di Backup", out var backup))
            return false;
        if (lavoro.Length > 0 && PercorsiSiToccano(lavoro, backup))
        {
            MessageBox.Show(this,
                "La Cartella di Backup deve stare fuori dalla Cartella di Lavoro Temporanea.",
                "Cartella di Backup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        PreferenzeHostStore.SalvaCartellaLavoroTemporanea(lavoro);
        PreferenzeHostStore.SalvaCartellaBackup(backup);
        return true;
    }

    private bool ProvaLeggiCartella(string? testo, bool obbligatoria, string titolo, out string cartella)
    {
        cartella = (testo ?? "").Trim();
        if (cartella.Length == 0)
        {
            if (!obbligatoria)
                return true;
            MessageBox.Show(this, "Indica la " + titolo + ".", titolo, MessageBoxButton.OK, MessageBoxImage.Warning);
            TabsPreferenze.SelectedItem = TabProduzione;
            return false;
        }

        try
        {
            cartella = Path.GetFullPath(cartella);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Percorso non valido: " + ex.Message, titolo, MessageBoxButton.OK, MessageBoxImage.Warning);
            TabsPreferenze.SelectedItem = TabProduzione;
            return false;
        }

        if (File.Exists(cartella))
        {
            MessageBox.Show(this, "Indica una cartella, non un file.", titolo, MessageBoxButton.OK, MessageBoxImage.Warning);
            TabsPreferenze.SelectedItem = TabProduzione;
            return false;
        }

        return true;
    }

    private static bool PercorsiSiToccano(string a, string b)
    {
        var sinistra = a.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var destra = b.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(sinistra, destra, StringComparison.OrdinalIgnoreCase))
            return true;
        var sep = Path.DirectorySeparatorChar.ToString();
        if (destra.StartsWith(sinistra + sep, StringComparison.OrdinalIgnoreCase))
            return true;
        if (sinistra.StartsWith(destra + sep, StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private void CambiaProduzione_OnClick(object sender, RoutedEventArgs e)
    {
        if (!ProvaSalvaCartellePreferenze())
            return;
        ApriWizardProduzioneDopoChiusura = true;
        DialogResult = true;
        Close();
    }

    private void ResetCmai_OnClick(object sender, RoutedEventArgs e)
    {
        if (!SolutionDatabase.IsBound)
            return;
        var msg =
            "Vuoi azzerare database e cache di questa solution?\n\n"
            + "Vengono eliminati: chat, storico, log, layout, indici e cache in .cmai.\n"
            + "Restano: istruzioni.md, PROGETTO.md, ignora.txt ed esclusi tree.\n\n"
            + "Dopo il reset dovrai scegliere di nuovo la modalità di lavoro.";
        if (MessageBox.Show(this, msg, "Reset DB e cache", MessageBoxButton.YesNo, MessageBoxImage.Warning)
            != MessageBoxResult.Yes)
            return;
        try
        {
            SolutionDatabase.ResetDbECache();
            ResetDbECacheEseguito = true;
            MessageBox.Show(this,
                "Database e cache azzerati per questa solution.",
                "Reset completato",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            DialogResult = true;
            Close();
        }
        catch (System.Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Reset DB e cache", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Annulla_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
