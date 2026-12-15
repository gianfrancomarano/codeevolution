using System;
using System.Threading;
using System.Threading.Tasks;
using AgentAiHelper.Models;
using AgentAiHelper.Services;
using SoftStoreHelper;

namespace CodeMasterAI.Helper;

public enum ModalitaLicenzaHost
{
    /// <summary>Licenza commerciale attiva: limiti solo da file SoftStore.</summary>
    Commerciale = 0,
    /// <summary>Prova entro 30 giorni, una macchina SoftStore; API key SoftStore in RAM.</summary>
    TrialAttiva = 1,
    /// <summary>Prova scaduta: app bloccata fino ad attivazione licenza.</summary>
    TrialScaduta = 2,
    /// <summary>Nessuna info utilizzabile (offline / errore).</summary>
    NonDisponibile = 3
}

/// <summary>
/// SoftStore/AI/licenza si risolvono <b>solo all'avvio</b> (o in DEBUG senza valutazione licenza).
/// </summary>
public static class AvvioSessioneHost
{
    public const int GiorniTrial = 30;

    public static ModalitaLicenzaHost Modalita { get; private set; } = ModalitaLicenzaHost.NonDisponibile;
    public static string MessaggioStato { get; private set; } = "";
    public static ConsultaAiConfig? ConfigAiSoftStoreInRam { get; private set; }

#if DEBUG
    /// <summary>Build Debug: nessuna valutazione licenza; funzionalità sbloccate.</summary>
    public static bool ModalitaSviluppo => true;
#else
    public static bool ModalitaSviluppo => false;
#endif

    /// <summary>True se l'app non può essere usata senza attivare licenza (prova scaduta).</summary>
    public static bool AppBloccataSenzaLicenza =>
        !ModalitaSviluppo && Modalita == ModalitaLicenzaHost.TrialScaduta;

