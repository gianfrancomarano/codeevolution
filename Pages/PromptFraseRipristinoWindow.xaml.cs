using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using CodeMasterAI.AppCode;

namespace CodeMasterAI.Pages;

public partial class PromptFraseRipristinoWindow : Window
{
    private readonly string[] _frasiAmmesse;
    private readonly bool _maiuscoloEsatto;
    public bool Confermato { get; private set; }

    public PromptFraseRipristinoWindow()
        : this(new[] { "RIPRISTINA" }, maiuscoloEsatto: true)
    {
    }

    public PromptFraseRipristinoWindow(string fraseRichiesta)
        : this(new[] { fraseRichiesta }, maiuscoloEsatto: true)
    {
    }

    /// <param name="maiuscoloEsatto">true = match Ordinal (es. RIPRISTINA); false = ignore case (confermo/ok/esegui).</param>
    public PromptFraseRipristinoWindow(IEnumerable<string> frasiAmmesse, bool maiuscoloEsatto)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _maiuscoloEsatto = maiuscoloEsatto;
        _frasiAmmesse = (frasiAmmesse ?? Array.Empty<string>())
            .Where(f => !string.IsNullOrWhiteSpace(f))
            .Select(f => f.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (_frasiAmmesse.Length == 0)
            _frasiAmmesse = new[] { "RIPRISTINA" };
        var elenco = string.Join(" / ", _frasiAmmesse);
        Title = "Conferma — " + elenco;
        Loaded += (_, __) =>
        {
            TxtIstruzioni.Text = _maiuscoloEsatto
                ? "Per confermare, digita esattamente " + elenco + " (maiuscolo) e premi Conferma."
                : "Per applicare le modifiche digita una di queste frasi: " + elenco
                  + " (minuscolo o maiuscolo) e premi Conferma.";
            TxtFrase.Focus();
        };
    }

    private void Ok_OnClick(object sender, RoutedEventArgs e)
    {
        var digitato = (TxtFrase.Text ?? "").Trim();
        var ok = _maiuscoloEsatto
            ? _frasiAmmesse.Any(f => string.Equals(digitato, f, StringComparison.Ordinal))
            : _frasiAmmesse.Any(f => string.Equals(digitato, f, StringComparison.OrdinalIgnoreCase));
        if (!ok)
        {
            MessageBox.Show(this,
                "Digita una di queste parole: " + string.Join(", ", _frasiAmmesse) + ".",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Confermato = true;
        DialogResult = true;
        Close();
    }

    private void Annulla_OnClick(object sender, RoutedEventArgs e)
    {
        Confermato = false;
        DialogResult = false;
        Close();
    }
}
