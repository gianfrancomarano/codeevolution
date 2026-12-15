using System;
using System.Windows;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Pages;

public enum AnteprimaEsportaScelta
{
    Annulla = 0,
    SoloAnteprima = 1,
    Continua = 2
}

public partial class AnteprimaEsportaWindow : Window
{
    public AnteprimaEsportaScelta Scelta { get; private set; } = AnteprimaEsportaScelta.Annulla;

    readonly Action? _onBackup;

    public AnteprimaEsportaWindow(
        CopiaLavoroSync.AnteprimaEsporta anteprima,
        string? produzione,
        string? lavoro,
        Action? onBackup = null)
    {
        InitializeComponent();
        _onBackup = onBackup;

        var ant = anteprima ?? new CopiaLavoroSync.AnteprimaEsporta();
        TxtMessaggio.Text = string.IsNullOrWhiteSpace(ant.Messaggio)
            ? (ant.FileDaCopiare + " file da esportare.")
            : ant.Messaggio.Trim();
        TxtAllineati.Text = "File già allineati: " + ant.FileIdentici;
        TxtProduzione.Text = "Produzione: "
            + (string.IsNullOrWhiteSpace(produzione) ? "(non impostata)" : produzione.Trim());
        TxtLavoro.Text = "Area di lavoro: "
            + (string.IsNullOrWhiteSpace(lavoro) ? "(non impostata)" : lavoro.Trim());

        ListaFile.Items.Clear();
        if (ant.RelativiCampione != null)
        {
            foreach (var rel in ant.RelativiCampione)
            {
                if (!string.IsNullOrWhiteSpace(rel))
                    ListaFile.Items.Add(rel.Trim());
            }
            if (ant.FileDaCopiare > ant.RelativiCampione.Count)
                ListaFile.Items.Add("… (+ " + (ant.FileDaCopiare - ant.RelativiCampione.Count) + " altri)");
        }

        BtnContinua.IsEnabled = ant.Ok;
        BtnBackup.IsEnabled = onBackup != null;
    }

    void Continua_OnClick(object sender, RoutedEventArgs e)
    {
        Scelta = AnteprimaEsportaScelta.Continua;
        DialogResult = true;
        Close();
    }

    void SoloAnteprima_OnClick(object sender, RoutedEventArgs e)
    {
        Scelta = AnteprimaEsportaScelta.SoloAnteprima;
        DialogResult = true;
        Close();
    }

    void Annulla_OnClick(object sender, RoutedEventArgs e)
    {
        Scelta = AnteprimaEsportaScelta.Annulla;
        DialogResult = false;
        Close();
    }

    void Backup_OnClick(object sender, RoutedEventArgs e)
    {
        _onBackup?.Invoke();
    }
}
