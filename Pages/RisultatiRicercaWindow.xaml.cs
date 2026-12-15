using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using CustomWPFControls;

namespace CodeMasterAI.Pages;

public partial class RisultatiRicercaWindow : ThemedWindow
{
    public HitRicercaContenuto? Selezionato { get; private set; }
    public bool ApriInVs { get; private set; }

    public RisultatiRicercaWindow()
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
    }

    public void Imposta(string query, IReadOnlyList<HitRicercaContenuto> hits)
    {
        TxtTitolo.Text = "Contenuto «" + query + "» — " + hits.Count + " risultati";
        Lista.ItemsSource = hits;
        if (hits.Count > 0)
            Lista.SelectedIndex = 0;
    }

    private void Apri_OnClick(object sender, RoutedEventArgs e) => Conferma(apriInVs: true);

    private void Chiudi_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Lista_OnMouseDoubleClick(object sender, MouseButtonEventArgs e) =>
        Conferma(apriInVs: true);

    private void Conferma(bool apriInVs)
    {
        Selezionato = Lista.SelectedItem as HitRicercaContenuto;
        if (Selezionato == null)
            return;
        ApriInVs = apriInVs;
        DialogResult = true;
        Close();
    }
}
