# CodeMasterAI — Relazione funzionale, commerciale e manuale operativo

**Versione prodotto:** 2.0.0 · **Piattaforma:** .NET 8.0 Windows (WPF) · **Architettura:** x64 · **Lingua interfaccia:** italiano · **Tipo:** applicazione desktop non web

## 1. Sintesi commerciale

CodeMasterAI è una soluzione desktop Windows per l’analisi, il controllo e l’evoluzione assistita di soluzioni Visual Studio. Il prodotto unisce un’interfaccia grafica WPF moderna a un motore di interazione basato su intelligenza artificiale, consentendo agli utenti di ispezionare la struttura dei progetti, ricevere proposte di modifica, applicarle solo dopo conferma esplicita, compilare in ambiente di test e preparare l’esportazione verso produzione. La distribuzione è mirata a team di sviluppo e responsabili tecnici che necessitano di governance sulle modifiche suggerite dall’AI, tracciabilità delle interazioni e separazione tra ambienti di test e produzione.

## 2. Scopo e destinatari

Scopo principale: supportare l’analisi di codice e soluzioni Visual Studio attraverso una chat assistita, un albero file navigabile, l’anteprima di grafici strutturali e procedure controllate di compilazione ed esportazione.

Destinatari:
- sviluppatori e analisti che operano su soluzioni .NET in ambiente Windows;
- responsabili tecnici che devono validare modifiche prima dell’applicazione;
- operatori che gestiscono il passaggio da ambienti di test a produzione con backup preventivo.

Il prodotto è configurato per l’uso in lingua italiana e richiede sistema operativo Windows a 64 bit.

## 3. Funzionalità principali

- Analisi e controllo di soluzioni Visual Studio con contesto Roslyn/MSBuild inizializzato al caricamento della soluzione attiva.
- Modalità di lavoro per-solution, con configurazione memorizzata in file `.cmai` e scelta del ruolo all’apertura del workspace.
- Chat assistita da servizio AI con streaming delle risposte, invio di domande, allegati e ripetizione di interazioni storiche.
- Albero file della soluzione con selezione persistente, salvataggio e ripristino dal database locale.
- Creazione di progetti e librerie, inclusa riconoscimento di comandi chat tipo `/libreria`.
- Gestione dello stato servizio AI (indicatore online/offline con tooltip) e attivazione licenza.
- Conferma controllata delle modifiche proposte dall’AI tramite finestra dedicata con elenco file e pulsante di applicazione.
- Compilazione ed esecuzione di progetti solo dopo conferma esplicita dell’ambiente di test.
- Anteprima interattiva di grafici Mermaid con zoom, adattamento alla finestra e stampa.
- Esportazione in produzione con creazione consigliata di backup ZIP prima di sovrascrivere i dati produttivi.
- Cronologia conversazioni con navigazione, ripetizione ed eliminazione voci.
- Tema grafico condiviso con metriche di controllo, caratteri Segoe UI e layout ridisegnabile.

## 4. Flussi operativi (manuale d'uso)

### 4.1 Avvio e stato servizio
All’avvio l’applicazione mostra una schermata di inizializzazione, verifica il database locale e carica la configurazione comandi progetto. Nella barra del titolo è visibile lo stato del servizio AI: indicatore verde corrisponde a “servizio AI disponibile”, indicatore arancione a “offline / sola lettura”.

### 4.2 Apertura workspace e scelta ruolo
L’utente apre una soluzione Visual Studio. Il sistema adotta una modalità di lavoro per-solution: il contesto viene memorizzato in associazione al file `.cmai`. All’apertura del workspace viene richiesta la scelta del ruolo, che abilita o limita i comandi disponibili.

### 4.3 Chat e interazione con l’AI
Dalla finestra principale l’utente scrive una domanda nell’area di input, può incollare testo o allegare file tramite drag-and-drop, e invia la richiesta. Il turno di chat esegue validazione, prepara il contesto della soluzione, interroga il servizio AI e restituisce la risposta in streaming. Le interazioni sono persistite in cronologia e possono essere ripetute o eliminate in seguito.

### 4.4 Creazione progetti e librerie
Tramite il menu o comandi chat riconosciuti (es. `/libreria`, “crea libreria”, “aggiungi libreria di classi”) l’utente può avviare la creazione di un nuovo progetto o libreria. L’operazione è consentita solo se il profilo Sviluppo è selezionato, abilitato e la policy di modalità di lavoro lo permette.

### 4.5 Albero file e selezione
L’albero solution mostra i file e le cartelle del progetto corrente. La selezione corrente può essere salvata e ripristinata automaticamente dal database locale. L’utente può ricaricare l’albero della soluzione o di una cartella specifica.

### 4.6 Applicazione modifiche
Quando l’AI propone modifiche al codice, viene aperta una finestra di conferma con l’elenco dei file coinvolti. L’utente può applicare le modifiche sul progetto oppure annullare. In presenza di creazioni o numerosi file, viene mostrato un avviso di controllo prima dell’applicazione.

### 4.7 Compilazione ed esecuzione test
Dalla finestra “Compila ed esegui” l’utente seleziona il progetto target. Prima di avviare la compilazione è obbligatorio confermare, tramite casella di controllo, che il progetto utilizzi esclusivamente ambiente e database di test, ovvero dati non reali. Solo dopo questa conferma è possibile compilare e avviare il progetto. Per applicazioni web si intende l’uso della configurazione di Sviluppo con database di test separato dalla produzione.

