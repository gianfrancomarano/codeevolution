using System;
using System.Text.RegularExpressions;

namespace CodeMasterAI.Helper;

/// <summary>
/// Classifica la riga log (Tipo + descrizione). Non nasconde i passi diagnostici utili.
/// Data/ora le antepone <c>AggiungiLogServizio</c>. Omette solo rumore ripetitivo (Pezzo #).
/// </summary>
public static class LogServizioSintesi
{
    /// <summary>True = non scrivere nel Registro (spam stream).</summary>
    public static bool ERumoreDaOmettere(string? grezzo)
    {
        var t = (grezzo ?? "").Trim();
        if (t.Length == 0)
            return true;
        t = RxDataOra.Replace(t, "").Trim();
        // Progresso pezzo-per-pezzo: ridondante rispetto a «Stream completato».
        if (t.StartsWith("Pezzo #", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(t, "Primo token ricevuto", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    static readonly Regex RxDataOra = new(
        @"^(\d{4}-\d{2}-\d{2}\s+)?\d{1,2}:\d{2}:\d{2}(\.\d{1,3})?\s+",
        RegexOptions.Compiled);

    static readonly Regex RxReq = new(
        @"^\[req=[^\]]+\]\s*t=\d+ms\s+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public sealed class Riga
    {
        public string Tipo { get; set; } = "Log";
        public string Descrizione { get; set; } = "";
        public bool Nascondi { get; set; }

        public string TestoUi => Tipo + ": " + Descrizione;
    }

    public static Riga Analizza(string? grezzo)
    {
        var t = (grezzo ?? "").Trim();
        if (t.Length == 0)
            return new Riga { Nascondi = true };

        // Toglie solo un eventuale prefisso temporale già presente (non lo scarta dal registro).
        t = RxDataOra.Replace(t, "");
        t = RxReq.Replace(t, "");
        t = t.Trim();
        if (t.Length == 0)
            return new Riga { Nascondi = true };

        if (t.StartsWith("INVENTARIO", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Contesto", Descrizione = t };

        if (t.StartsWith("PACK|", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Pack", Descrizione = t.Length > 5 ? t.Substring(5).Trim() : t };

        if (t.StartsWith("pipeline=", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Roslyn pass:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Contesto: layers=", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("LanguageServices:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("System prompt hash=", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Pack host:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Contesto pack:", StringComparison.OrdinalIgnoreCase)
            || (t.StartsWith("Modello ", StringComparison.OrdinalIgnoreCase)
                && t.IndexOf("MaxTokens=", StringComparison.OrdinalIgnoreCase) >= 0))
            return new Riga { Tipo = "Diagnostica", Descrizione = t };

        if (t.StartsWith("DEBUG:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Sviluppo (DEBUG)", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Sessione DEBUG:", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Debug", Descrizione = t };

        if (t.StartsWith("[F", StringComparison.Ordinal) && t.IndexOf(']') > 0)
            return new Riga { Tipo = "Finding", Descrizione = t };
        if (t.StartsWith("[F:", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Flusso", Descrizione = t };

        if (t.IndexOf("tool_rejected", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("anti-loop", StringComparison.OrdinalIgnoreCase) >= 0
            || t.IndexOf("RIFIUTATO: chiamata identica", StringComparison.OrdinalIgnoreCase) >= 0)
            return new Riga { Tipo = "Agente", Descrizione = t };

        if (t.IndexOf("forceFinal", StringComparison.OrdinalIgnoreCase) >= 0)
            return new Riga { Tipo = "Agente", Descrizione = t };

        if (t.IndexOf("retry", StringComparison.OrdinalIgnoreCase) >= 0)
            return new Riga { Tipo = "Retry", Descrizione = t };

        if (t.StartsWith("roslyn_load", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("callgraph", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("findings", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("flows", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("ctx_assembled", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Roslyn", Descrizione = t };

        if (t.StartsWith("ai_", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("done", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("AI:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("AI ", StringComparison.OrdinalIgnoreCase))
        {
            var desc = t.StartsWith("AI:", StringComparison.OrdinalIgnoreCase) ? t.Substring(3).Trim() : t;
            return new Riga { Tipo = "AI", Descrizione = desc };
        }

        if (t.StartsWith("Leggo ", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Leggo", Descrizione = t.Substring(6).Trim() };
        if (t.StartsWith("Elenco ", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Elenco", Descrizione = t.Substring(7).Trim() };
        if (t.StartsWith("Giro ", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Giro", Descrizione = t.Substring(5).Trim() };
        if (t.StartsWith("Chat:", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Chat", Descrizione = t.Substring(5).Trim() };
        if (t.StartsWith("Patch", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Patch", Descrizione = t };
        if (t.StartsWith("Policy", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Limite modalità", StringComparison.OrdinalIgnoreCase))
            return new Riga { Tipo = "Policy", Descrizione = t };

        if (t.StartsWith("Turno:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Roslyn:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Agente:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("LLM:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Path:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Procedura", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("MSBuild:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Interpretazione", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Step ", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("Piano", StringComparison.OrdinalIgnoreCase))
        {
            var i = t.IndexOf(':');
            if (i > 0 && i < 40)
            {
                var tipo = t.Substring(0, i).Trim();
                var desc = t.Substring(i + 1).Trim();
                return new Riga { Tipo = tipo.Length > 0 ? tipo : "Log", Descrizione = desc.Length > 0 ? desc : t };
            }
            return new Riga { Tipo = "Flusso", Descrizione = t };
        }

        return new Riga { Tipo = "Log", Descrizione = t };
    }
}
