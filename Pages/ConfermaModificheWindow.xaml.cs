using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Pages;

public sealed class VoceConfermaFile
{
    public string Azione { get; set; } = "";
    public string Percorso { get; set; } = "";
}

/// <summary>Mostra i file della patch prima che l’utente confermi la scrittura.</summary>
public partial class ConfermaModificheWindow : Window
{
    public bool ConfermaApplicazione { get; private set; }

    public ConfermaModificheWindow(IEnumerable<string> file, string? avvisoExtra = null)
        : this(DaSoloPercorsi(file), avvisoExtra)
    {
    }

    /// <summary>Riepiloga le modifiche e mette in evidenza le creazioni o gli interventi estesi.</summary>
    public ConfermaModificheWindow(IReadOnlyList<VoceConfermaFile> voci, string? avvisoExtra = null)
    {
        InitializeComponent();
        var elenco = voci?.Where(v => v != null && !string.IsNullOrWhiteSpace(v.Percorso)).ToList()
                     ?? new List<VoceConfermaFile>();
        var nCrea = elenco.Count(v => string.Equals(v.Azione, "Creazione", StringComparison.OrdinalIgnoreCase));
        var nMod = elenco.Count - nCrea;

        TxtIntro.Text = elenco.Count == 0
            ? "Nessun file nell’elenco."
            : "Riepilogo: " + elenco.Count + " file"
              + (nCrea > 0 ? " · " + nCrea + " creazione/i" : "")
              + (nMod > 0 ? " · " + nMod + " modifica/he" : "")
              + ". Confermi la scrittura?";

        GrigliaFile.ItemsSource = elenco;
        TxtAvviso.Text = string.IsNullOrWhiteSpace(avvisoExtra)
            ? "Prima della scrittura viene salvata una copia dei file toccati. Puoi rifiutare e non cambia nulla."
            : avvisoExtra!;

        if (nCrea > 0 || elenco.Count > 6)
            TxtEliminaHint.Visibility = Visibility.Visible;

        BtnApplica.IsEnabled = elenco.Count > 0;
    }

    static IReadOnlyList<VoceConfermaFile> DaSoloPercorsi(IEnumerable<string>? file)
    {
        var lista = new List<VoceConfermaFile>();
        if (file == null)
            return lista;
        foreach (var f in file)
        {
            if (string.IsNullOrWhiteSpace(f))
                continue;
            lista.Add(new VoceConfermaFile { Azione = "Modifica", Percorso = f.Trim() });
        }
        return lista;
    }

    private void Applica_OnClick(object sender, RoutedEventArgs e)
    {
        ConfermaApplicazione = true;
        DialogResult = true;
        Close();
    }

    private void Annulla_OnClick(object sender, RoutedEventArgs e)
    {
        ConfermaApplicazione = false;
        DialogResult = false;
        Close();
    }
}