    public static async Task EseguiAsync(
        CancellationToken cancellationToken = default,
        IProgress<(int Pct, string Msg)>? progress = null)
    {
        ConfigAiSoftStoreInRam = null;
        MessaggioStato = "";
        void Step(int pct, string msg) => progress?.Report((pct, msg));

        try
        {
#if DEBUG
            // Messaggio tecnico solo in log interno / Step splash — mai in barra stato chat utente.
            Step(10, "DEBUG: salto valutazione licenza SoftStore.");
            Modalita = ModalitaLicenzaHost.TrialAttiva;
            MessaggioStato = "";
            Step(40, "Credenziali AI SoftStore (opzionale, non bloccante)…");
            try
            {
                await CaricaApiKeySoftStoreInRamAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // timeout: ok in DEBUG
            }
            catch
            {
                // best effort
            }
            Step(75, ConfigAiSoftStoreInRam != null
                ? "Sessione AI: SoftStore o preferenze locali…"
                : "Sessione AI: solo preferenze locali…");
            SessioneAiRuntime.Prepara();
            Step(90, SessioneAiRuntime.Config != null
                ? "Servizio AI pronto (cache avvio)."
                : "Servizio AI: configura Preferenze se serve.");
            return;
#else
            Step(8, "Lettura licenza SoftStore locale…");
            var localePrima = HostLicenza.CaricaLocale();
            if (localePrima.IsUsable && !TrialActivationPolicy.IsTrialLicense(localePrima))
            {
                Modalita = ModalitaLicenzaHost.Commerciale;
                MessaggioStato = "Licenza commerciale attiva.";
                Step(70, "Licenza commerciale: ok.");
                Step(80, "Preparazione sessione AI…");
                SessioneAiRuntime.Prepara();
                Step(90, "Sessione AI pronta.");
                return;
            }

            Step(25, "Registrazione / verifica periodo di prova (SoftStore)…");
            var dopoEnsure = await TrialActivationPolicy.EnsureAsync(
                new TrialActivationClient(HostLicenza.OpzioniClient()),
                HostLicenza.CreaStore(),
                HostConfig.CodiceApp,
                HostLicenza.MachineId,
                HostLicenza.Crypto(),
                giorniTrial: GiorniTrial,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            Step(55, "Valutazione esito licenza…");
            if (dopoEnsure.IsUsable && !TrialActivationPolicy.IsTrialLicense(dopoEnsure))
            {
                Modalita = ModalitaLicenzaHost.Commerciale;
                MessaggioStato = "Licenza commerciale attiva.";
                Step(80, "Preparazione sessione AI…");
                SessioneAiRuntime.Prepara();
                Step(90, "Sessione AI pronta.");
                return;
            }

            if (dopoEnsure.Validity == LicenseOfflineValidity.Expired
                || (dopoEnsure.IsUsable && TrialActivationPolicy.IsTrialLicense(dopoEnsure) && IsTrialScaduta(dopoEnsure)))
            {
                Modalita = ModalitaLicenzaHost.TrialScaduta;
                MessaggioStato = "Periodo di prova terminato (" + GiorniTrial
                    + " giorni). Attiva una licenza SoftStore per usare l'applicazione.";
                Step(80, "Periodo di prova scaduto — app bloccata.");
                SessioneAiRuntime.Prepara();
                return;
            }

            if (dopoEnsure.IsUsable && TrialActivationPolicy.IsTrialLicense(dopoEnsure))
            {
                Modalita = ModalitaLicenzaHost.TrialAttiva;
                MessaggioStato = "Periodo di prova attivo (max " + GiorniTrial
                    + " giorni, una macchina).";
                Step(70, "Credenziali AI di prova SoftStore…");
                await CaricaApiKeySoftStoreInRamAsync(cancellationToken).ConfigureAwait(false);
                Step(80, "Preparazione sessione AI…");
                SessioneAiRuntime.Prepara();
                Step(90, SessioneAiRuntime.Config != null
                    ? "Servizio AI pronto."
                    : "Prova attiva; configura AI se le credenziali non sono disponibili.");
                return;
            }

            Modalita = ModalitaLicenzaHost.TrialAttiva;
            MessaggioStato = "Nessuna licenza locale: uso API SoftStore in prova (max "
                + GiorniTrial + " giorni, una macchina).";
            Step(70, "Nessuna licenza locale: richiesta credenziali AI SoftStore…");
            await CaricaApiKeySoftStoreInRamAsync(cancellationToken).ConfigureAwait(false);
            if (ConfigAiSoftStoreInRam == null)
            {
                Modalita = ModalitaLicenzaHost.NonDisponibile;
                MessaggioStato = "Impossibile ottenere la chiave AI SoftStore. Verifica la connessione o configura AI.";
            }
            Step(80, "Preparazione sessione AI…");
            SessioneAiRuntime.Prepara();
            Step(90, "Sessione AI pronta.");
#endif
        }
        catch (OperationCanceledException)
        {
            if (ModalitaSviluppo)
            {
                Modalita = ModalitaLicenzaHost.TrialAttiva;
                MessaggioStato = "";
                Step(85, "DEBUG: timeout rete; continuo offline.");
            }
            else
            {
                Modalita = ModalitaLicenzaHost.NonDisponibile;
                MessaggioStato = "Avvio SoftStore in timeout: continuo offline; puoi attivare o configurare AI dopo.";
                Step(85, MessaggioStato);
            }
            SessioneAiRuntime.Prepara();
        }
        catch (Exception ex)
        {
            if (ModalitaSviluppo)
            {
                Modalita = ModalitaLicenzaHost.TrialAttiva;
                MessaggioStato = "";
                Step(85, "DEBUG: SoftStore non usato (" + ex.Message + ").");
            }
            else
            {
                Modalita = ModalitaLicenzaHost.NonDisponibile;
                MessaggioStato = "Avvio SoftStore non riuscito: " + ex.Message;
                Step(85, MessaggioStato);
            }
            SessioneAiRuntime.Prepara();
        }
    }

#if !DEBUG
    private static bool IsTrialScaduta(LicenseLocalLoadResult locale)
    {
        try
        {
            if (locale.Snapshot != null && LicenseActivationSnapshotParser.IsExpired(locale.Snapshot, DateTime.UtcNow))
                return true;
            var raw = locale.Snapshot?.Licenza.DataScadenza ?? locale.Contract?.Licenza.DataScadenza;
            if (string.IsNullOrWhiteSpace(raw))
                return false;
            if (!DateTime.TryParse(raw, out var scade))
                return false;
            return DateTime.UtcNow.Date > scade.ToUniversalTime().Date;
        }
        catch
        {
            return false;
        }
    }
#endif

    private static async Task CaricaApiKeySoftStoreInRamAsync(CancellationToken cancellationToken)
    {
        try
        {
            var client = new AiCredentialsClient(HostLicenza.OpzioniClient());
            var risposta = await client.GetAsync(new HostLicenseProofRequest
            {
                ProductCode = HostConfig.CodiceApp,
                LicenseKey = TrialActivationPolicy.LicenseTypeCode,
                IdMacchina = HostLicenza.MachineId
            }, cancellationToken).ConfigureAwait(false);

            if (!risposta.Success || !risposta.Enabled
                || string.IsNullOrWhiteSpace(risposta.BaseUrl)
                || string.IsNullOrWhiteSpace(risposta.ModelId))
            {
                ConfigAiSoftStoreInRam = null;
                if (!string.IsNullOrWhiteSpace(risposta.Error) && !ModalitaSviluppo)
                    MessaggioStato = (MessaggioStato + " " + risposta.Error).Trim();
                return;
            }

            ConfigAiSoftStoreInRam = ConsultaAiConfigDaSoftStore.DaRisposta(risposta);
            ConfigAiSoftStoreInRam.OrigineCredenziali = OrigineCredenzialiConsultaAi.Licenza;
        }
        catch (Exception ex)
        {
            ConfigAiSoftStoreInRam = null;
            if (!ModalitaSviluppo)
                MessaggioStato = (MessaggioStato + " Key SoftStore: " + ex.Message).Trim();
        }
    }
}
