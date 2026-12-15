using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.VisualBasic;
using CsSyntax = Microsoft.CodeAnalysis.CSharp.Syntax;
using VbSyntax = Microsoft.CodeAnalysis.VisualBasic.Syntax;
using CsSyntaxKind = Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace CodeMasterAI.Helper;

/// <summary>
/// Analisi statica basata su SyntaxTree Roslyn C# + VB (struttura reale, ignora commenti/stringhe).
/// Produce gli stessi <see cref="Rilievo"/> di <see cref="AnalisiStatica"/> per le regole strutturali.
/// </summary>
public static class AnalisiRoslyn
{
    private static readonly HashSet<string> TipiDisposable = new HashSet<string>(StringComparer.Ordinal)
    {
        "FileStream", "StreamReader", "StreamWriter", "HttpClient", "SqlConnection",
        "Process", "FileSystemWatcher", "CancellationTokenSource", "MemoryStream",
        "BinaryReader", "BinaryWriter"
    };

    /// <summary>Analizza i file .cs; restituisce null solo se Roslyn non è utilizzabile (non dovrebbe accadere).</summary>
    public static RapportoAnalisi? Analizza(IEnumerable<string> files, int sogliaMetodoRighe, CancellationToken ct)
    {
        var rap = new RapportoAnalisi();
        try
        {
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var eCs = file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
                var eVb = file.EndsWith(".vb", StringComparison.OrdinalIgnoreCase);
                if (!eCs && !eVb)
                    continue;
                if (file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".Designer.vb", StringComparison.OrdinalIgnoreCase)
                    || SecretRedactor.EFileSensibile(file))
                    continue;
                string testo;
                try { testo = File.ReadAllText(file); }
                catch { continue; }
                rap.FileAnalizzati++;
                if (eCs)
                    AnalizzaTesto(file, testo, sogliaMetodoRighe, rap);
                else
                    AnalizzaTestoVb(file, testo, sogliaMetodoRighe, rap);
            }
            Ordina(rap);
            return rap;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public static void AnalizzaTesto(string file, string testo, int sogliaMetodoRighe, RapportoAnalisi rap)
    {
        var tree = CSharpSyntaxTree.ParseText(testo);
        var root = (CsSyntax.CompilationUnitSyntax)tree.GetRoot();
        var linee = testo.Replace("\r\n", "\n").Split('\n');
        rap.RigheTotali += linee.Length;

        foreach (var nodo in root.DescendantNodes())
        {
            if (nodo is CsSyntax.MethodDeclarationSyntax metodo)
                AnalizzaMetodo(file, metodo, sogliaMetodoRighe, linee, rap);
            else if (nodo is CsSyntax.CatchClauseSyntax catchClause)
                AnalizzaCatch(file, catchClause, linee, rap);
            else if (nodo is CsSyntax.InvocationExpressionSyntax inv)
                AnalizzaInvocazione(file, inv, linee, rap);
            else if (nodo is CsSyntax.MemberAccessExpressionSyntax access)
                AnalizzaMemberAccess(file, access, linee, rap);
            else if (nodo is CsSyntax.ObjectCreationExpressionSyntax creazione)
                AnalizzaCreazione(file, creazione, linee, rap);
            else if (nodo is CsSyntax.AssignmentExpressionSyntax assign)
                AnalizzaAssegnazioneEvento(file, assign, linee, rap);
            else if (nodo is CsSyntax.IdentifierNameSyntax id && id.Identifier.Text == "Now")
                AnalizzaDateTimeNow(file, id, linee, rap);
        }
    }

