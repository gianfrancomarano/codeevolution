using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodeMasterAI.Helper;

/// <summary>
/// Memoria di sessione leggera (cache analisi/ricerca). Niente muro di perimetro
/// da nomi progetto nello stack/domanda — stile Cursor: l'AI decide con i tool.
/// </summary>
public sealed class DialogoChatScope
{
    private readonly CacheAnalisiDialogo _cacheAnalisi = new CacheAnalisiDialogo();
    private readonly CacheRicercaDialogo _cacheRicerca = new CacheRicercaDialogo();

    /// <summary>Sempre false: niente scope automatico.</summary>
    public bool HaScope => false;

    public string Etichetta => "";

    public IReadOnlyList<string> Radici => Array.Empty<string>();

    public CacheAnalisiDialogo CacheAnalisi => _cacheAnalisi;

    public CacheRicercaDialogo CacheRicerca => _cacheRicerca;

    public void Azzera()
    {
        _cacheAnalisi.Azzera();
        _cacheRicerca.Azzera();
    }

    /// <summary>
    /// Non restringe il workspace. Allegati/Moduli restano preferiti soft nel caller.
    /// Lista vuota = intera solution aperta (come Cursor).
    /// </summary>
    public List<string> Risolvi(
        SolutionInfo? info,
        string? domanda,
        IList<string>? percorsiAllegati,
        out string descrizioneContesto)
    {
        descrizioneContesto = "";
        // Bias soft solo informativo: non è un muro.
        if (percorsiAllegati != null && percorsiAllegati.Count > 0)
        {
            var nomi = percorsiAllegati
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p =>
                {
                    try
                    {
                        return Directory.Exists(p)
                            ? Path.GetFileName(p.TrimEnd('\\', '/'))
                            : Path.GetFileName(p);
                    }
                    catch { return p; }
                })
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(12)
                .ToList();
            if (nomi.Count > 0)
            {
                descrizioneContesto =
                    "Preferiti utente (bias soft, non esclusivi): " + string.Join(", ", nomi)
                    + ". Puoi cercare in tutta l'area di lavoro con i tool.";
            }
        }
        _ = info;
        _ = domanda;
        return new List<string>();
    }

    /// <summary>Non ricostruisce perimetro da nomi nei messaggi (niente auto-scope).</summary>
    public void RicostruisciDaDomande(SolutionInfo? info, IEnumerable<string?> domandeDalPiuVecchio)
    {
        Azzera();
        _ = info;
        _ = domandeDalPiuVecchio;
    }
}
