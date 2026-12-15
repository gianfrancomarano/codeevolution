using System;
using System.Text;
using AgentAiHelper;
using AgentAiHelper.Models;
using AgentAiHelper.Services;
using AgentAiHelper.Wpf;

namespace CodeMasterAI.Helper;

public static class PreferenzeAiStore
{
    /// <summary>
    /// Config AI dell'host attiva: URL + modello validi (chiave facoltativa).
    /// SoftStore/DeepSeek di prova solo se questa manca.
    /// </summary>
    public static bool ConfigHostAttiva(ConsultaAiConfig? servizio) =>
        ServizioValidazioneConfigConsultaAi.ConfigurazioneCloudCompleta(servizio);

    public static ConsultaAiPreferenzeDto Carica()
    {
        try
        {
            AppDatabase.EnsureInitialized();
            ConsultaAiPreferenzeDto dto;
            var allineaFlag = false;
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"SELECT usa_personalizzato, provider_type, base_url, model_id, api_key_dpapi,
  temperature, max_tokens, timeout_secondi, token_finestra, custom_headers, mostra_metriche
FROM ai_servizio WHERE id = 1;";
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read())
                        return new ConsultaAiPreferenzeDto();
                    dto = new ConsultaAiPreferenzeDto
                    {
                        UsaServizioPersonalizzato = !r.IsDBNull(0) && r.GetInt32(0) != 0,
                        Servizio = new ConsultaAiConfig
                        {
                            ProviderType = r.IsDBNull(1) ? "" : r.GetString(1),
                            BaseUrl = r.IsDBNull(2) ? "" : r.GetString(2),
                            ModelId = r.IsDBNull(3) ? "" : r.GetString(3),
                            ApiKey = "",
                            Temperature = r.IsDBNull(5) ? 0.1f : (float)r.GetDouble(5),
                            MaxTokens = r.IsDBNull(6) ? (int?)null : r.GetInt32(6),
                            TimeoutSeconds = r.IsDBNull(7) ? 120 : r.GetInt32(7),
                            ContextWindowTokens = r.FieldCount > 8 && !r.IsDBNull(8) ? r.GetInt32(8) : (int?)null,
                            CustomHeaders = r.FieldCount > 9 && !r.IsDBNull(9) ? r.GetString(9) : null,
                            MostraMetricheChat = r.FieldCount <= 10 || r.IsDBNull(10) || r.GetInt32(10) != 0
                        }
                    };
                    if (string.IsNullOrWhiteSpace(dto.Servizio.CustomHeaders))
                        dto.Servizio.CustomHeaders = null;
                    if (!r.IsDBNull(4))
                    {
                        var blob = (byte[])r[4];
                        var plain = Crypto.UnprotectBytes(blob);
                        if (plain != null && plain.Length > 0)
                            dto.Servizio.ApiKey = Encoding.UTF8.GetString(plain);
                    }
                }
            }
            var tf = dto.Servizio.ContextWindowTokens is > 0
                ? dto.Servizio.ContextWindowTokens.Value
                : FinestraContesto.TokenFinestra;
            if (tf >= 2048)
            {
                FinestraContesto.TokenFinestra = tf;
                dto.Servizio.ContextWindowTokens = tf;
            }
            // Flag solo in RAM qui; UPDATE dopo aver chiuso il reader (evita table locked).
            if (ConfigHostAttiva(dto.Servizio) && !dto.UsaServizioPersonalizzato)
            {
                dto.UsaServizioPersonalizzato = true;
                allineaFlag = true;
            }
            if (allineaFlag)
                AllineaFlagPersonalizzatoDb(true);
            return dto;
        }
        catch
        {
            return new ConsultaAiPreferenzeDto();
        }
    }

    public static void Salva(ConsultaAiPreferenzeDto dto)
    {
        if (dto == null)
            return;
        AppDatabase.EnsureInitialized();
        var s = dto.Servizio ?? new ConsultaAiConfig();
        var api = (s.ApiKey ?? "").Trim();
        var aggiornaChiave = !string.IsNullOrWhiteSpace(api);
        byte[]? keyBlob = null;
        if (aggiornaChiave)
            keyBlob = Crypto.ProtectBytes(Encoding.UTF8.GetBytes(api));
        using (var conn = AppDatabase.Open())
        using (var cmd = conn.CreateCommand())
        {
            // Chiave DPAPI sempre (prova o commerciale). Se il campo è vuoto, non azzerare quella già salvata.
            if (aggiornaChiave)
            {
                cmd.CommandText = @"UPDATE ai_servizio SET
  usa_personalizzato = @u, provider_type = @p, base_url = @b, model_id = @m,
  api_key_dpapi = @k, temperature = @t, max_tokens = @mt, timeout_secondi = @to,
  token_finestra = @tf, custom_headers = @ch, mostra_metriche = @mm, aggiornato_utc = @utc
WHERE id = 1;";
                cmd.Parameters.AddWithValue("@k", keyBlob!);
            }
            else
            {
                cmd.CommandText = @"UPDATE ai_servizio SET
  usa_personalizzato = @u, provider_type = @p, base_url = @b, model_id = @m,
  temperature = @t, max_tokens = @mt, timeout_secondi = @to,
  token_finestra = @tf, custom_headers = @ch, mostra_metriche = @mm, aggiornato_utc = @utc
WHERE id = 1;";
            }
            cmd.Parameters.AddWithValue("@u", dto.UsaServizioPersonalizzato ? 1 : 0);
            cmd.Parameters.AddWithValue("@p", s.ProviderType ?? "");
            cmd.Parameters.AddWithValue("@b", s.BaseUrl ?? "");
            cmd.Parameters.AddWithValue("@m", s.ModelId ?? "");
            cmd.Parameters.AddWithValue("@t", s.Temperature);
            cmd.Parameters.AddWithValue("@mt", (object?)s.MaxTokens ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@to", s.TimeoutSeconds);
            var tf = s.ContextWindowTokens is > 0 ? s.ContextWindowTokens.Value : FinestraContesto.TokenFinestra;
            if (tf < 2048)
                tf = 32768;
            FinestraContesto.TokenFinestra = tf;
            s.ContextWindowTokens = tf;
            cmd.Parameters.AddWithValue("@tf", tf);
            cmd.Parameters.AddWithValue("@ch", s.CustomHeaders ?? "");
            cmd.Parameters.AddWithValue("@mm", s.MostraMetricheChat ? 1 : 0);
            cmd.Parameters.AddWithValue("@utc", AppDatabase.UtcNow());
            cmd.ExecuteNonQuery();
        }
    }

    public static void ApplicaABootstrap()
    {
        var dto = Carica();
        var settings = ConsultaAiHostBootstrap.Settings;
        var attiva = ConfigHostAttiva(dto.Servizio);
        settings.UseCustomConsultaAi = attiva;
        if (attiva && dto.Servizio != null)
        {
            dto.Servizio.OrigineCredenziali = OrigineCredenzialiConsultaAi.Utente;
            settings.UserConfig = dto.Servizio;
        }
        else
            settings.UserConfig = null;
    }

    private static void AllineaFlagPersonalizzatoDb(bool attivo)
    {
        try
        {
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "UPDATE ai_servizio SET usa_personalizzato = @u, aggiornato_utc = @utc WHERE id = 1;";
                cmd.Parameters.AddWithValue("@u", attivo ? 1 : 0);
                cmd.Parameters.AddWithValue("@utc", AppDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("AllineaFlagPersonalizzatoDb: " + ex.Message);
        }
    }

    /// <summary>Rilegge solo token_finestra da SQLite e aggiorna FinestraContesto.</summary>
    public static void ApplicaTokenFinestra()
    {
        try
        {
            AppDatabase.EnsureInitialized();
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT token_finestra FROM ai_servizio WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                if (o != null && o != DBNull.Value)
                {
                    var tf = Convert.ToInt32(o);
                    if (tf >= 2048)
                        FinestraContesto.TokenFinestra = tf;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("ApplicaTokenFinestra: " + ex.Message);
        }
        if (FinestraContesto.TokenFinestra < 2048)
            FinestraContesto.TokenFinestra = 32768;
    }
}
