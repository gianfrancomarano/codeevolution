using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CodeMasterAI.Pages;

namespace CodeMasterAI.Helper;

/// <summary>Apre un file sorgente secondo la preferenza host (sistema o editor interno).</summary>
public static class ApriSorgenteHost
{
    public static void Apri(Window? owner, string percorso, int riga = 1, SolutionInfo? info = null)
    {
        if (string.IsNullOrWhiteSpace(percorso) || !File.Exists(percorso))
        {
            if (owner != null)
                MessageBox.Show(owner, "File non trovato:\n" + percorso, "Apri sorgente",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var mode = PreferenzeHostStore.CaricaApriSorgenti();
        if (mode == ApriSorgentiDestinazione.EditorInterno)
        {
            SourceEditorWindow.Apri(owner, percorso, Math.Max(1, riga), info);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(percorso) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            if (owner != null)
                MessageBox.Show(owner, ex.Message, "Apri sorgente", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
