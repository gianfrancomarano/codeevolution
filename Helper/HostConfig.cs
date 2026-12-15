using SoftStoreHelper.Config;

namespace CodeMasterAI.Helper;

public static class HostConfig
{
    public const string CodiceAppPredefinito = "CODEMASTERAI";
    public const string SoftStoreUrlPredefinito = "https://app.unpuntoinformatico.it";
    public const string NomeProdotto = "CodeMasterAI";

    /// <summary>
    /// Nome mostrato nelle note sorgente (runtime da appsettings Prodotto.Nome).
    /// Se rinomini il prodotto in config, le nuove annotazioni usano il nome nuovo.
    /// </summary>
    public static string NomeProdottoDisplay
    {
        get
        {
            var nome = AppSettingsDocumento.Carica().Sezione("Prodotto").Proprieta("Nome", NomeProdotto);
            return string.IsNullOrWhiteSpace(nome) ? NomeProdotto : nome.Trim();
        }
    }

    public static string CodiceApp
    {
        get
        {
            var codice = AppSettingsDocumento.Carica().Sezione("Prodotto").Proprieta("Codice", CodiceAppPredefinito);
            return string.IsNullOrWhiteSpace(codice) ? CodiceAppPredefinito : codice.Trim();
        }
    }

    public static string SoftStoreBaseUrl
    {
        get
        {
            var url = AppSettingsDocumento.Carica().Sezione("SoftStore").Proprieta("BaseUrl", SoftStoreUrlPredefinito);
            if (string.IsNullOrWhiteSpace(url))
                url = SoftStoreUrlPredefinito;
            return url.Trim().TrimEnd('/');
        }
    }
}
