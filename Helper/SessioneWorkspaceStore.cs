using System;
using System.IO;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

public enum TipoWorkspace
{
    Soluzione = 0,
    Cartella = 1
}

public sealed class SessioneWorkspaceDto
{
    public string Percorso { get; set; } = "";
    public string Tipo { get; set; } = nameof(TipoWorkspace.Soluzione);
}

/// <summary>Ultima soluzione/cartella in SQLite host.</summary>
public static class SessioneWorkspaceStore
{
    public static SessioneWorkspaceDto? Carica()
    {
        try
        {
            AppDatabase.EnsureInitialized();
            using (var conn = AppDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT workspace_percorso, workspace_tipo FROM impostazioni WHERE id = 1;";
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read() || r.IsDBNull(0))
                        return null;
                    var percorso = (r.GetString(0) ?? "").Trim();
                    if (string.IsNullOrEmpty(percorso))
                        return null;
                    var tipo = r.IsDBNull(1) ? 0 : r.GetInt32(1);
                    return new SessioneWorkspaceDto
                    {
                        Percorso = percorso,
                        Tipo = tipo == 1 ? nameof(TipoWorkspace.Cartella) : nameof(TipoWorkspace.Soluzione)
                    };
                }
            }
        }
        catch
        {
            return null;
        }
    }

    public static void Salva(string percorso, TipoWorkspace tipo)
    {
        if (string.IsNullOrWhiteSpace(percorso))
            return;
        AppDatabase.EnsureInitialized();
        using (var conn = AppDatabase.Open())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"UPDATE impostazioni SET workspace_percorso = @p, workspace_tipo = @t, aggiornato_utc = @u WHERE id = 1;";
            cmd.Parameters.AddWithValue("@p", Path.GetFullPath(percorso.Trim()));
            cmd.Parameters.AddWithValue("@t", (int)tipo);
            cmd.Parameters.AddWithValue("@u", AppDatabase.UtcNow());
            cmd.ExecuteNonQuery();
        }
    }

    public static bool ProvaRipristino(out string percorso, out TipoWorkspace tipo)
    {
        percorso = "";
        tipo = TipoWorkspace.Soluzione;
        var dto = Carica();
        if (dto == null)
            return false;
        percorso = dto.Percorso;
        if (string.Equals(dto.Tipo, nameof(TipoWorkspace.Cartella), StringComparison.OrdinalIgnoreCase)
            || string.Equals(dto.Tipo, "1", StringComparison.Ordinal))
            tipo = TipoWorkspace.Cartella;
        else
            tipo = TipoWorkspace.Soluzione;
        if (tipo == TipoWorkspace.Cartella)
            return Directory.Exists(percorso);
        return File.Exists(percorso) || Directory.Exists(percorso);
    }
}