### 4.8 Anteprima grafici
È disponibile un’anteprima dei grafici generati in chat, basata su Mermaid. L’utente può scegliere il tipo di disposizione, spostare i nodi tramite trascinamento, usare la rotella del mouse per lo zoom, applicare zoom più/meno, adattare il grafo alla finestra e stampare il solo grafico.

### 4.9 Esportazione in produzione
La finestra di esportazione mostra l’anteprima dell’operazione verso produzione. Prima di sovrascrivere l’ambiente produttivo è consigliato creare un backup ZIP. L’utente può procedere con l’esportazione o annullare l’operazione.

### 4.10 Cronologia e ripetizione interazioni
Dalla cronologia chat l’utente può selezionare una voce passata per ripeterla, eliminarla o navigare verso lo scambio corrispondente. L’interfaccia consente di visualizzare l’ultimo scambio o l’intera conversazione con opzione di scorrimento.

## 5. Moduli e mappa funzionale

| Area | Elementi principali rilevati | Funzione |
|------|------------------------------|----------|
| Host e avvio | `App`, `App.xaml`, splash, `AppDatabase` | Inizializzazione runtime, database, temi, gestione errori e licenza |
| Finestra principale | `MainWindow`, `ThemedWindow`, WebView2 | Shell applicativa, barra di stato servizio AI, comandi workspace |
| Chat | `ChatTurnServizio`, `ChatTurnOrchestration`, streaming | Invio domande, orchestrazione turni AI, patch, risposte persistite |
| Albero file | `TreeManager`, `FileItem`, `GitIgnoreFilter` | Visualizzazione, selezione e persistenza nodi solution |
| Progetti | `ComandiProgettoConfig`, `ModalitaLavoroPolicy` | Creazione progetti/librerie e controllo abilitazioni per ruolo |
| Modifiche | `ConfermaModificheWindow`, griglia file | Revisione e applicazione controllata delle proposte AI |
| Compilazione | `CompilaSoluzioneWindow` | Compilazione ed esecuzione con gate ambiente di test |
| Grafici | `AnteprimaMermaidWindow` | Anteprima, zoom, stampa di diagrammi Mermaid |
| Esportazione | `AnteprimaEsportaWindow` | Backup ZIP e esportazione verso produzione |
| Cronologia | `ChatCronologiaVoce`, gestione messaggi persistiti | Archiviazione, ripetizione e navigazione interazioni |
| Temi e controlli | `Theme/Common/Metrics`, `Theme/Plus/Controls` | Stile condiviso, barre degli strumenti, componenti UI |

## 6. Integrazioni e configurazione

Il prodotto si integra con:
- motore di build MSBuild e compilatore Roslyn per l’analisi del contesto solution;
- database locale per configurazione comandi progetto, cronologia chat e selezione tree;
- componente WebView2 per la renderizzazione della chat e dei contenuti web interni;
- libreria di layout automatico per la disposizione dei grafici;
- controlli WPF personalizzati (`CustomWPFControls`) per finestre temate e toolbar.

La configurazione principale avviene tramite interfaccia utente: scelta del ruolo all’apertura workspace, selezione progetto per compilazione, conferma ambiente di test, attivazione licenza e preferenze tema. Non sono richieste credenziali né indirizzi host nell’ambito di questo manuale.

## 7. Pubblicazione, distribuzione e aggiornamento

Il progetto è compilato con dotnet CLI in configurazione Release per target `net8.0-windows`, architettura x64 e identificatore runtime `win-x64`. L’output è un eseguibile Windows (`WinExe`), non a file singolo e non autocontenuto. La lingua neutra è italiano con risorse satellite limitate a tale cultura. Sono presenti componenti di aggiornamento (`CheckUpdate`) gestiti come assembly portatili separati. La distribuzione commerciale deve rispettare l’architettura x64 e il prerequisito .NET 8.0 runtime o desktop, secondo le modalità di installazione definite dal canale di vendita.

## 8. Benefici commerciali e casi d'uso

Benefici:
- riduzione dei tempi di analisi di soluzioni Visual Studio grazie all’assistenza AI conversazionale;
- governance sulle modifiche: nulla viene applicato senza conferma esplicita dell’utente;
- protezione dei dati produttivi tramite obbligo di ambiente di test e backup prima dell’esportazione;
- tracciabilità completa delle interazioni tramite cronologia persistente;
- interfaccia in italiano e ottimizzata per schermi desktop ad alta risoluzione (minimo 1024x640, avvio massimizzato a 1280x720).

Casi d'uso tipici:
- analisi di impatto prima di modificare una soluzione .NET esistente;
- generazione guidata di nuove librerie o progetti all’interno di una solution;
- revisione e applicazione controllata di patch suggerite dall’AI;
- compilazione e test di progetti in isolamento da dati di produzione;
- preparazione pacchetti di esportazione con backup di sicurezza.

## 9. Note, limiti e supporto

- Il prodotto è destinato esclusivamente a sistemi Windows x64 con .NET 8.0.
- Il servizio AI può trovarsi in stato offline; in tale condizione l’interfaccia indica modalità sola lettura.
- Alcuni comandi di progetto sono abilitati solo per il profilo Sviluppo e previa scelta del ruolo.
- La compilazione e l’avvio sono bloccati finché non viene confermato l’uso di ambiente e database di test.
- L’esportazione in produzione è un’operazione critica: si raccomanda sempre il backup ZIP prima di sovrascrivere i dati esistenti.
- Per anomalie di runtime, l’applicazione dispone di gestione errori e finestra di log dedicata; contattare il canale di supporto commerciale indicato nel contratto di fornitura.