    public static void AnalizzaTestoVb(string file, string testo, int sogliaMetodoRighe, RapportoAnalisi rap)
    {
        var tree = VisualBasicSyntaxTree.ParseText(testo);
        var root = (VbSyntax.CompilationUnitSyntax)tree.GetRoot();
        var linee = testo.Replace("\r\n", "\n").Split('\n');
        rap.RigheTotali += linee.Length;

        foreach (var nodo in root.DescendantNodes())
        {
            if (nodo is VbSyntax.MethodBlockSyntax meth)
                AnalizzaMetodoVb(file, meth, sogliaMetodoRighe, linee, rap);
            else if (nodo is VbSyntax.CatchBlockSyntax catchBlock)
                AnalizzaCatchVb(file, catchBlock, linee, rap);
            else if (nodo is VbSyntax.InvocationExpressionSyntax inv)
                AnalizzaInvocazioneVb(file, inv, linee, rap);
            else if (nodo is VbSyntax.MemberAccessExpressionSyntax access
                     && access.Name.Identifier.Text == "Now"
                     && access.Expression.ToString().IndexOf("DateTime", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Aggiungi(rap, "CM011", "Uso di DateTime.Now per tempi/scadenze", GravitaRilievo.Info, "Correttezza",
                    file, Linea(access), Estratto(linee, Linea(access)),
                    "Per scadenze/licenze/misure preferire UtcNow (cambio ora legale, fuso).");
            }
        }
    }

    private static void AnalizzaMetodoVb(string file, VbSyntax.MethodBlockSyntax meth, int soglia, string[] linee, RapportoAnalisi rap)
    {
        var st = meth.BlockStatement as VbSyntax.MethodStatementSyntax;
        if (st == null)
            return;
        var start = Linea(st);
        var end = Linea(meth);
        var righe = Math.Max(0, end - start + 1);
        if (righe < soglia)
            return;
        var nome = st.Identifier.Text;
        rap.MetodiLunghi.Add(file + ":" + start + " " + nome + " (" + righe + " righe)");
        Aggiungi(rap, "CM100", "Metodo molto lungo: " + nome + " (" + righe + " righe)",
            righe > soglia * 2 ? GravitaRilievo.Media : GravitaRilievo.Info, "Manutenibilità",
            file, start, Estratto(linee, start),
            "Metodi lunghi sono difficili da testare e rivedere: estrarre blocchi con responsabilità singola, a piccoli passi.");
    }

    private static void AnalizzaCatchVb(string file, VbSyntax.CatchBlockSyntax catchBlock, string[] linee, RapportoAnalisi rap)
    {
        if (catchBlock.Statements.Count > 0)
            return;
        Aggiungi(rap, "CM003", "catch vuoto che ingoia l'eccezione", GravitaRilievo.Media, "Affidabilità",
            file, Linea(catchBlock), Estratto(linee, Linea(catchBlock)),
            "Errori nascosti rendono i problemi non diagnosticabili. Registrare almeno su log o restringere il tipo di eccezione.");
    }

    private static void AnalizzaInvocazioneVb(string file, VbSyntax.InvocationExpressionSyntax inv, string[] linee, RapportoAnalisi rap)
    {
        var testo = inv.Expression.ToString();
        if (testo.IndexOf("Thread.Sleep", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            Aggiungi(rap, "CM004", "Thread.Sleep (blocca il thread)", GravitaRilievo.Media, "Performance",
                file, Linea(inv), Estratto(linee, Linea(inv)),
                "Se eseguito sul thread UI congela l'interfaccia. Usare attesa asincrona.");
        }
        if (testo.IndexOf(".Wait(", StringComparison.OrdinalIgnoreCase) >= 0
            || testo.IndexOf(".Result", StringComparison.OrdinalIgnoreCase) >= 0
            || testo.IndexOf("GetAwaiter().GetResult", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            Aggiungi(rap, "CM002", "Blocco su Task (.Result/.Wait()/GetAwaiter().GetResult())",
                GravitaRilievo.Alta, "Correttezza", file, Linea(inv), Estratto(linee, Linea(inv)),
                "Può causare deadlock sul thread UI (SynchronizationContext). Preferire await end-to-end.");
        }
    }

    private static void AnalizzaMetodo(string file, CsSyntax.MethodDeclarationSyntax metodo, int soglia,
        string[] linee, RapportoAnalisi rap)
    {
        var mods = metodo.Modifiers;
        if (mods.Any(m => m.IsKind(CsSyntaxKind.AsyncKeyword)) && metodo.ReturnType is CsSyntax.PredefinedTypeSyntax pre
            && pre.Keyword.IsKind(CsSyntaxKind.VoidKeyword))
        {
            if (!SembraEventHandler(metodo))
            {
                Aggiungi(rap, "CM001", "async void fuori da event handler", GravitaRilievo.Alta, "Correttezza",
                    file, Linea(metodo), Estratto(linee, Linea(metodo)),
                    "Le eccezioni in async void non sono catturabili dal chiamante e possono chiudere il processo. Usare async Task.");
            }
        }

        if (metodo.Body == null)
            return;
        var start = metodo.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var end = metodo.Body.CloseBraceToken.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        var righe = Math.Max(0, end - start + 1);
        if (righe < soglia)
            return;
        var nome = metodo.Identifier.Text;
        rap.MetodiLunghi.Add(file + ":" + start + " " + nome + " (" + righe + " righe)");
        Aggiungi(rap, "CM100", "Metodo molto lungo: " + nome + " (" + righe + " righe)",
            righe > soglia * 2 ? GravitaRilievo.Media : GravitaRilievo.Info, "Manutenibilità",
            file, start, Estratto(linee, start),
            "Metodi lunghi sono difficili da testare e rivedere: estrarre blocchi con responsabilità singola, a piccoli passi.");
    }

    private static bool SembraEventHandler(CsSyntax.MethodDeclarationSyntax metodo)
    {
        var nome = metodo.Identifier.Text;
        if (nome.IndexOf("_On", StringComparison.Ordinal) >= 0
            || nome.EndsWith("Handler", StringComparison.Ordinal)
            || nome.EndsWith("_Click", StringComparison.Ordinal)
            || nome.EndsWith("Changed", StringComparison.Ordinal))
            return true;
        var parametri = metodo.ParameterList.Parameters;
        if (parametri.Count == 2)
        {
            var p0 = parametri[0].Type?.ToString() ?? "";
            var p1 = parametri[1].Type?.ToString() ?? "";
            if (p0.IndexOf("object", StringComparison.OrdinalIgnoreCase) >= 0
                && p1.IndexOf("EventArgs", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    private static void AnalizzaCatch(string file, CsSyntax.CatchClauseSyntax catchClause, string[] linee, RapportoAnalisi rap)
    {
        var blocco = catchClause.Block;
        if (blocco == null)
            return;
        var statements = blocco.Statements;
        if (statements.Count == 0)
        {
            Aggiungi(rap, "CM003", "catch vuoto che ingoia l'eccezione", GravitaRilievo.Media, "Affidabilità",
                file, Linea(catchClause), Estratto(linee, Linea(catchClause)),
                "Errori nascosti rendono i problemi non diagnosticabili. Registrare almeno su log o restringere il tipo di eccezione.");
            return;
        }
        // solo commenti trivia: già coperto da Count==0 sulle statement
    }

    private static void AnalizzaInvocazione(string file, CsSyntax.InvocationExpressionSyntax inv, string[] linee, RapportoAnalisi rap)
    {
        var testo = inv.Expression.ToString();
        if (testo.EndsWith(".Wait", StringComparison.Ordinal)
            || testo.EndsWith(".GetResult", StringComparison.Ordinal)
            || testo.Contains("GetAwaiter().GetResult"))
        {
            Aggiungi(rap, "CM002", "Blocco su Task (.Result/.Wait()/GetAwaiter().GetResult())",
                GravitaRilievo.Alta, "Correttezza", file, Linea(inv), Estratto(linee, Linea(inv)),
                "Può causare deadlock sul thread UI (SynchronizationContext). Preferire await end-to-end.");
        }
        if (testo == "Thread.Sleep" || testo.EndsWith(".Sleep", StringComparison.Ordinal) && testo.Contains("Thread"))
        {
            Aggiungi(rap, "CM004", "Thread.Sleep (blocca il thread)", GravitaRilievo.Media, "Performance",
                file, Linea(inv), Estratto(linee, Linea(inv)),
                "Se eseguito sul thread UI congela l'interfaccia. Usare await Task.Delay.");
        }
        if (testo.Contains("Dispatcher") && testo.EndsWith(".Invoke", StringComparison.Ordinal))
        {
            Aggiungi(rap, "CM009", "Dispatcher.Invoke sincrono", GravitaRilievo.Info, "Performance",
                file, Linea(inv), Estratto(linee, Linea(inv)),
                "Invoke è bloccante e può creare deadlock; preferire BeginInvoke/InvokeAsync.");
        }
        if (testo == "Console.WriteLine" || testo == "Debug.WriteLine"
            || testo.EndsWith(".WriteLine", StringComparison.Ordinal)
               && (testo.StartsWith("Console.", StringComparison.Ordinal) || testo.StartsWith("Debug.", StringComparison.Ordinal)))
        {
            Aggiungi(rap, "CM012", "Console/Debug.WriteLine lasciato nel codice", GravitaRilievo.Info, "Pulizia",
                file, Linea(inv), Estratto(linee, Linea(inv)),
                "Sostituire con logging strutturato o rimuovere.");
        }
        if (testo == "GC.Collect" || testo.EndsWith(".Collect", StringComparison.Ordinal) && testo.Contains("GC"))
        {
            Aggiungi(rap, "CM013", "GC.Collect esplicito", GravitaRilievo.Media, "Performance",
                file, Linea(inv), Estratto(linee, Linea(inv)),
                "Quasi sempre dannoso; indica un problema di gestione risorse da risolvere a monte.");
        }
        if (testo.Contains("MD5.Create") || testo.Contains("SHA1.Create")
            || testo.Contains("new MD5CryptoServiceProvider") || testo.Contains("new SHA1CryptoServiceProvider"))
        {
            Aggiungi(rap, "CM014", "Hash debole (MD5/SHA1)", GravitaRilievo.Media, "Sicurezza",
                file, Linea(inv), Estratto(linee, Linea(inv)),
                "Va bene per checksum/chiavi di cache, non per password o integrità sicura.");
        }
        if (testo.EndsWith(".ReadAllText", StringComparison.Ordinal) && testo.Contains("File")
            && inv.ArgumentList.Arguments.Count == 1)
        {
            Aggiungi(rap, "CM010", "File.ReadAllText senza gestione errori/encoding esplicito",
                GravitaRilievo.Info, "Affidabilità", file, Linea(inv), Estratto(linee, Linea(inv)),
                "Specificare l'encoding se il formato è noto (UTF-8) e gestire IOException.");
        }
    }

    private static void AnalizzaMemberAccess(string file, CsSyntax.MemberAccessExpressionSyntax access, string[] linee, RapportoAnalisi rap)
    {
        if (access.Name.Identifier.Text != "Result")
            return;
        // Heuristica: .Result su espressione (spesso Task)
        if (access.Parent is CsSyntax.InvocationExpressionSyntax)
            return;
        Aggiungi(rap, "CM002", "Blocco su Task (.Result/.Wait()/GetAwaiter().GetResult())",
            GravitaRilievo.Alta, "Correttezza", file, Linea(access), Estratto(linee, Linea(access)),
            "Può causare deadlock sul thread UI (SynchronizationContext). Preferire await end-to-end.");
    }

    private static void AnalizzaCreazione(string file, CsSyntax.ObjectCreationExpressionSyntax creazione, string[] linee, RapportoAnalisi rap)
    {
        var tipo = creazione.Type.ToString();
        var semplice = tipo.Contains('.') ? tipo.Substring(tipo.LastIndexOf('.') + 1) : tipo;
        if (semplice.Contains('<'))
            semplice = semplice.Substring(0, semplice.IndexOf('<'));
        if (!TipiDisposable.Contains(semplice))
            return;
        if (EDentroUsing(creazione))
            return;
        Aggiungi(rap, "CM007", "IDisposable creato senza using", GravitaRilievo.Media, "Risorse",
            file, Linea(creazione), Estratto(linee, Linea(creazione)),
            "Verificare che l'oggetto venga rilasciato (using/Dispose). HttpClient va riusato, non creato per richiesta.");
        if (semplice == "MD5CryptoServiceProvider" || semplice == "SHA1CryptoServiceProvider")
        {
            Aggiungi(rap, "CM014", "Hash debole (MD5/SHA1)", GravitaRilievo.Media, "Sicurezza",
                file, Linea(creazione), Estratto(linee, Linea(creazione)),
                "Va bene per checksum/chiavi di cache, non per password o integrità sicura.");
        }
    }

    private static bool EDentroUsing(SyntaxNode nodo)
    {
        for (var p = nodo.Parent; p != null; p = p.Parent)
        {
            if (p is CsSyntax.UsingStatementSyntax usingStmt)
            {
                if (usingStmt.Declaration != null && usingStmt.Declaration.Contains(nodo))
                    return true;
                if (usingStmt.Expression != null && usingStmt.Expression.Contains(nodo))
                    return true;
            }
            if (p is CsSyntax.LocalDeclarationStatementSyntax local
                && local.UsingKeyword != default && local.UsingKeyword.IsKind(CsSyntaxKind.UsingKeyword))
                return true;
        }
        return false;
    }

    private static void AnalizzaAssegnazioneEvento(string file, CsSyntax.AssignmentExpressionSyntax assign, string[] linee, RapportoAnalisi rap)
    {
        if (!assign.IsKind(CsSyntaxKind.AddAssignmentExpression))
            return;
        if (assign.Right is not (CsSyntax.LambdaExpressionSyntax or CsSyntax.AnonymousMethodExpressionSyntax))
            return;
        if (assign.Left is not CsSyntax.MemberAccessExpressionSyntax)
            return;
        Aggiungi(rap, "CM008", "Evento sottoscritto con lambda (non sganciabile)", GravitaRilievo.Info, "Risorse",
            file, Linea(assign), Estratto(linee, Linea(assign)),
            "Se il publisher vive più a lungo del subscriber causa leak. Valutare handler nominato e unsubscribe.");
    }

    private static void AnalizzaDateTimeNow(string file, CsSyntax.IdentifierNameSyntax id, string[] linee, RapportoAnalisi rap)
    {
        if (id.Parent is not CsSyntax.MemberAccessExpressionSyntax ma)
            return;
        if (ma.Expression.ToString() != "DateTime")
            return;
        Aggiungi(rap, "CM011", "Uso di DateTime.Now per tempi/scadenze", GravitaRilievo.Info, "Correttezza",
            file, Linea(id), Estratto(linee, Linea(id)),
            "Per scadenze/licenze/misure preferire UtcNow (cambio ora legale, fuso).");
    }

    private static void Aggiungi(RapportoAnalisi rap, string id, string titolo, GravitaRilievo g, string cat,
        string file, int riga, string estratto, string spiegazione)
    {
        var gia = rap.Rilievi.Count(r => r.Regola == id && r.File == file && r.Riga == riga);
        if (gia > 0)
            return;
        var perRegola = rap.Rilievi.Count(r => r.Regola == id && r.File == file);
        if (perRegola >= 25)
            return;
        rap.Rilievi.Add(new Rilievo
        {
            Regola = id,
            Titolo = titolo,
            Gravita = g,
            Categoria = cat,
            File = file,
            Riga = riga,
            Estratto = estratto,
            Spiegazione = spiegazione
        });
    }

    private static int Linea(SyntaxNode nodo) =>
        nodo.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static string Estratto(string[] linee, int riga1)
    {
        var i = riga1 - 1;
        if (i < 0 || i >= linee.Length)
            return "";
        var t = linee[i].Trim();
        return t.Length > 160 ? t.Substring(0, 160) + "…" : t;
    }

    private static void Ordina(RapportoAnalisi rap)
    {
        rap.Rilievi.Sort((a, b) =>
        {
            var c = b.Gravita.CompareTo(a.Gravita);
            return c != 0 ? c : string.Compare(a.Posizione, b.Posizione, StringComparison.OrdinalIgnoreCase);
        });
    }
}
