using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Ultima selezione tree (un solo path) in SQLite host.</summary>
public static class SessioneTreeSelezioneStore
{
    public static List<string> Carica()
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return new List<string>();
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT tree_selezione_json FROM impostazioni WHERE id = 1;";
                var o = cmd.ExecuteScalar();
                var json = o == null || o is DBNull ? "" : Convert.ToString(o) ?? "";
                if (string.IsNullOrWhiteSpace(json))
                    return new List<string>();
                var lista = JsonSerializer.Deserialize<List<string>>(json);
                if (lista == null || lista.Count == 0)
                    return new List<string>();
                var primo = lista.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
                if (string.IsNullOrWhiteSpace(primo))
                    return new List<string>();
                return new List<string> { primo! };
            }
        }
        catch
        {
            return new List<string>();
        }
    }

    public static void Salva(IList<string>? percorsi)
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized()) return;
            var primo = (percorsi ?? new List<string>())
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
            var lista = string.IsNullOrWhiteSpace(primo)
                ? new List<string>()
                : new List<string> { primo! };
            var json = JsonSerializer.Serialize(lista);
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText =
                    @"UPDATE impostazioni SET tree_selezione_json = @j, aggiornato_utc = @u WHERE id = 1;";
                cmd.Parameters.AddWithValue("@j", json);
                cmd.Parameters.AddWithValue("@u", SolutionDatabase.UtcNow());
                cmd.ExecuteNonQuery();
            }
        }
        catch
        {
            // ignore
        }
    }
}
