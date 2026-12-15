using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using CodeMasterAI.Helper;
using CodeMasterAI.Pages;
using AgentAiHelper;
using AgentAiHelper.Models;
using AgentAiHelper.Registry;
using SoftStoreHelper;

namespace CodeMasterAI;

/// <summary>Inizializza le risorse dell’host e avvia la finestra principale.</summary>
public partial class App : Application
{
    /// <summary>Inizializza l’host e prepara il file dei comandi al primo avvio.</summary>
    private void App_OnStartup(object sender, StartupEventArgs e)
    {
        // Evita che la chiusura del dialogo password/accesso termini l'app
        // (WPF con OnLastWindowClose uscirebbe prima di MainWindow).
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ConfiguraRuntimeAlert();
        CollegaGestioneErroriRuntime();

        AppDatabase.EnsureInitialized();
        try { _ = ComandiProgettoConfig.Carica(); }
        catch (Exception ex) { AppLogger.Warn("Configurazione comandi progetto: " + ex.Message); }
        TemaFinestra.Attiva();
        ConfiguraConsultaAi();
        // MSBuild viene inizializzato al primo caricamento Roslyn, usando la solution attiva.
        // Modalità di lavoro: per-solution in .cmai (SceltaRuolo all'apertura workspace).
        _ = AvviaConSplashAsync();
    }

    private async Task AvviaConSplashAsync()
    {
        try
        {
            // Prima di splash, database e licenza: il messaggio non deve finire sotto altre finestre.
            var gitDisponibile = await GitPrerequisitoAvvio.VerificaEProponiInstallazioneAsync(null)
                .ConfigureAwait(true);

            var splash = new SplashAvvioWindow();
            splash.Show();
            await splash.EseguiAvvioAsync().ConfigureAwait(true);

            var main = new MainWindow();
            MainWindow = main;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            main.ApplicaEsitoAvvioAllApertura(splash.Errore);

            var mainPronta = new TaskCompletionSource<bool>();
            EventHandler? onRendered = null;
            onRendered = (_, __) =>
            {
                main.ContentRendered -= onRendered;
                mainPronta.TrySetResult(true);
            };
            main.ContentRendered += onRendered;
            main.Show();
            main.Activate();
            await mainPronta.Task.ConfigureAwait(true);
            // Splash solo dopo che la Main è a schermo e attiva.
            splash.Close();
            main.CollegaLogRuntimeUi();
            main.MostraAvvisiPostAvvio(gitDisponibile);
        }
        catch (Exception ex)
        {
            RuntimeErrorHost.Segnala(ex, "Avvio");
        }
    }

    private void CollegaGestioneErroriRuntime()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            RuntimeErrorHost.Segnala(args.Exception, "DispatcherUnhandledException");
            args.Handled = true;
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            RuntimeErrorHost.Segnala(args.Exception, "TaskScheduler.UnobservedTaskException");
            args.SetObserved();
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            // Se IsTerminating il runtime può comunque chiudere: log + messaggio best-effort.
            RuntimeErrorHost.Segnala(ex, "AppDomain.UnhandledException", mostraDialog: true);
        };
    }

    private void ConfiguraRuntimeAlert()
    {
        try
        {
            var ver = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "";
            RuntimeAlertReporter.Configure(HostLicenza.OpzioniClient(), HostConfig.CodiceApp, ver);
            RuntimeAlertReporter.BindProcess();
        }
        catch
        {
            // Alert non deve bloccare l'avvio.
        }
    }

    private static void ConfiguraConsultaAi()
    {
        // net8: TLS moderni già default (niente AssicuraTlsModerni legacy net48).
        var models = AppPaths.AiModelsFolder;
        var paths = new ConsultaAiHostPaths(models, models);
        ConsultaAiHostBootstrap.Configure(ModelCatalogPurposes.Codice, paths, settings =>
        {
            settings.SystemPrompt = CodeMasterAI.Helper.PromptSistemaCodeMaster.TestoCompleto();
            // Nessun Provider/URL/Model hardcoded: config host (Impostazioni AI) oppure SoftStore in prova.
            settings.BuiltInConsultaAiConfig = null;
        });
        // Precedenza: Impostazioni AI dell'host. SoftStore solo se manca config host attiva.
        PreferenzeAiStore.ApplicaABootstrap();
    }
}
