using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Pages;

public partial class SchedaSessioneWindow : Window
{
    private readonly SolutionInfo? _info;

    public SchedaSessioneWindow(SolutionInfo? info)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _info = info;
        CaricaDaScheda(SchedaSessioneRuntime.Istantanea());
        AggiornaPlaceholder();
    }

    private void CaricaDaScheda(SchedaSessione scheda)
    {
        scheda ??= new SchedaSessione();
        TxtObiettivo.Text = scheda.Obiettivo ?? "";
        TxtDecisioni.Text = UnisciRighe(scheda.Decisioni);
        TxtVincoli.Text = UnisciRighe(scheda.Vincoli);
        TxtPuntiAperti.Text = UnisciRighe(scheda.PuntiAperti);
        TxtFileInLavoro.Text = UnisciRighe(scheda.FileInLavoro);
        AggiornaPlaceholder();
    }

    private void Campo_OnTextChanged(object sender, TextChangedEventArgs e)
        => AggiornaPlaceholder();

    private void AggiornaPlaceholder()
    {
        ImpostaPlaceholder(PhObiettivo, TxtObiettivo);
        ImpostaPlaceholder(PhDecisioni, TxtDecisioni);
        ImpostaPlaceholder(PhVincoli, TxtVincoli);
        ImpostaPlaceholder(PhPuntiAperti, TxtPuntiAperti);
        ImpostaPlaceholder(PhFileInLavoro, TxtFileInLavoro);
    }

    private static void ImpostaPlaceholder(TextBlock? ph, TextBox? campo)
    {
        if (ph == null || campo == null)
            return;
        ph.Visibility = string.IsNullOrEmpty(campo.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private SchedaSessione LeggiSchedaDaCampi()
    {
        var s = new SchedaSessione
        {
            Obiettivo = (TxtObiettivo.Text ?? "").Trim(),
            Decisioni = SpezzaRighe(TxtDecisioni.Text),
            Vincoli = SpezzaRighe(TxtVincoli.Text),
            PuntiAperti = SpezzaRighe(TxtPuntiAperti.Text),
            FileInLavoro = SpezzaRighe(TxtFileInLavoro.Text),
            AggiornataUtc = DateTime.UtcNow
        };
        s.Normalizza();
        return s;
    }

    private static string UnisciRighe(IEnumerable<string>? voci)
    {
        if (voci == null)
            return "";
        return string.Join(Environment.NewLine, voci.Where(v => !string.IsNullOrWhiteSpace(v)));
    }

    private static List<string> SpezzaRighe(string? testo)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(testo))
            return list;
        foreach (var riga in testo.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var t = riga.Trim();
            if (t.StartsWith("- ", StringComparison.Ordinal))
                t = t.Substring(2).Trim();
            if (t.Length > 0)
                list.Add(t);
        }
        return list;
    }

    private void Salva_OnClick(object sender, RoutedEventArgs e)
    {
        if (_info == null)
        {
            MessageBox.Show(this, "Apri prima una soluzione o una cartella.",
                "Sessione attiva", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SchedaSessioneRuntime.Imposta(_info, LeggiSchedaDaCampi());
        DialogResult = true;
        Close();
    }

    private void Azzera_OnClick(object sender, RoutedEventArgs e)
    {
        var r = MessageBox.Show(this,
            "Svuotare la sessione attiva? L’assistente non avrà più questa memoria sul lavoro in corso.",
            "Sessione attiva", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes)
            return;

        SchedaSessioneRuntime.Azzera(_info);
        CaricaDaScheda(new SchedaSessione());
    }

    private void Annulla_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
