using System;

namespace CodeMasterAI.Helper;

/// <summary>
/// Avanzamento unico per risposta: due canali indipendenti (filesystem + AI),
/// totali fissati all'inizio (o solo aumentati), fatto che non resetta a metà elaborazione.
/// </summary>
public sealed class ProgressoElaborazione
{
    private readonly IProgress<(string Canale, int Fatto, int Totale, string Msg)>? _ui;
    private int _totaleFs;
    private int _fattoFs;
    private int _totaleAi;
    private int _fattoAi;

    public ProgressoElaborazione(IProgress<(string Canale, int Fatto, int Totale, string Msg)>? ui)
    {
        _ui = ui;
    }

    public int TotaleFs => _totaleFs;
    public int FattoFs => _fattoFs;
    public int TotaleAi => _totaleAi;
    public int FattoAi => _fattoAi;

    /// <summary>Imposta i totali della risposta (solo aumento se già impostati).</summary>
    public void ImpostaTotali(int totaleFs, int totaleAi)
    {
        if (totaleFs > _totaleFs)
            _totaleFs = totaleFs;
        if (totaleAi > _totaleAi)
            _totaleAi = totaleAi;
        NotificaFs("Pianificazione elaborazione…");
        NotificaAi("In attesa analisi…");
    }

    public void AggiungiTotaleFs(int delta)
    {
        if (delta <= 0)
            return;
        _totaleFs += delta;
        NotificaFs(null);
    }

    public void AggiungiTotaleAi(int delta)
    {
        if (delta <= 0)
            return;
        _totaleAi += delta;
        NotificaAi(null);
    }

    public void StepFs(string? msg = null)
    {
        if (_fattoFs < _totaleFs)
            _fattoFs++;
        else if (_totaleFs <= 0)
        {
            _totaleFs = 1;
            _fattoFs = 1;
        }
        else
            _fattoFs = _totaleFs;
        NotificaFs(msg);
    }

    public void StepAi(string? msg = null)
    {
        if (_fattoAi < _totaleAi)
            _fattoAi++;
        else if (_totaleAi <= 0)
        {
            _totaleAi = 1;
            _fattoAi = 1;
        }
        else
            _fattoAi = _totaleAi;
        NotificaAi(msg);
    }

    public void CompletaFs(string? msg = null)
    {
        if (_totaleFs <= 0)
            _totaleFs = 1;
        _fattoFs = _totaleFs;
        NotificaFs(msg ?? "Filesystem completato");
    }

    public void CompletaAi(string? msg = null)
    {
        if (_totaleAi <= 0)
            _totaleAi = 1;
        _fattoAi = _totaleAi;
        NotificaAi(msg ?? "Analisi completata");
    }

    /// <summary>Adapter per codice legacy che riporta solo (fatto,totale,msg) sul canale FS.</summary>
    public IProgress<(int Fatto, int Totale, string Msg)> ComeProgressFs()
    {
        return new Progress<(int Fatto, int Totale, string Msg)>(p =>
        {
            if (p.Totale > _totaleFs)
                _totaleFs = p.Totale;
            if (p.Fatto > _fattoFs)
                _fattoFs = Math.Min(p.Fatto, Math.Max(1, _totaleFs));
            NotificaFs(p.Msg);
        });
    }

    private void NotificaFs(string? msg) =>
        _ui?.Report(("fs", _fattoFs, Math.Max(1, _totaleFs), msg ?? ""));

    private void NotificaAi(string? msg) =>
        _ui?.Report(("ai", _fattoAi, Math.Max(1, _totaleAi), msg ?? ""));
}
