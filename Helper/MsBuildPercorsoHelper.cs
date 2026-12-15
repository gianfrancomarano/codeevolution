using System.Windows;

namespace CodeMasterAI.Helper;

/// <summary>Verifica la disponibilità di MSBuild rilevato automaticamente sul PC.</summary>
public static class MsBuildPercorsoHelper
{
    public const string MessaggioIndicazioniCompatibilita =
        "MSBuild viene rilevato automaticamente. Il percorso non è più una preferenza globale: "
        + "ogni compilazione parte dalla cartella del progetto attivo, così MSBuild può leggere "
        + "il global.json e gli SDK richiesti dalla solution.";

    public static bool HaMsBuild()
        => !string.IsNullOrWhiteSpace(SoluzioneCompilaHelper.TrovaMsBuild());

    public static bool AssicuraMsBuildConDialog(Window? owner)
    {
        if (HaMsBuild())
            return true;

        const string testo =
            "CodeMasterAI non ha trovato MSBuild sul PC.\n\n"
            + "Installa Visual Studio Community, Professional o Enterprise con il carico "
            + "di lavoro «Sviluppo di applicazioni .NET desktop», quindi riapri la compilazione.";
        if (owner != null)
            MessageBox.Show(owner, testo, "MSBuild non disponibile", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(testo, "MSBuild non disponibile", MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }
}
