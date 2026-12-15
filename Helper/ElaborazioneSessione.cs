using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace CodeMasterAI.Helper;

/// <summary>
/// Pannello Elaborazione: elenco univoco dei file toccati dall’ultima risposta chat.
/// Si azzera a nuova domanda e con Svuota.
/// </summary>
public sealed class ElaborazioneSessione : INotifyPropertyChanged
{
    private string _idScambio = "";
    private string _statoCorrente = "Nessun file elaborato.";
    private bool _inCorso;
    private bool _pannelloEspanso = true;
    private string? _radiceSoluzione;

    public string IdScambio
    {
        get => _idScambio;
        private set { if (_idScambio == value) return; _idScambio = value ?? ""; OnPropertyChanged(); }
    }
    public string StatoCorrente
    {
        get => _statoCorrente;
        private set { if (_statoCorrente == value) return; _statoCorrente = value ?? ""; OnPropertyChanged(); }
    }
    public bool InCorso
    {
        get => _inCorso;
        private set { if (_inCorso == value) return; _inCorso = value; OnPropertyChanged(); }
    }
    public bool PannelloEspanso
    {
        get => _pannelloEspanso;
        set { if (_pannelloEspanso == value) return; _pannelloEspanso = value; OnPropertyChanged(); }
    }

    /// <summary>Path relativi univoci (ultima risposta).</summary>
    public ObservableCollection<string> FileElaborati { get; } = new ObservableCollection<string>();

    /// <summary>Compat binding: stessa collezione dei file.</summary>
    public ObservableCollection<string> Passi => FileElaborati;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void ImpostaRadice(string? radiceSoluzione) =>
        _radiceSoluzione = string.IsNullOrWhiteSpace(radiceSoluzione) ? null : radiceSoluzione!.Trim();

    public void AzzeraTutto()
    {
        IdScambio = "";
        InCorso = false;
        FileElaborati.Clear();
        StatoCorrente = "Nessun file elaborato.";
    }

    public void IniziaScambio(string idScambio, string? domanda)
    {
        _ = domanda;
        IdScambio = idScambio ?? "";
        InCorso = true;
        FileElaborati.Clear();
        StatoCorrente = "In corso…";
        PannelloEspanso = true;
    }

    /// <summary>Aggiunge un file elaborato (path relativo univoco). Ignora vuoti/duplicati.</summary>
    public void AggiungiFile(string? percorso)
    {
        var rel = NormalizzaRelativo(percorso);
        if (rel.Length == 0)
            return;
        foreach (var esistente in FileElaborati)
        {
            if (string.Equals(esistente, rel, StringComparison.OrdinalIgnoreCase))
            {
                StatoCorrente = rel;
                return;
            }
        }
        FileElaborati.Add(rel);
        StatoCorrente = rel;
    }

    /// <summary>Compat: non più passi ambigui — se sembra un path, registra il file.</summary>
    public void AggiungiPasso(string passo)
    {
        if (string.IsNullOrWhiteSpace(passo))
            return;
        var t = passo.Trim();
        // Solo aggiorna stato se non è un path/tool file.
        if (SembraPathFile(t))
        {
            AggiungiFile(EstraiPathDaPasso(t));
            return;
        }
        if (t.StartsWith("TOOL LEGGI ", StringComparison.OrdinalIgnoreCase))
        {
            var resto = t.Substring("TOOL LEGGI ".Length).Trim();
            var path = resto.Split(' ')[0];
            AggiungiFile(path);
            return;
        }
        if (t.StartsWith("TOOL CERCA ", StringComparison.OrdinalIgnoreCase))
            return;
        StatoCorrente = t;
    }

    public void Completa(string? statoFinale = null)
    {
        InCorso = false;
        if (!string.IsNullOrWhiteSpace(statoFinale)
            && (statoFinale!.IndexOf("Errore", StringComparison.OrdinalIgnoreCase) >= 0
                || statoFinale.IndexOf("Annull", StringComparison.OrdinalIgnoreCase) >= 0))
        {
            StatoCorrente = statoFinale.Trim();
            return;
        }
        var n = FileElaborati.Count;
        StatoCorrente = n == 0
            ? "Nessun file elaborato."
            : (n == 1 ? "1 file elaborato." : n + " file elaborati.");
    }

    private string NormalizzaRelativo(string? percorso)
    {
        var t = (percorso ?? "").Trim().Trim('"');
        if (t.Length == 0)
            return "";
        t = t.Replace('/', '\\');
        if (!string.IsNullOrWhiteSpace(_radiceSoluzione))
        {
            try
            {
                var full = Path.IsPathRooted(t) ? Path.GetFullPath(t) : Path.GetFullPath(Path.Combine(_radiceSoluzione!, t));
                var root = Path.GetFullPath(_radiceSoluzione!);
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    t = full.Substring(root.Length).TrimStart('\\', '/');
            }
            catch { /* lascia t */ }
        }
        return t;
    }

    private static bool SembraPathFile(string t)
    {
        if (t.IndexOf('\\') >= 0 || t.IndexOf('/') >= 0)
            return true;
        var ext = Path.GetExtension(t);
        return ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".vb", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".xaml", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
               || ext.Equals(".vbproj", StringComparison.OrdinalIgnoreCase);
    }

    private static string EstraiPathDaPasso(string t)
    {
        // "path:12 — estratto" o solo path
        var i = t.IndexOf(':');
        if (i > 2 && i < t.Length - 1 && char.IsDigit(t[i + 1]))
            return t.Substring(0, i).Trim();
        return t;
    }

    private void OnPropertyChanged([CallerMemberName] string? n = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
