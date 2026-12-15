using System;
using System.IO;
using System.Text;
using System.Windows;
using CodeMasterAI.Pages;
using Microsoft.Win32;

namespace CodeMasterAI.Helper;

/// <summary>Esporta/stampa l’HTML già prodotto dalla chat (nessuna riformattazione).</summary>
public static class ChatEsportaStampa
{
    public static bool EsportaHtml(Window? owner, string? html, string? nomeFileSuggerito)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Esporta chat",
            Filter = "Pagina HTML (*.html)|*.html|Tutti i file (*.*)|*.*",
            DefaultExt = ".html",
            AddExtension = true,
            FileName = SanificaNomeFile(nomeFileSuggerito) + ".html",
            OverwritePrompt = true
        };
        var ok = owner != null ? dlg.ShowDialog(owner) : dlg.ShowDialog();
        if (ok != true || string.IsNullOrWhiteSpace(dlg.FileName))
            return false;
        var corpo = string.IsNullOrWhiteSpace(html)
            ? ChatTranscriptHtml.DocumentoVuoto()
            : html!;
        File.WriteAllText(dlg.FileName, corpo, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return true;
    }

    /// <summary>Apre direttamente il dialog stampante di Windows (niente anteprima dedicata).</summary>
    public static void StampaHtml(Window? owner, string? html)
    {
        var win = new StampaChatWindow(html, stampaDiretta: true) { Owner = owner };
        win.Show();
    }

    public static string NomeSuggeritoDaTitolo(string? titolo, string prefisso = "chat")
    {
        var baseNome = SanificaNomeFile(string.IsNullOrWhiteSpace(titolo) ? prefisso : titolo!);
        return baseNome + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm");
    }

    private static string SanificaNomeFile(string? nome)
    {
        var t = (nome ?? "chat").Trim();
        if (t.Length == 0)
            t = "chat";
        foreach (var c in Path.GetInvalidFileNameChars())
            t = t.Replace(c, '_');
        if (t.Length > 80)
            t = t.Substring(0, 80);
        return t;
    }
}
