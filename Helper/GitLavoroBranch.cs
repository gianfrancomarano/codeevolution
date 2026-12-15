using System;
using System.IO;
using System.Text;

namespace CodeMasterAI.Helper;

/// <summary>
/// Branch git dedicato sull’area di lavoro (dopo Importa).
/// Se la copia non ha repo (lo mirror esclude <c>.git</c>), crea un punto di ripristino locale prima del branch dedicato.
/// </summary>
public static class GitLavoroBranch
{
    public const string NomeBranch = "cmai/area-lavoro";

    public sealed class Esito
    {
        public bool Ok { get; set; }
        public bool Saltato { get; set; }
        public string Messaggio { get; set; } = "";
        public string? Branch { get; set; }
    }

    /// <summary>Prepara un repository autonomo e un commit iniziale ripristinabile per l'area di lavoro.</summary>
    public static Esito Assicura(string? percorsoLavoro)
    {
        if (string.IsNullOrWhiteSpace(percorsoLavoro) || !Directory.Exists(percorsoLavoro))
            return new Esito { Saltato = true, Messaggio = "Area di lavoro assente." };

        if (!GitHelper.Disponibile())
            return new Esito { Ok = false, Messaggio = "Git non disponibile sul PC." };

        try
        {
            var radice = GitHelper.RadiceRepo(percorsoLavoro!);
            if (radice == null)
            {
                if (!GitHelper.ProvaEsegui(percorsoLavoro!, "init", out var errInit))
                    return new Esito { Ok = false, Messaggio = "git init fallito: " + errInit };

                // Identità locale solo per questo repo (niente config globale).
                if (!GitHelper.ProvaEsegui(percorsoLavoro!, "config user.email \"cmai@localhost\"", out var errEmail))
                    return new Esito { Ok = false, Messaggio = "Configurazione Git locale fallita: " + errEmail };
                if (!GitHelper.ProvaEsegui(percorsoLavoro!, "config user.name \"CodeMasterAI\"", out var errNome))
                    return new Esito { Ok = false, Messaggio = "Configurazione Git locale fallita: " + errNome };

                if (!GitHelper.ProvaEsegui(percorsoLavoro!, "add --all", out var errAdd))
                    return new Esito { Ok = false, Messaggio = "Git non è riuscito a preparare il punto di ripristino: " + errAdd };

                if (!GitHelper.ProvaEsegui(percorsoLavoro!, "commit -m \"cmai: punto di ripristino iniziale\"", out var errCommit))
                    return new Esito { Ok = false, Messaggio = "Commit iniziale Git fallito: " + errCommit };

                radice = percorsoLavoro!;
            }

            var radiceCompleta = Path.GetFullPath(radice).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var lavoroCompleto = Path.GetFullPath(percorsoLavoro!).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(radiceCompleta, lavoroCompleto, StringComparison.OrdinalIgnoreCase))
                return new Esito { Ok = false, Messaggio = "L'area di lavoro ricade dentro un repository Git esterno; non cambio il branch di quel repository." };

            var attuale = (GitHelper.EseguiTesto(radice, "rev-parse --abbrev-ref HEAD") ?? "").Trim();
            if (string.Equals(attuale, NomeBranch, StringComparison.Ordinal))
                return new Esito { Ok = true, Branch = NomeBranch, Messaggio = "Branch già attivo: " + NomeBranch };

            var esistente = GitHelper.EseguiTesto(radice, "branch --list \"" + NomeBranch + "\"");
            var comando = string.IsNullOrWhiteSpace(esistente)
                ? "checkout -b " + NomeBranch
                : "checkout " + NomeBranch;
            if (!GitHelper.ProvaEsegui(radice, comando, out var errBr))
                return new Esito { Ok = false, Messaggio = "checkout branch fallito: " + errBr };

            return new Esito
            {
                Ok = true,
                Branch = NomeBranch,
                Messaggio = string.IsNullOrWhiteSpace(attuale) || attuale == "HEAD"
                    ? "Branch creato: " + NomeBranch
                    : "Branch " + NomeBranch + " (prima: " + attuale + ")"
            };
        }
        catch (Exception ex)
        {
            AppLogger.Warn("GitLavoroBranch: " + ex.Message);
            return new Esito { Ok = false, Messaggio = ex.Message };
        }
    }
}
