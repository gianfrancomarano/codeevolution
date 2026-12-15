using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Pages;

/// <summary>Chiede il nome e, quando serve, il progetto di riferimento e il tipo da creare.</summary>
internal sealed class NuovoProgettoWindow : Window
{
    private readonly ComboBox _riferimento = new() { DisplayMemberPath = "Nome" };
    private readonly ComboBox _tipo = new();
    private readonly TextBlock _etichettaTipo = new() { Text = "Tipo di progetto", Margin = new Thickness(0, 12, 0, 4) };
    private readonly TextBox _nome = new() { MaxLength = 80 };
    private readonly bool _libreria;

    internal CreazioneProgettoCli.Riferimento Riferimento => (CreazioneProgettoCli.Riferimento)_riferimento.SelectedItem;
    internal string Nome => _nome.Text.Trim();
    internal string Tipo => _libreria ? "classlib" : Riferimento.Desktop && _tipo.SelectedIndex == 0 ? "console" : Riferimento.Tipo;

    /// <summary>Preseleziona il progetto dell’Explorer o quello unico compatibile.</summary>
    internal NuovoProgettoWindow(IReadOnlyList<CreazioneProgettoCli.Riferimento> riferimenti, string? selezionato,
        bool libreria, string nomeIniziale)
    {
        _libreria = libreria;
        Title = libreria ? "Aggiungi libreria" : "Aggiungi progetto";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(16) };
        Content = panel;
        var etichettaRiferimento = new TextBlock { Text = "Progetto di riferimento", Margin = new Thickness(0, 0, 0, 4) };
        panel.Children.Add(etichettaRiferimento);
        panel.Children.Add(_riferimento);
        panel.Children.Add(_etichettaTipo);
        panel.Children.Add(_tipo);
        panel.Children.Add(new TextBlock { Text = "Nome del nuovo progetto", Margin = new Thickness(0, 12, 0, 4) });
        panel.Children.Add(_nome);
        _nome.Text = nomeIniziale;

        var pulsanti = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var annulla = new Button { Content = "Annulla", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        var crea = new Button { Content = "Crea", IsDefault = true, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        crea.Click += Conferma;
        pulsanti.Children.Add(annulla);
        pulsanti.Children.Add(crea);
        panel.Children.Add(pulsanti);

        _riferimento.SelectionChanged += (_, _) => AggiornaTipi();
        _riferimento.ItemsSource = riferimenti;
        var preferito = riferimenti.FirstOrDefault(r => string.Equals(r.Percorso, selezionato, StringComparison.OrdinalIgnoreCase));
        _riferimento.SelectedItem = preferito ?? (riferimenti.Count == 1 ? riferimenti[0] : null);
        if (riferimenti.Count == 1 || preferito != null)
            etichettaRiferimento.Visibility = _riferimento.Visibility = Visibility.Collapsed;
        AggiornaTipi();
        Loaded += (_, _) => (_riferimento.SelectedItem == null ? (Control)_riferimento : _nome).Focus();
    }

    /// <summary>Mostra la scelta Console o Eseguibile soltanto per il riferimento desktop.</summary>
    private void AggiornaTipi()
    {
        var riferimento = _riferimento.SelectedItem as CreazioneProgettoCli.Riferimento;
        var mostra = !_libreria && riferimento?.Desktop == true;
        _tipo.Visibility = _etichettaTipo.Visibility = mostra ? Visibility.Visible : Visibility.Collapsed;
        if (mostra)
        {
            _tipo.ItemsSource = new[] { "Progetto Console", riferimento!.Tipo == "wpf" ? "Progetto Eseguibile (WPF)" : "Progetto Eseguibile (Windows Forms)" };
            _tipo.SelectedIndex = 1;
        }
    }

    /// <summary>Conferma la scelta soltanto se riferimento e nome sono validi.</summary>
    private void Conferma(object sender, RoutedEventArgs e)
    {
        if (_riferimento.SelectedItem == null || !CreazioneProgettoCli.NomeValido(Nome))
        {
            MessageBox.Show(this, "Seleziona il riferimento e indica un nome valido, per esempio Servizi.Comuni.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }
}
