using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;

namespace CodeMasterAI.Pages;

public partial class SourceEditorWindow : Window
{
    private readonly string _percorso;
    private readonly SolutionInfo? _info;
    private readonly bool _solaLettura;
    private readonly string _chiaveAperte;
    private string _originale = "";
    private CompletionWindow? _completion;
    private static readonly Dictionary<string, SourceEditorWindow> Aperte =
        new Dictionary<string, SourceEditorWindow>(StringComparer.OrdinalIgnoreCase);

    public SourceEditorWindow(string percorso, int riga, SolutionInfo? info, bool solaLettura = false)
    {
        InitializeComponent();
        IconHelper.AssicuraIconaFinestra(this);
        _percorso = percorso ?? throw new ArgumentNullException(nameof(percorso));
        _info = info;
        _solaLettura = solaLettura;
        _chiaveAperte = (solaLettura ? "preview:" : "edit:") + _percorso;
        TxtPercorso.Text = _percorso;
        Title = solaLettura
            ? "Anteprima — " + Path.GetFileName(_percorso)
            : Path.GetFileName(_percorso) + " — CodeMasterAI";
        Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension(
            Path.GetExtension(_percorso));
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.IndentationSize = 4;
        Editor.IsReadOnly = solaLettura;
        if (solaLettura)
        {
            BtnSalva.Visibility = Visibility.Collapsed;
            ApplicaStileTema();
        }
        else
        {
            Editor.TextArea.TextEntering += TextArea_TextEntering;
            Editor.TextArea.TextEntered += TextArea_TextEntered;
        }

        CaricaFile(riga);
        Closed += (_, __) =>
        {
            Aperte.Remove(_chiaveAperte);
            _completion?.Close();
        };
    }

    /// <summary>Editor modificabile (Salva / completamento).</summary>
    public static void Apri(Window? owner, string percorso, int riga, SolutionInfo? info)
        => ApriInterno(owner, percorso, riga, info, solaLettura: false);

    /// <summary>Anteprima sola lettura, sfondo bianco e testo scuro.</summary>
    public static void ApriAnteprima(Window? owner, string percorso, SolutionInfo? info)
        => ApriInterno(owner, percorso, 1, info, solaLettura: true);

    static void ApriInterno(Window? owner, string percorso, int riga, SolutionInfo? info, bool solaLettura)
    {
        var chiave = (solaLettura ? "preview:" : "edit:") + percorso;
        if (Aperte.TryGetValue(chiave, out var esistente) && esistente.IsLoaded)
        {
            esistente.Activate();
            esistente.VaiARiga(riga);
            return;
        }

        var w = new SourceEditorWindow(percorso, riga, info, solaLettura);
        if (owner != null)
            w.Owner = owner;
        Aperte[chiave] = w;
        w.Show();
    }

