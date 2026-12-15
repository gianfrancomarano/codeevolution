using System;
using Microsoft.Data.Sqlite;

namespace CodeMasterAI.Helper;

/// <summary>Posizioni splitter, mappa Mermaid e finestra persistite nel DB .cmai della solution.</summary>
public sealed class SessioneLayoutDto
{
    public double TreeWidth { get; set; }
    public double CronologiaWidth { get; set; }
    public double ElaborazioneRowHeight { get; set; }
    public double FileContestoRowHeight { get; set; }
    public double InputHeight { get; set; }
    public bool CronologiaVisibile { get; set; }
    public bool TreeVisibile { get; set; } = true;
    public bool ElaborazioneEspansa { get; set; } = true;
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public double WindowLeft { get; set; }
    public double WindowTop { get; set; }
    public int WindowState { get; set; } // 0 Normal, 1 Minimized, 2 Maximized
    /// <summary>Altezza riquadro mappa Mermaid in chat (px).</summary>
    /// <summary>0 = auto; altrimenti px scelti dall'utente.</summary>
    public double MermaidAltezzaPx { get; set; }
}

public static class SessioneLayoutStore
{
    /// <summary>0 = auto (dimensione naturale del grafo, stile Cursor).</summary>
    public const double MermaidAltezzaDefault = 0;
    public const double MermaidAltezzaMin = 180;
    public const double MermaidAltezzaMax = 2000;

    public static double NormalizzaMermaidAltezza(double h)
    {
        if (h <= 0)
            return 0;
        if (h < MermaidAltezzaMin)
            return MermaidAltezzaMin;
        if (h > MermaidAltezzaMax)
            return MermaidAltezzaMax;
        return Math.Round(h);
    }

    public static SessioneLayoutDto? Carica()
    {
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized())
                return null;
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"SELECT layout_tree_width, layout_cronologia_width,
layout_cronologia_row, layout_file_contesto_row, layout_cronologia_visibile, layout_tree_visibile,
layout_input_height, layout_elaborazione_espansa,
layout_window_w, layout_window_h, layout_window_left, layout_window_top, layout_window_state,
layout_mermaid_height
FROM impostazioni WHERE id = 1;";
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read())
                        return null;
                    var dto = new SessioneLayoutDto();
                    if (!r.IsDBNull(0))
                        dto.TreeWidth = r.GetDouble(0);
                    if (!r.IsDBNull(1))
                        dto.CronologiaWidth = r.GetDouble(1);
                    if (!r.IsDBNull(2))
                        dto.ElaborazioneRowHeight = r.GetDouble(2);
                    if (!r.IsDBNull(3))
                        dto.FileContestoRowHeight = r.GetDouble(3);
                    if (!r.IsDBNull(4))
                        dto.CronologiaVisibile = r.GetInt32(4) != 0;
                    if (!r.IsDBNull(5))
                        dto.TreeVisibile = r.GetInt32(5) != 0;
                    if (r.FieldCount > 6 && !r.IsDBNull(6))
                        dto.InputHeight = r.GetDouble(6);
                    if (r.FieldCount > 7 && !r.IsDBNull(7))
                        dto.ElaborazioneEspansa = r.GetInt32(7) != 0;
                    if (r.FieldCount > 8 && !r.IsDBNull(8))
                        dto.WindowWidth = r.GetDouble(8);
                    if (r.FieldCount > 9 && !r.IsDBNull(9))
                        dto.WindowHeight = r.GetDouble(9);
                    if (r.FieldCount > 10 && !r.IsDBNull(10))
                        dto.WindowLeft = r.GetDouble(10);
                    if (r.FieldCount > 11 && !r.IsDBNull(11))
                        dto.WindowTop = r.GetDouble(11);
                    if (r.FieldCount > 12 && !r.IsDBNull(12))
                        dto.WindowState = r.GetInt32(12);
                    if (r.FieldCount > 13 && !r.IsDBNull(13))
                        dto.MermaidAltezzaPx = NormalizzaMermaidAltezza(r.GetDouble(13));
                    else
                        dto.MermaidAltezzaPx = MermaidAltezzaDefault;
                    if (dto.TreeWidth <= 0 && dto.CronologiaWidth <= 0
                        && dto.ElaborazioneRowHeight <= 0 && dto.FileContestoRowHeight <= 0
                        && dto.InputHeight <= 0 && dto.WindowWidth <= 0
                        && dto.MermaidAltezzaPx <= 0)
                        return null;
                    return dto;
                }
            }
        }
        catch
        {
            return null;
        }
    }

    public static void Salva(SessioneLayoutDto dto)
    {
        if (dto == null)
            return;
        try
        {
            if (!SolutionDatabase.TryEnsureInitialized()) return;
            dto.MermaidAltezzaPx = NormalizzaMermaidAltezza(dto.MermaidAltezzaPx);
            using (var conn = SolutionDatabase.Open())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"UPDATE impostazioni SET
layout_tree_width = @t,
layout_cronologia_width = @c,
layout_cronologia_row = @cr,
layout_file_contesto_row = @fr,
layout_cronologia_visibile = @cv,
layout_tree_visibile = @tv,
layout_input_height = @ih,
layout_elaborazione_espansa = @ee,
layout_window_w = @ww,
layout_window_h = @wh,
layout_window_left = @wl,
layout_window_top = @wt,
layout_window_state = @ws,
layout_mermaid_height = @mh,
aggiornato_utc = @u
WHERE id = 1;";
                cmd.Parameters.AddWithValue("@t", dto.TreeWidth);
                cmd.Parameters.AddWithValue("@c", dto.CronologiaWidth);
                cmd.Parameters.AddWithValue("@cr", dto.ElaborazioneRowHeight);
                cmd.Parameters.AddWithValue("@fr", dto.FileContestoRowHeight);
                cmd.Parameters.AddWithValue("@cv", dto.CronologiaVisibile ? 1 : 0);
                cmd.Parameters.AddWithValue("@tv", dto.TreeVisibile ? 1 : 0);
                cmd.Parameters.AddWithValue("@ih", dto.InputHeight);
                cmd.Parameters.AddWithValue("@ee", dto.ElaborazioneEspansa ? 1 : 0);
                cmd.Parameters.AddWithValue("@ww", dto.WindowWidth);
                cmd.Parameters.AddWithValue("@wh", dto.WindowHeight);
                cmd.Parameters.AddWithValue("@wl", dto.WindowLeft);
                cmd.Parameters.AddWithValue("@wt", dto.WindowTop);
                cmd.Parameters.AddWithValue("@ws", dto.WindowState);
                cmd.Parameters.AddWithValue("@mh", dto.MermaidAltezzaPx);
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
