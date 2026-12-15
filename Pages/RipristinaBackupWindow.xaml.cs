using System;
using System.Collections.Generic;
using System.Windows;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;

namespace CodeMasterAI.Pages;

public partial class RipristinaBackupWindow : Window
{
    private readonly SolutionInfo _info;
    private readonly IReadOnlyList<MessaggioChatDto>? _messaggiChatAttiva;

    public bool RipristinoEseguito { get; private set; }
    public SessioneArchivioDto? SessioneRipristinata { get; private set; }

    public RipristinaBackupWindow(SolutionInfo info, IReadOnlyList<MessaggioChatDto>? messaggiChatAttiva = null)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _info = info ?? throw new ArgumentNullException(nameof(info));
        _messaggiChatAttiva = messaggiChatAttiva;
        ListaBackup.ItemsSource = WorkspaceBackupStore.Elenca(_info);
    }

    private void StoricoChat_OnClick(object sender, RoutedEventArgs e)
    {
        DateTime? giorno = null;
        if (ListaBackup.SelectedItem is WorkspaceBackupStore.VoceBackup v)
            giorno = v.DataLocale.Date;
        var win = new StoricoChatWindow(_info.SolutionPath ?? _info.SolutionDirectory ?? "", giorno)
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void ApriChat_OnClick(object sender, RoutedEventArgs e)
    {
        if (ListaBackup.SelectedItem is not WorkspaceBackupStore.VoceBackup voce)
        {
            MessageBox.Show(this, "Seleziona una copia di sicurezza.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var esito = BackupChatConsultazione.Carica(
            voce.PercorsoZip,
            _info.SolutionPath ?? _info.SolutionDirectory,
            _messaggiChatAttiva);
        if (esito == null || esito.ChatBackup == null
            || esito.ChatBackup.Messaggi == null || esito.ChatBackup.Messaggi.Count == 0)
        {
            MessageBox.Show(this, "Questa copia non ha una chat collegata.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var unito = BackupChatConsultazione.UnisciPerLettura(esito);
        var titolo = string.IsNullOrWhiteSpace(unito.Titolo) ? "Chat del backup" : unito.Titolo;
        if (esito.IdArchivio > 0)
            titolo = "Backup n. " + esito.IdArchivio + " · " + titolo;
        if (esito.Successive != null && esito.Successive.Count > 0)
            titolo += " (+ " + esito.Successive.Count + " chat successive)";
        unito.Titolo = titolo;
        var win = new LetturaChatWindow(unito) { Owner = this };
        win.ShowDialog();
    }

    private async void Ripristina_OnClick(object sender, RoutedEventArgs e)
    {
        if (ListaBackup.SelectedItem is not WorkspaceBackupStore.VoceBackup voce)
        {
            MessageBox.Show(this, "Seleziona una copia di sicurezza.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var chat = ChatSessioneArchivioStore.LeggiChatDaBackup(voce.PercorsoZip);
        var avvisoChat = chat != null && chat.Messaggi != null && chat.Messaggi.Count > 0
            ? "\n\nLa chat collegata a questa copia verrà resa attiva (la chat attuale verrà archiviata)."
            : "\n\nNessuna chat collegata: verranno ripristinati solo i file.";
        var avviso = MessageBox.Show(this,
            "Stai per sostituire i file del progetto con quelli della copia:\n"
            + voce.Nome + "\n(" + voce.DataLocale.ToString("dd/MM/yyyy HH:mm:ss") + ")"
            + avvisoChat + "\n\nContinuare?",
            "Conferma ripristino",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (avviso != MessageBoxResult.Yes)
            return;
        var dlg = new PromptFraseRipristinoWindow { Owner = this };
        if (dlg.ShowDialog() != true || !dlg.Confermato)
            return;
        try
        {
            IsEnabled = false;
            await WorkspaceBackupStore.RipristinaAsync(_info, voce.PercorsoZip).ConfigureAwait(true);
            SessioneRipristinata = chat != null && chat.Messaggi != null && chat.Messaggi.Count > 0
                ? chat
                : null;
            RipristinoEseguito = true;
            MessageBox.Show(this,
                SessioneRipristinata != null
                    ? "Ripristino completato (file + chat attiva)."
                    : "Ripristino file completato.",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Ripristino non riuscito.\n" + ex.Message, Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private void Chiudi_OnClick(object sender, RoutedEventArgs e) => Close();
}
