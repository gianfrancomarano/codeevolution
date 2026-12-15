using System;
using System.Threading;
using AgentAiHelper;
using AgentAiHelper.Models;
using AgentAiHelper.Services;
using SoftStoreHelper;

namespace CodeMasterAI.Helper;

/// <summary>
/// Config AI risolta <b>una volta</b> all'avvio (o al salvataggio Preferenze).
/// La chat non richiama SoftStore né ri-risolve a ogni domanda.
/// </summary>
public static class SessioneAiRuntime
{
    private static readonly object Sync = new object();
    private static ConsultaAiConfig? _config;
    private static string? _messaggioErrore;
    private static bool _pronto;
    private static bool _onlineAllAvvio;

    public static bool Pronto
    {
        get { lock (Sync) return _pronto; }
    }

    public static ConsultaAiConfig? Config
    {
        get { lock (Sync) return _config; }
    }

    public static string? MessaggioErrore
    {
        get { lock (Sync) return _messaggioErrore; }
    }

    public static bool OnlineAllAvvio
    {
        get { lock (Sync) return _onlineAllAvvio; }
    }

    public static void Invalida()
    {
        lock (Sync)
        {
            _config = null;
            _messaggioErrore = null;
            _pronto = false;
        }
    }

    /// <summary>Risolve da preferenze bootstrap + RAM SoftStore. Chiamare all'avvio e dopo Salva AI.</summary>
    public static void Prepara()
    {
        var preferenze = ConsultaAiHostBootstrap.Settings.UserConfig;
        _onlineAllAvvio = ServizioConnettivitaConsultaAi.IsInternetDisponibile();
        var esito = SoftStoreAiCredenziali.RisolviEsitoAsync(preferenze, CancellationToken.None)
            .GetAwaiter().GetResult();
        lock (Sync)
        {
            if (!esito.Success || esito.Config == null)
            {
                _config = null;
                _messaggioErrore = !string.IsNullOrWhiteSpace(esito.Messaggio)
                    ? esito.Messaggio
                    : (!string.IsNullOrWhiteSpace(esito.Error) ? esito.Error : "Servizio AI non configurato.");
                _pronto = true;
                return;
            }
            var config = ConsultaAiConfigDaSoftStore.DaEsito(esito, preferenze);
            AssicuraParametriReattivi(config);
            _config = config;
            _messaggioErrore = null;
            _pronto = true;
        }
    }

    /// <summary>
    /// Config in RAM. Se mai preparata, o se l'ultima preparazione ha fallito (config null)
    /// e ora c'è internet, riprepara — evita «servizio perso» dopo un glitch SoftStore/rete.
    /// </summary>
    public static ConsultaAiConfig? OttieniOPrepara(out string? errore)
    {
        lock (Sync)
        {
            if (_pronto && _config != null)
            {
                errore = null;
                return _config;
            }
        }
        var online = ServizioConnettivitaConsultaAi.IsInternetDisponibile();
        lock (Sync)
        {
            // Fallimento precedente senza rete: non martellare SoftStore offline.
            if (_pronto && _config == null && !online)
            {
                errore = _messaggioErrore
                         ?? "Servizio AI non disponibile (offline o configurazione assente).";
                return null;
            }
        }
        Prepara();
        lock (Sync)
        {
            errore = _messaggioErrore;
            return _config;
        }
    }

    private static void AssicuraParametriReattivi(ConsultaAiConfig config)
    {
        // Rispetta Impostazioni AI: default solo se assenti/non validi (non forzare soglie alte).
        if (config.MaxTokens is null or < 1)
            config.MaxTokens = 4096;
        if (config.TimeoutSeconds < 10)
            config.TimeoutSeconds = 120;
        if (config.Temperature is < 0f or > 1f)
            config.Temperature = 0.1f;
        if (config.ContextWindowTokens is > 0)
            FinestraContesto.TokenFinestra = config.ContextWindowTokens.Value;
        else
            PreferenzeAiStore.ApplicaTokenFinestra();
        config.ContextWindowTokens = FinestraContesto.TokenFinestra;
    }
}
