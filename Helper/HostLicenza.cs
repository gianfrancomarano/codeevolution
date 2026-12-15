using System;
using System.Windows;
using SoftStoreHelper;
using SoftStoreWPFHelper;

namespace CodeMasterAI.Helper;

/// <summary>Collega CodeMasterAI ai servizi di licenza SoftStore e alle finestre WPF condivise.</summary>
public static class HostLicenza
{
    public static string MachineId => TrialActivationPolicy.ResolveHostname();

    public static LicenseKeyFileStore CreaStore()
    {
        LicenseDbStore.MaterializzaShadow(HostConfig.CodiceApp);
        return new LicenseKeyFileStore(AppPaths.LicenseShadowDirectory);
    }

    public static LicenseDeliveryCryptoOptions Crypto() =>
        new LicenseDeliveryCryptoOptions { DeliveryKeyBase64 = SoftStoreCryptoKeys.DeliveryKeyBase64 };

    public static SoftStoreClientOptions OpzioniClient() =>
        new SoftStoreClientOptions { BaseUrl = HostConfig.SoftStoreBaseUrl };

    public static LicenseLocalLoadResult CaricaLocale()
    {
        var store = CreaStore();
        return LicenseLocalFileLoader.Load(store, HostConfig.CodiceApp, Crypto(), MachineId);
    }

    public static bool HaLicenzaCommerciale()
    {
        var locale = CaricaLocale();
        return locale.IsUsable && !TrialActivationPolicy.IsTrialLicense(locale);
    }

    public static bool ETrialAttivo()
    {
        var locale = CaricaLocale();
        return locale.IsUsable && TrialActivationPolicy.IsTrialLicense(locale);
    }

    /// <summary>Attiva nella finestra condivisa, persiste la licenza in SQLite e chiude l’app per ricaricarla.</summary>
    public static void MostraAttivazione(Window? owner)
    {
        try
        {
            var dialog = new SoftStoreActivationWindow(new SoftStoreActivationHost
            {
                CodiceApp = HostConfig.CodiceApp,
                ProductDisplayName = NomeProdottoSicuro(),
                MachineIdProvider = () => MachineId,
                CreateStore = CreaStore,
                CreateActivationClient = () => new ProductActivationClient(OpzioniClient()),
                CreateOtpClient = () => new OtpAuthClient(OpzioniClient()),
                BuildBenvenutoUrl = () => new AttivazioneHelper(HostConfig.SoftStoreBaseUrl)
                    .BuildBenvenutoUrl(HostConfig.CodiceApp, MachineId, null, Environment.MachineName, string.Empty),
                OnLicenseInstalled = _ => LicenseDbStore.PersistiDaShadow(HostConfig.CodiceApp)
            });
            if (owner?.IsLoaded == true)
            {
                dialog.Owner = owner;
                dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            dialog.ShowDialog();
            if (dialog.RequiresRestartAfterLicenseInstall)
                Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                owner,
                "Impossibile aprire l'attivazione licenza:\n" + ex.Message,
                NomeProdottoSicuro(),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    /// <summary>Apre la gestione licenza e chiude l’app dopo un’importazione riuscita.</summary>
    public static void MostraStatoLicenza(Window owner)
    {
        try
        {
            var dialog = new SoftStoreLicenseStatusWindow(GetStatus, ImportKeyFile, MostraAttivazione) { Owner = owner };
            dialog.ShowDialog();
            if (dialog.LicenseImported && !owner.Dispatcher.HasShutdownStarted)
                Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, "Impossibile aprire la gestione licenza:\n" + ex.Message,
                NomeProdottoSicuro(), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Mostra lo stato commerciale e il messaggio sulla prova o sulla licenza locale.</summary>
    private static LicenseStatusInfo GetStatus()
    {
        var local = CaricaLocale();
        var trial = local.IsUsable && TrialActivationPolicy.IsTrialLicense(local);
        var message = trial ? "Periodo di prova attivo." : (local.Message ?? "");
        return LicenseStatusInfo.FromLocal(local, local.IsUsable && !trial, message);
    }

    /// <summary>Valida il file per CodeMasterAI e salva la licenza in SQLite.</summary>
    private static EncryptedLicenseImportResult ImportKeyFile(string sourcePath) =>
        SoftStoreLicenseFileImport.ImportKeyFile(sourcePath, HostConfig.CodiceApp, MachineId, CreaStore, Crypto(),
            () => LicenseDbStore.PersistiDaShadow(HostConfig.CodiceApp));

    private static string NomeProdottoSicuro() =>
        string.IsNullOrWhiteSpace(HostConfig.NomeProdotto) ? "CodeMasterAI" : HostConfig.NomeProdotto;
}
