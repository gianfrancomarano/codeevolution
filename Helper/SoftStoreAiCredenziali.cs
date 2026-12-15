using System.Threading;
using System.Threading.Tasks;
using AgentAiHelper.Models;
using SoftStoreHelper;

namespace CodeMasterAI.Helper;

/// <summary>
/// Risolve la config AI <b>solo dalla RAM di avvio</b> o dalle preferenze utente.
/// Nessuna chiamata SoftStore in chat.
/// </summary>
public static class SoftStoreAiCredenziali
{
    public static Task<EsitoChiaveAi> RisolviEsitoAsync(
        ConsultaAiConfig? preferenzeUtente,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var apiKey = (preferenzeUtente?.ApiKey ?? string.Empty).Trim();
        var baseUrl = (preferenzeUtente?.BaseUrl ?? string.Empty).Trim();
        var modelId = (preferenzeUtente?.ModelId ?? string.Empty).Trim();
        // Config Impostazioni AI dell'host: sempre prima di SoftStore (chiave facoltativa).
        if (AiCredentialResolver.HasActiveLocalConfig(apiKey, baseUrl, modelId))
        {
            return Task.FromResult(EsitoChiaveAi.ConfigurazioneUtente(new AiCredentialsResponse
            {
                Success = true,
                Source = AiCredentialSource.Local,
                Enabled = true,
                ProviderType = (preferenzeUtente?.ProviderType ?? "").Trim(),
                BaseUrl = baseUrl,
                ModelId = modelId,
                ApiKey = apiKey
            }));
        }

        if (!AvvioSessioneHost.ModalitaSviluppo
            && AvvioSessioneHost.Modalita == ModalitaLicenzaHost.Commerciale)
        {
            return Task.FromResult(EsitoChiaveAi.NonDisponibile(
                "Con licenza commerciale configura il servizio AI (URL, modello e chiave API) dal pulsante AI."));
        }

        if (!AvvioSessioneHost.ModalitaSviluppo
            && AvvioSessioneHost.AppBloccataSenzaLicenza)
        {
            return Task.FromResult(EsitoChiaveAi.NonDisponibile(
                AvvioSessioneHost.MessaggioStato.Length > 0
                    ? AvvioSessioneHost.MessaggioStato
                    : "Periodo di prova terminato. Attiva una licenza SoftStore."));
        }

        // SoftStore solo se sull'host non c'è config AI attiva.
        var remota = AvvioSessioneHost.ConfigAiSoftStoreInRam;
        if (remota != null
            && !string.IsNullOrWhiteSpace(remota.BaseUrl)
            && !string.IsNullOrWhiteSpace(remota.ModelId))
        {
            return Task.FromResult(EsitoChiaveAi.DaLicenza(new AiCredentialsResponse
            {
                Success = true,
                Source = AiCredentialSource.Rest,
                Enabled = true,
                ProviderType = remota.ProviderType ?? "",
                BaseUrl = remota.BaseUrl,
                ModelId = remota.ModelId,
                ApiKey = remota.ApiKey ?? "",
                Temperature = remota.Temperature,
                TimeoutSeconds = remota.TimeoutSeconds,
                MaxTokens = remota.MaxTokens
            }));
        }

        // Non riusare MessaggioStato avvio (es. banner DEBUG licenza) come “risposta” chat.
        return Task.FromResult(EsitoChiaveAi.NonDisponibile(
            "Servizio AI non configurato. Apri Impostazioni AI (Provider, URL, modello e chiave), salva e riprova. "
            + "In prova, se sei online all’avvio, possono bastare le credenziali SoftStore caricate in memoria."));
    }

    public static async Task<ConsultaAiConfig?> RisolviAsync(
        ConsultaAiConfig? preferenzeUtente,
        CancellationToken cancellationToken = default)
    {
        var esito = await RisolviEsitoAsync(preferenzeUtente, cancellationToken).ConfigureAwait(false);
        if (!esito.Success || esito.Config == null)
            return null;
        return AgentAiHelper.Services.ConsultaAiConfigDaSoftStore.DaEsito(esito, preferenzeUtente);
    }
}
