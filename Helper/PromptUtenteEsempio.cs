namespace CodeMasterAI.Helper;

/// <summary>Template .cmai/istruzioni.md — note progetto, non un secondo system.</summary>
public static class PromptUtenteEsempio
{
    public const string Testo =
@"## Note progetto (opzionale)

- **Dominio**: gestione magazzino, fatturazione, anagrafiche
- **Stack**: VB.NET WinForms + SQL Server; oppure C# WPF + SQLite
- **Moduli principali**: Anagrafiche, Movimenti, Stampe, Import
- **Cose da NON toccare**: cartella Legacy/, stringhe di connessione in App.config
- **Cartelle UI**: es. Pages/ per le Window; niente file sparsi in root se il progetto usa Pages/
- **Suffissi nomi**: WPF → *Window.xaml; WinForms → Frm* o *Form
- **Theme**: se il progetto ha la cartella Theme, nel markup usare le chiavi Theme.Shell / Theme.Card / Theme.AccentButton; altrimenti Window/Form standard
- **Storage**: un solo SQLite accanto all’exe (se l’app lo usa); niente file dati sparsi in AppData
- **Convenzioni codice**: nomi in italiano o inglese coerenti col resto; commenti in italiano
- **Test**: solo manuale sul form FrmTest; nessun test automatico
- **Note utente EDP**: il responsabile capisce solo spiegazioni semplici,
  le decisioni tecniche le prende il senior (tu)
";
}