    void ApplicaStileTema()
    {
        var bianco = Brushes.White;
        var testo = new SolidColorBrush(Color.FromRgb(0x1B, 0x22, 0x33));
        var numeri = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));
        var selezione = BrushTema("Theme.Selection")
            ?? new SolidColorBrush(Color.FromRgb(0xC8, 0xDB, 0xF5));

        Editor.Background = bianco;
        Editor.TextArea.Background = bianco;
        Editor.Foreground = testo;
        Editor.TextArea.SelectionForeground = testo;
        Editor.LineNumbersForeground = numeri;
        Editor.TextArea.SelectionBrush = selezione;
        Editor.TextArea.SelectionBorder = null;

        TxtStato.Text = "Anteprima (sola lettura) · Esc o Chiudi per uscire";
    }

    Brush? BrushTema(string chiave)
    {
        try
        {
            return TryFindResource(chiave) as Brush;
        }
        catch
        {
            return null;
        }
    }

    private void CaricaFile(int riga)
    {
        try
        {
            _originale = File.ReadAllText(_percorso);
            Editor.Text = _originale;
            VaiARiga(riga);
            if (!_solaLettura)
                TxtStato.Text = "Aperto · Ctrl+S salva · Ctrl+Spazio completamento";
            else
                TxtStato.Text = "Anteprima (sola lettura) · " + Path.GetFileName(_percorso);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, _solaLettura ? "Anteprima" : "Editor",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
        }
    }

    private void VaiARiga(int riga)
    {
        if (riga < 1 || Editor.Document == null)
            return;
        riga = Math.Min(riga, Editor.Document.LineCount);
        var line = Editor.Document.GetLineByNumber(riga);
        Editor.CaretOffset = line.Offset;
        Editor.ScrollToLine(riga);
        Editor.Focus();
    }

    private bool EModificato() =>
        !_solaLettura && !string.Equals(Editor.Text ?? "", _originale ?? "", StringComparison.Ordinal);

    private void Salva_OnClick(object sender, RoutedEventArgs e) => Salva();

    private bool Salva()
    {
        if (_solaLettura)
            return true;
        try
        {
            var daScrivere = Editor.Text ?? "";
            File.WriteAllText(_percorso, daScrivere);
            Editor.Text = daScrivere;
            _originale = daScrivere;
            TxtStato.Text = "Salvato · " + DateTime.Now.ToString("HH:mm:ss");
            SolutionRoslynIndex.InvalidaCache();
            SolutionMultiLangIndex.InvalidaCache();
            ContestoSolutionSessione.Invalida();
            if (Owner is MainWindow mwOwner)
                mwOwner.EliminaBackupChatCorrenteSePresente();
            Close();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Salva", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void Chiudi_OnClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (EModificato())
        {
            var r = MessageBox.Show(this,
                "Il file è stato modificato. Salvare prima di chiudere?",
                "Editor",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
            if (r == MessageBoxResult.Yes)
            {
                if (!Salva())
                {
                    e.Cancel = true;
                    return;
                }
            }
        }
        base.OnClosing(e);
    }

    private void Window_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_solaLettura)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            Salva();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Space && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            MostraCompletamento(forza: true);
            e.Handled = true;
        }
    }

    private void TextArea_TextEntering(object? sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length > 0 && _completion != null)
        {
            if (!char.IsLetterOrDigit(e.Text[0]) && e.Text[0] != '_')
                _completion.CompletionList.RequestInsertion(e);
        }
    }

    private void TextArea_TextEntered(object? sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length == 0)
            return;
        var c = e.Text[0];
        if (char.IsLetter(c) || c == '_' || c == '.')
            MostraCompletamento(forza: false);
    }

    private void MostraCompletamento(bool forza)
    {
        if (_solaLettura)
            return;
        var testo = Editor.Text ?? "";
        var offset = Editor.CaretOffset;
        var prefisso = RoslynEditorCompletion.EstraiPrefisso(testo, offset);
        if (!forza && prefisso.Length < 1)
            return;
        var voci = RoslynEditorCompletion.Suggerisci(_percorso, testo, offset, _info);
        if (voci.Count == 0)
            return;
        _completion?.Close();
        _completion = new CompletionWindow(Editor.TextArea);
        var data = _completion.CompletionList.CompletionData;
        foreach (var v in voci)
            data.Add(new CompletionDataRoslyn(v.Testo, v.Categoria));
        _completion.Closed += (_, __) => _completion = null;
        _completion.Show();
    }

    private sealed class CompletionDataRoslyn : ICompletionData
    {
        private readonly string _testo;
        private readonly string _categoria;
        public CompletionDataRoslyn(string testo, string categoria)
        {
            _testo = testo ?? "";
            _categoria = categoria ?? "";
        }
        public ImageSource? Image => null;
        public string Text => _testo;
        public object Content => _testo;
        public object Description => _categoria;
        public double Priority => 0;
        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            textArea.Document.Replace(completionSegment, _testo);
        }
    }
}
