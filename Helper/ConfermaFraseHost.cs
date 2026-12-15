using System;
using System.Windows;
using Microsoft.VisualBasic;

namespace CodeMasterAI.Helper;

/// <summary>
/// Conferma SoftStore-style: messaggio + frase esatta (es. ESPORTA / ELIMINA).
/// </summary>
public static class ConfermaFraseHost
{
    public const string FraseEsporta = "ESPORTA";
    public const string FraseElimina = "ELIMINA";

    /// <summary>
    /// Chiede Yes/No e poi la frase. False = annullato o frase errata.
    /// </summary>
    public static bool Chiedi(Window? owner, string titolo, string messaggioPrima, string fraseAttesa)
    {
        var attesa = (fraseAttesa ?? "").Trim();
        if (attesa.Length == 0)
            return false;

        var msg = (messaggioPrima ?? "").Trim();
        if (msg.Length > 0)
            msg += "\n\n";
        msg += "Per confermare digita esattamente «" + attesa + "» nella finestra successiva.";

        var r = owner == null
            ? MessageBox.Show(msg, titolo, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, msg, titolo, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes)
            return false;

        var digitato = Interaction.InputBox(
            "Digita «" + attesa + "» per confermare (maiuscolo/minuscolo indifferente):",
            titolo,
            "");
        if (string.IsNullOrWhiteSpace(digitato))
            return false;

        if (!string.Equals(digitato.Trim(), attesa, StringComparison.OrdinalIgnoreCase))
        {
            var err = "Frase non corretta. Operazione annullata.";
            if (owner == null)
                MessageBox.Show(err, titolo, MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(owner, err, titolo, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        return true;
    }
}
