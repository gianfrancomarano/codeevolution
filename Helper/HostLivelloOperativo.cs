using SoftStoreHelper;

namespace CodeMasterAI.Helper;

/// <summary>
/// Tetto capacità CodeMasterAI da licenza SoftStore (cumulativo).
/// Prova TRIAL = tetto Analisi (niente scrittura sorgenti), indipendente da livelloOperativo=0 del payload.
/// Commerciale: 1=Analisi, 2=Analisi+Manutenzione, 3 o &lt;=0 = tutto.
/// </summary>
public static class HostLivelloOperativo
{
    public const int TettoAnalisi = 1;
    public const int TettoManutenzione = 2;
    public const int TettoSviluppo = 3;

    /// <summary>Tetto corrente 1..3 (DEBUG = pieno).</summary>
    public static int TettoCorrente()
    {
        if (AvvioSessioneHost.ModalitaSviluppo)
            return TettoSviluppo;

        if (AvvioSessioneHost.Modalita == ModalitaLicenzaHost.TrialAttiva
            || HostLicenza.ETrialAttivo())
            return TettoAnalisi;

        if (!HostLicenza.HaLicenzaCommerciale())
            return TettoAnalisi;

        var locale = HostLicenza.CaricaLocale();
        var lo = locale.Contract?.Licenza?.LivelloOperativo ?? 0;
        if (lo <= 0)
            return TettoSviluppo;
        if (lo > TettoSviluppo)
            return TettoSviluppo;
        return lo;
    }

    public static int LivelloRichiesto(ModalitaLavoro modalita)
    {
        switch (modalita)
        {
            case ModalitaLavoro.Manutenzione:
                return TettoManutenzione;
            case ModalitaLavoro.Sviluppo:
                return TettoSviluppo;
            default:
                return TettoAnalisi;
        }
    }

    public static bool EConsentita(ModalitaLavoro modalita)
        => LivelloRichiesto(modalita) <= TettoCorrente();

    public static ModalitaLavoro ModalitaMassima()
    {
        var tetto = TettoCorrente();
        if (tetto >= TettoSviluppo)
            return ModalitaLavoro.Sviluppo;
        if (tetto >= TettoManutenzione)
            return ModalitaLavoro.Manutenzione;
        return ModalitaLavoro.Analisi;
    }

    public static ModalitaLavoro Clampa(ModalitaLavoro modalita)
        => EConsentita(modalita) ? modalita : ModalitaMassima();

    /// <summary>Testo utente per Preferenze / Scelta ruolo (niente dettagli tecnici SoftStore).</summary>
    public static string MessaggioLimiteUtente()
    {
        if (AvvioSessioneHost.ModalitaSviluppo)
            return "";

        if (AvvioSessioneHost.Modalita == ModalitaLicenzaHost.TrialAttiva
            || HostLicenza.ETrialAttivo())
            return "Periodo di prova: puoi analizzare la solution, ma non modificare i sorgenti.";

        var tetto = TettoCorrente();
        if (tetto >= TettoSviluppo)
            return "";
        if (tetto >= TettoManutenzione)
            return "La licenza include Analisi e Manutenzione. Per Sviluppo serve una licenza superiore.";
        return "La licenza include solo Analisi (niente modifiche ai sorgenti).";
    }

    public static string EtichettaTettoBreve()
    {
        switch (TettoCorrente())
        {
            case TettoManutenzione:
                return "Analisi + Manutenzione";
            case TettoSviluppo:
                return "Tutto compreso";
            default:
                return "Solo Analisi";
        }
    }

    public static string MessaggioModalitaNonInclusa(ModalitaLavoro modalita)
    {
        if (AvvioSessioneHost.Modalita == ModalitaLicenzaHost.TrialAttiva
            || HostLicenza.ETrialAttivo())
            return "In prova non puoi modificare i sorgenti. Attiva una licenza che includa Manutenzione o Sviluppo.";

        return "La licenza non include la modalità «"
               + ModalitaLavoroPolicy.Etichetta(modalita)
               + "». Livello attuale: "
               + EtichettaTettoBreve()
               + ".";
    }
}
