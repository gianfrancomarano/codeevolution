using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeMasterAI.Helper;

/// <summary>
/// Cache di ricerca Roslyn/FS legata al contesto chat (RAM).
/// Azzerata con Svuota / nuova chat / cambio solution.
/// </summary>
public sealed class CacheRicercaDialogo
{
    private string _chiaveSolution = "";
    private readonly Dictionary<string, List<string>> _simboloAFile =
        new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _simboliNonTrovati =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _fileEspansi =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _terminiTema =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public bool HaContesto =>
        _terminiTema.Count > 0 || _fileEspansi.Count > 0 || _simboloAFile.Count > 0;

    public string ChiaveSolution => _chiaveSolution ?? "";

    public IReadOnlyCollection<string> FileEspansi => _fileEspansi;

    public IReadOnlyCollection<string> TerminiTema => _terminiTema;

    public void Azzera()
    {
        _chiaveSolution = "";
        _simboloAFile.Clear();
        _simboliNonTrovati.Clear();
        _fileEspansi.Clear();
        _terminiTema.Clear();
    }

    public IReadOnlyDictionary<string, List<string>> SnapshotSimboloAFile => _simboloAFile;
    public IReadOnlyCollection<string> SnapshotSimboliAssenti => _simboliNonTrovati;

    /// <summary>Ripristino da store (fingerprint già validato dal caller).</summary>
    public void Ripristina(
        string chiaveSolution,
        IEnumerable<KeyValuePair<string, IList<string>>>? simboloAFile,
        IEnumerable<string>? simboliAssenti,
        IEnumerable<string>? fileEspansi,
        IEnumerable<string>? terminiTema)
    {
        Azzera();
        _chiaveSolution = chiaveSolution ?? "";
        if (simboloAFile != null)
        {
            foreach (var kv in simboloAFile)
            {
                if (string.IsNullOrWhiteSpace(kv.Key))
                    continue;
                RegistraTrovato(kv.Key, kv.Value);
            }
        }
        if (simboliAssenti != null)
        {
            foreach (var s in simboliAssenti)
                RegistraAssente(s);
        }
        AggiungiFileEspansi(fileEspansi);
        ImpostaOAggiornaTema(terminiTema, null);
    }

    public void AssicuraSolution(string? solutionDir)
    {
        var chiave = NormalizzaRadice(solutionDir);
        if (string.IsNullOrEmpty(chiave))
            return;
        if (string.IsNullOrEmpty(_chiaveSolution))
        {
            _chiaveSolution = chiave;
            return;
        }
        if (!string.Equals(_chiaveSolution, chiave, StringComparison.OrdinalIgnoreCase))
            Azzera();
        _chiaveSolution = chiave;
    }

    public bool ProvaRisolto(string simbolo, out IReadOnlyList<string> files)
    {
        files = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(simbolo))
            return false;
        if (_simboloAFile.TryGetValue(simbolo.Trim(), out var lista) && lista != null && lista.Count > 0)
        {
            files = lista;
            return true;
        }
        return false;
    }

    public bool EMarcatoAssente(string simbolo)
    {
        return !string.IsNullOrWhiteSpace(simbolo) && _simboliNonTrovati.Contains(simbolo.Trim());
    }

    public void RegistraTrovato(string simbolo, IEnumerable<string>? files)
    {
        if (string.IsNullOrWhiteSpace(simbolo))
            return;
        var key = simbolo.Trim();
        _simboliNonTrovati.Remove(key);
        var lista = new List<string>();
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (files != null)
        {
            foreach (var f in files)
            {
                if (string.IsNullOrWhiteSpace(f))
                    continue;
                string full;
                try { full = Path.GetFullPath(f); }
                catch { continue; }
                if (!visti.Add(full))
                    continue;
                lista.Add(full);
                _fileEspansi.Add(full);
            }
        }
        _simboloAFile[key] = lista;
        if (lista.Count == 0)
            _simboliNonTrovati.Add(key);
    }

    public void RegistraAssente(string simbolo)
    {
        if (string.IsNullOrWhiteSpace(simbolo))
            return;
        var key = simbolo.Trim();
        _simboloAFile.Remove(key);
        _simboliNonTrovati.Add(key);
    }

    public void AggiungiFileEspansi(IEnumerable<string>? files)
    {
        if (files == null)
            return;
        foreach (var f in files)
        {
            if (string.IsNullOrWhiteSpace(f))
                continue;
            try { _fileEspansi.Add(Path.GetFullPath(f)); }
            catch { /* ignore */ }
        }
    }

    public void ImpostaOAggiornaTema(IEnumerable<string>? termini, IEnumerable<string>? files)
    {
        // Il tema si accumula nel filo (max 80 termini): una domanda nuova non deve cancellare
        // i riferimenti già stabiliti, altrimenti i follow-up tornano «fuori tema».
        const int maxTermini = 80;
        if (termini != null)
        {
            foreach (var t in termini)
            {
                if (_terminiTema.Count >= maxTermini)
                    break;
                if (!string.IsNullOrWhiteSpace(t) && t.Trim().Length >= 3)
                    _terminiTema.Add(t.Trim());
            }
        }
        if (files != null && _terminiTema.Count < maxTermini)
        {
            foreach (var f in files)
            {
                if (_terminiTema.Count >= maxTermini)
                    break;
                if (string.IsNullOrWhiteSpace(f))
                    continue;
                var nome = Path.GetFileNameWithoutExtension(f);
                if (!string.IsNullOrWhiteSpace(nome) && nome.Length >= 3)
                    _terminiTema.Add(nome);
            }
        }
        AggiungiFileEspansi(files);
    }

    private static string NormalizzaRadice(string? dir)
    {
        if (dir == null || string.IsNullOrWhiteSpace(dir))
            return "";
        var d = dir!.Trim();
        try { return Path.GetFullPath(d).TrimEnd('\\', '/').ToLowerInvariant(); }
        catch { return d.ToLowerInvariant(); }
    }
}
