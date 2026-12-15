using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CodeMasterAI.AppCode;
using CodeMasterAI.Helper;
using CodeMasterAI.Pages;
using AgentAiHelper;
using AgentAiHelper.Models;
using AgentAiHelper.Wpf;
using SolutionInfo = CodeMasterAI.Helper.SolutionInfo;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace CodeMasterAI.Helper;

/// <summary>
/// Gestisce la tree dell'esploratore soluzioni: caricamento, selezione, ricerca, context menu, drag/drop.
/// </summary>
public sealed class TreeManager
{
    private readonly MainWindow _host;
    private readonly ObservableCollection<FileItem> _treeRoots;
    private readonly TreeEsclusiStore _treeEsclusi;

    private FileItem? _selezione;
    private const string TreePathFormat = "CodeMasterAI.TreePath";
    private const string TreePathListFormat = "CodeMasterAI.TreePathList";
    private Point _treeDragStart;
    private bool _treeDragPending;
    private bool _sospesoSalvataggioEspansi;
    private readonly List<FileItem> _multiSelezione = new List<FileItem>();
    private FileItem? _multiAncora;

    private enum TipoRicercaSessione { Nessuna, NomeFile, Contenuto }
    private TipoRicercaSessione _ricercaTipo = TipoRicercaSessione.Nessuna;
    private string _ricercaQuery = "";
    private readonly List<string> _ricercaPath = new List<string>();
    private readonly List<HitRicercaContenuto> _ricercaHit = new List<HitRicercaContenuto>();
    private int _ricercaIndice = -1;

    /// <summary>Crea il manager per la tree.</summary>
    public TreeManager(MainWindow host, ObservableCollection<FileItem> treeRoots, TreeEsclusiStore treeEsclusi)
    {
        _host = host;
        _treeRoots = treeRoots;
        _treeEsclusi = treeEsclusi;
    }

    /// <summary>Ricarica la tree per una solution.</summary>
    public void RicaricaTree(SolutionInfo? solutionInfo, GitIgnoreFilter? gitIgnore)
    {
        // Preferisci espansione ancora in memoria; altrimenti quella salvata.
        var expanded = CatturaEspansi(_treeRoots);
        if (expanded.Count == 0)
            expanded = new HashSet<string>(SessioneTreeEspansioneStore.Carica(), StringComparer.OrdinalIgnoreCase);
        var selPaths = CatturaPercorsiSelezioneTree();
        PulisciMultiSelezione();
        _treeRoots.Clear();
        if (solutionInfo == null)
            return;
        var root = SolutionExplorerService.BuildSolutionTree(solutionInfo);
        _treeRoots.Add(root);
        ApplicaFlagProgettoAvvio();

        _sospesoSalvataggioEspansi = true;
        try
        {
            if (expanded.Count == 0)
                ApplicaVistaCompressa(root);
            else
                RipristinaEspansi(root, expanded);
        }
        finally
        {
            _sospesoSalvataggioEspansi = false;
        }

        SalvaEspansioneTreePersistita();
        _host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            RipristinaSelezioneTree(selPaths);
            SalvaEspansioneTreePersistita();
        }));
    }

    /// <summary>Ricarica la tree per una cartella.</summary>
    public void RicaricaTreeCartella(string folder)
    {
        var expanded = CatturaEspansi(_treeRoots);
        if (expanded.Count == 0)
            expanded = new HashSet<string>(SessioneTreeEspansioneStore.Carica(), StringComparer.OrdinalIgnoreCase);
        var selPaths = CatturaPercorsiSelezioneTree();
        PulisciMultiSelezione();
        _treeRoots.Clear();
        var root = new FileItem
        {
            Name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            FullPath = folder,
            IsDirectory = true,
            ChildrenLoaded = false,
            Kind = ExplorerNodeKind.Folder,
            Icon = IconHelper.GetSystemIcon(folder, true)
        };
        root.Children.Add(new FileItem { Name = "…", IsPlaceholder = true });
        _treeRoots.Add(root);

        _sospesoSalvataggioEspansi = true;
        try
        {
            if (expanded.Count == 0)
                ApplicaVistaCompressa(root);
            else
                RipristinaEspansi(root, expanded);
        }
        finally
        {
            _sospesoSalvataggioEspansi = false;
        }

        SalvaEspansioneTreePersistita();
        _host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            RipristinaSelezioneTree(selPaths);
            SalvaEspansioneTreePersistita();
        }));
    }

    /// <summary>Solo l'ultima selezione (nodo corrente), non la multi-selezione.</summary>
    private List<string> CatturaPercorsiSelezioneTree()
    {
        var res = new List<string>();
        if (_selezione == null || _selezione.IsPlaceholder
            || string.IsNullOrWhiteSpace(_selezione.FullPath))
            return res;
        try { res.Add(Path.GetFullPath(_selezione.FullPath)); }
        catch { /* ignore */ }
        return res;
    }

    /// <summary>File attivo nell'esploratore (null se la selezione è una cartella o un placeholder).</summary>
    private string? SelezionaFileAttivo()
    {
        var percorsi = CatturaPercorsiSelezioneTree();
        var p = percorsi.Count > 0 ? percorsi[0] : null;
        return p != null && File.Exists(p) ? p : null;
    }

    private void RipristinaSelezioneTree(IList<string>? percorsi)
    {
        if (percorsi == null || percorsi.Count == 0 || _treeRoots.Count == 0)
            return;
        string? path = null;
        foreach (var p in percorsi)
        {
            if (!string.IsNullOrWhiteSpace(p))
            {
                path = p;
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(path))
            return;
        PulisciMultiSelezione();
        if (!EspandiESelezionaInTree(path!))
            return;
        if (_selezione != null && !_selezione.IsPlaceholder)
            ImpostaMultiSelezioneSingola(_selezione);
    }

    public void SalvaSelezioneTreePersistita()
    {
        var paths = CatturaPercorsiSelezioneTree();
        SessioneTreeSelezioneStore.Salva(paths);
    }

    public void SalvaEspansioneTreePersistita()
    {
        if (_sospesoSalvataggioEspansi)
            return;
        var paths = CatturaEspansi(_treeRoots).ToList();
        SessioneTreeEspansioneStore.Salva(paths);
    }

    public void ProvaRipristinoSelezioneTreeDaDb()
    {
        var paths = SessioneTreeSelezioneStore.Carica();
        if (paths.Count == 0)
            return;
        _host.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            RipristinaSelezioneTree(paths);
            SalvaEspansioneTreePersistita();
        }));
    }

    /// <summary>
    /// Vista compressa: soluzione (o radice) aperta, solo cartelle progetto visibili (progetti chiusi).
    /// </summary>
    private void ApplicaVistaCompressa(FileItem root)
    {
        if (root == null)
            return;
        CollassaNodoTreeRicorsivo(root);
        if (root.Kind == ExplorerNodeKind.Solution
            || root.Kind == ExplorerNodeKind.Folder)
        {
            if (root.Kind == ExplorerNodeKind.Folder && !root.ChildrenLoaded)
                LoadTreeChildren(root);
            root.IsExpanded = true;
        }
        // I progetti restano chiusi: si vedono solo come figli della solution.
    }

    private static HashSet<string> CatturaEspansi(IEnumerable<FileItem> roots)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(FileItem n)
        {
            if (n.IsExpanded && !string.IsNullOrEmpty(n.FullPath))
                set.Add(n.FullPath);
            foreach (var c in n.Children)
                Walk(c);
        }
        foreach (var r in roots)
            Walk(r);
        return set;
    }

    private void RipristinaEspansi(FileItem node, HashSet<string> expanded)
    {
        if (!string.IsNullOrEmpty(node.FullPath) && expanded.Contains(node.FullPath))
        {
            if ((node.Kind == ExplorerNodeKind.Project || node.Kind == ExplorerNodeKind.Folder) && !node.ChildrenLoaded)
                LoadTreeChildren(node);
            node.IsExpanded = true;
        }
        foreach (var c in node.Children.ToList())
            RipristinaEspansi(c, expanded);
    }

    private static FileItem? TrovaNodo(FileItem root, string path)
    {
        if (string.Equals(root.FullPath, path, StringComparison.OrdinalIgnoreCase))
            return root;
        foreach (var c in root.Children)
        {
            var f = TrovaNodo(c, path);
            if (f != null)
                return f;
        }
        return null;
    }

    public void TreeSoluzione_OnExpanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TreeViewItem tvi || tvi.DataContext is not FileItem item)
            return;
        if (!item.ChildrenLoaded && (item.Kind == ExplorerNodeKind.Project || item.Kind == ExplorerNodeKind.Folder))
            LoadTreeChildren(item);
        SalvaEspansioneTreePersistita();
    }

    public void TreeSoluzione_OnCollapsed(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TreeViewItem tvi || tvi.DataContext is not FileItem)
            return;
        SalvaEspansioneTreePersistita();
    }

    private void LoadTreeChildren(FileItem node)
    {
        var radice = _host._solutionInfo?.SolutionDirectory;
        SolutionExplorerService.LoadProjectChildren(node, _host._gitIgnore, _treeEsclusi, radice);
    }

    private List<string> FiltraPercorsiVisibiliInTree(IEnumerable<string> paths)
    {
        var radice = _host._solutionInfo?.SolutionDirectory;
        return paths
            .Where(p => !_treeEsclusi.EscludiDaRicerca(p, radice))
            .ToList();
    }

    public void TreeSoluzione_OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        _selezione = e.NewValue as FileItem;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
        {
            SalvaSelezioneTreePersistita();
            return;
        }
        if (_selezione == null || _selezione.IsPlaceholder)
            return;

        // Selezione soluzione: mostra le cartelle progetto (vista compressa se era chiusa).
        if (_selezione.Kind == ExplorerNodeKind.Solution && !_selezione.IsExpanded)
            _selezione.IsExpanded = true;

        if (_multiSelezione.Count == 1 && ReferenceEquals(_multiSelezione[0], _selezione))
        {
            SalvaSelezioneTreePersistita();
            return;
        }
        ImpostaMultiSelezioneSingola(_selezione);
        SalvaSelezioneTreePersistita();
    }

    /// <summary>Espande il nodo soluzione e apre ogni progetto figlio nell'explorer.</summary>
    private void EspandiSoluzioneConProgetti(FileItem soluzione)
    {
        if (soluzione == null)
            return;

        if (soluzione.Kind == ExplorerNodeKind.Folder && !soluzione.ChildrenLoaded)
            LoadTreeChildren(soluzione);

        soluzione.IsExpanded = true;
        foreach (var figlio in soluzione.Children)
        {
            if (figlio == null || figlio.IsPlaceholder)
                continue;
            if (figlio.Kind != ExplorerNodeKind.Project && figlio.Kind != ExplorerNodeKind.Folder)
                continue;
            if ((figlio.Kind == ExplorerNodeKind.Project || figlio.Kind == ExplorerNodeKind.Folder)
                && !figlio.ChildrenLoaded)
                LoadTreeChildren(figlio);
            figlio.IsExpanded = true;
        }
    }

    public void TreeSoluzione_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;
        var item = TrovaFileItemDaDipendenza(e.OriginalSource as DependencyObject) ?? _selezione;
        if (item == null || item.IsPlaceholder || item.IsDirectory)
            return;
        if (item.Kind != ExplorerNodeKind.File)
            return;
        if (string.IsNullOrWhiteSpace(item.FullPath) || !File.Exists(item.FullPath))
            return;
        e.Handled = true;
        Pages.SourceEditorWindow.ApriAnteprima(_host, item.FullPath, _host._solutionInfo);
    }

    public void TreeSoluzione_OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        while (dep != null)
        {
            if (dep is TreeViewItem tvi)
            {
                if (tvi.DataContext is FileItem fi && !fi.IsPlaceholder)
                {
                    if (!fi.IsMultiSelected)
                        ImpostaMultiSelezioneSingola(fi);
                    tvi.IsSelected = true;
                    _selezione = fi;
                }
                break;
            }
            dep = VisualTreeHelper.GetParent(dep);
        }
    }

    /// <summary>Nodo tree corrente (selezione o SelectedItem).</summary>
    public FileItem? NodoTreeCorrente()
    {
        var n = (_selezione ?? _host.TreeSoluzione.SelectedItem as FileItem);
        if (n == null || n.IsPlaceholder || string.IsNullOrWhiteSpace(n.FullPath))
            return null;
        return n;
    }

    /// <summary>Aggiorna le azioni dell'Explorer per la selezione e il profilo corrente.</summary>
    public void TreeMenu_OnOpening(object sender, ContextMenuEventArgs e)
    {
        var n = NodoTreeCorrente();
        var ok = n != null && (File.Exists(n.FullPath) || Directory.Exists(n.FullPath));
        var isFile = ok && n!.Kind == ExplorerNodeKind.File && File.Exists(n.FullPath);
        var puoModificare = ok && n!.Kind != ExplorerNodeKind.Solution;
        var menu = _host.TreeSoluzione.ContextMenu;
        if (menu == null)
            return;
        foreach (var obj in menu.Items)
        {
            if (obj is not MenuItem mi)
                continue;
            var tag = mi.Tag as string ?? "";
            switch (tag)
            {
                case "allega":
                    mi.IsEnabled = PercorsiAllegabiliDaTree().Count > 0;
                    break;
                case "aggiorna":
                    mi.IsEnabled = _host._solutionInfo != null;
                    break;
                case "comprimi":
                case "esplodi":
                    mi.IsEnabled = _treeRoots.Count > 0;
                    break;
                case "anteprima":
                    mi.IsEnabled = isFile;
                    break;
                case "apriVs":
                case "apriExplorer":
                case "copiaPath":
                case "copiaNome":
                case "proprieta":
                    mi.IsEnabled = ok;
                    break;
                case "rinomina":
                    mi.IsEnabled = puoModificare && _host._contestoUtente.PuoApplicareModifiche;
                    break;
                case "elimina":
                    mi.IsEnabled = puoModificare
                                   && _host._contestoUtente.ModalitaScelta
                                   && ModalitaLavoroPolicy.PuoEliminareFile(_host._contestoUtente.Modalita)
                                   && _host._contestoUtente.Stato == StatoComunicazione.Modifica;
                    break;
                case "escludi":
                    mi.IsEnabled = puoModificare && PercorsiAllegabiliDaTree().Count > 0;
                    break;
                case "mostraEsclusi":
                    mi.IsEnabled = _host._solutionInfo != null;
                    mi.IsChecked = _treeEsclusi.MostraEsclusi;
                    break;
                case "gestisciEsclusi":
                    mi.IsEnabled = _host._solutionInfo != null && _treeEsclusi.Conteggio > 0;
                    break;
                case "progettoAvvio":
                {
                    var isProj = ok && n != null && n.Kind == ExplorerNodeKind.Project
                                 && File.Exists(n.FullPath);
                    mi.IsEnabled = isProj;
                    mi.IsChecked = isProj && n!.IsProgettoAvvio;
                    break;
                }
            }
        }
    }

    public void TreeMenu_ProgettoAvvio_OnClick(object sender, RoutedEventArgs e)
    {
        var n = NodoTreeCorrente();
        if (n == null || n.Kind != ExplorerNodeKind.Project || string.IsNullOrWhiteSpace(n.FullPath))
        {
            _host.ImpostaStatus("Seleziona un progetto (.csproj / .vbproj).");
            return;
        }
        if (!File.Exists(n.FullPath))
        {
            _host.ImpostaStatus("Progetto non trovato sul disco.");
            return;
        }

        var attuale = ProgettoAvvioStore.Carica();
        if (string.Equals(attuale, n.FullPath, StringComparison.OrdinalIgnoreCase))
        {
            ProgettoAvvioStore.Salva("");
            ApplicaFlagProgettoAvvio();
            _host.ImpostaStatus("Progetto di avvio rimosso.");
            return;
        }

        ProgettoAvvioStore.Salva(n.FullPath);
        ApplicaFlagProgettoAvvio();
        _host.ImpostaStatus("Progetto di avvio: " + n.Name);
    }

    /// <summary>Applica IsProgettoAvvio a tutti i nodi progetto in tree.</summary>
    public void ApplicaFlagProgettoAvvio()
    {
        var path = ProgettoAvvioStore.Carica();
        foreach (var root in _treeRoots)
            ApplicaFlagProgettoAvvioRicorsivo(root, path);
    }

    private static void ApplicaFlagProgettoAvvioRicorsivo(FileItem nodo, string pathAvvio)
    {
        if (nodo.Kind == ExplorerNodeKind.Project)
        {
            nodo.IsProgettoAvvio = !string.IsNullOrWhiteSpace(pathAvvio)
                && string.Equals(nodo.FullPath, pathAvvio, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var figlio in nodo.Children)
            ApplicaFlagProgettoAvvioRicorsivo(figlio, pathAvvio);
    }

    public void TreeMenu_Allega_OnClick(object sender, RoutedEventArgs e) =>
        AllegaSelezioneTreeAllaDomanda();

    public void TreeMenu_Escludi_OnClick(object sender, RoutedEventArgs e)
    {
        if (_host._solutionInfo == null)
            return;
        var paths = PercorsiAllegabiliDaTree();
        if (paths.Count == 0)
        {
            _host.ImpostaStatus("Seleziona file o cartelle da escludere.");
            return;
        }
        var n = _treeEsclusi.Escludi(paths, _host._solutionInfo.SolutionDirectory);
        AggiornaSoluzioneTree();
        _host.ImpostaStatus(n == 0
            ? "Già esclusi dalla tree."
            : (n == 1 ? "Escluso dalla tree: " + Path.GetFileName(paths[0].TrimEnd('\\', '/'))
                : n + " elementi esclusi dalla tree."));
        AggiungiLogServizio("Tree esclusi: +" + n);
    }

    public void TreeMenu_MostraEsclusi_OnClick(object sender, RoutedEventArgs e)
    {
        _treeEsclusi.MostraEsclusi = !_treeEsclusi.MostraEsclusi;
        if (sender is MenuItem mi)
            mi.IsChecked = _treeEsclusi.MostraEsclusi;
        AggiornaSoluzioneTree();
        _host.ImpostaStatus(_treeEsclusi.MostraEsclusi
            ? "Mostra esclusi: ON (comparono in tree e nella ricerca contesto)."
            : "Mostra esclusi: OFF (nascosti e saltati dalla ricerca).");
    }

    public void TreeMenu_GestisciEsclusi_OnClick(object sender, RoutedEventArgs e)
    {
        if (_host._solutionInfo == null)
            return;
        var elenco = _treeEsclusi.ElencaAssoluti(_host._solutionInfo.SolutionDirectory);
        if (elenco.Count == 0)
        {
            _host.ImpostaStatus("Nessun elemento escluso.");
            return;
        }
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Elementi esclusi dalla tree (" + elenco.Count + ").");
        sb.AppendLine("Sì = includi di nuovo TUTTI; No = lascia esclusi; Annulla = chiudi.");
        sb.AppendLine();
        foreach (var p in elenco.Take(40))
            sb.AppendLine("- " + p);
        if (elenco.Count > 40)
            sb.AppendLine("… e altri " + (elenco.Count - 40));
        var scelta = MessageBox.Show(_host, sb.ToString(), "Elementi esclusi",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (scelta != MessageBoxResult.Yes)
            return;
        var n = _treeEsclusi.Includi(elenco, _host._solutionInfo.SolutionDirectory);
        AggiornaSoluzioneTree();
        _host.ImpostaStatus(n + " elementi di nuovo in tree.");
        AggiungiLogServizio("Tree esclusi: ripristinati " + n);
    }

    public void TreeMenu_Aggiorna_OnClick(object sender, RoutedEventArgs e) =>
        AggiornaSoluzioneTree();

    /// <summary>Comprime: solo cartelle progetto sotto la solution (progetti chiusi).</summary>
    public void TreeMenu_Comprimi_OnClick(object sender, RoutedEventArgs e)
    {
        _sospesoSalvataggioEspansi = true;
        try
        {
            foreach (var root in _treeRoots)
                ApplicaVistaCompressa(root);
        }
        finally
        {
            _sospesoSalvataggioEspansi = false;
        }
        SalvaEspansioneTreePersistita();
        _host.ImpostaStatus("Tree: vista compressa (solo progetti).");
    }

    /// <summary>Esplode: apre solution e progetti (primo livello file/cartelle).</summary>
    public void TreeMenu_Esplodi_OnClick(object sender, RoutedEventArgs e)
    {
        _sospesoSalvataggioEspansi = true;
        try
        {
            foreach (var root in _treeRoots)
                EspandiSoluzioneConProgetti(root);
        }
        finally
        {
            _sospesoSalvataggioEspansi = false;
        }
        SalvaEspansioneTreePersistita();
        _host.ImpostaStatus("Tree: progetti espansi.");
    }

    private static void CollassaNodoTreeRicorsivo(FileItem? nodo)
    {
        if (nodo == null)
            return;
        foreach (var c in nodo.Children)
        {
            if (c == null || c.IsPlaceholder)
                continue;
            CollassaNodoTreeRicorsivo(c);
        }
        if (nodo.Kind == ExplorerNodeKind.Solution
            || nodo.Kind == ExplorerNodeKind.Project
            || nodo.Kind == ExplorerNodeKind.Folder)
            nodo.IsExpanded = false;
    }

    public void TreeMenu_Anteprima_OnClick(object sender, RoutedEventArgs e)
    {
        var n = NodoTreeCorrente();
        if (n == null || n.Kind != ExplorerNodeKind.File || !File.Exists(n.FullPath))
        {
            _host.ImpostaStatus("Seleziona un file per l'anteprima.", busy: false);
            return;
        }
        Pages.SourceEditorWindow.ApriAnteprima(_host, n.FullPath, _host._solutionInfo);
    }

    public async void TreeMenu_ApriVs_OnClick(object sender, RoutedEventArgs e)
        => await ApriEsplicitoInVisualStudioAsync(NodoTreeCorrente()?.FullPath);

    public void TreeMenu_ApriExplorer_OnClick(object sender, RoutedEventArgs e)
    {
        var n = NodoTreeCorrente();
        if (n == null)
            return;
        if (!TreeShellHelper.ApriInExplorer(n.FullPath))
            MessageBox.Show(_host, "Impossibile aprire Esplora file.", "Esplora soluzione",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void TreeMenu_CopiaPercorso_OnClick(object sender, RoutedEventArgs e)
    {
        var n = NodoTreeCorrente();
        if (n == null)
            return;
        TreeShellHelper.CopiaPercorso(n.FullPath);
        _host.ImpostaStatus("Percorso copiato.");
    }

    public void TreeMenu_CopiaNome_OnClick(object sender, RoutedEventArgs e)
    {
        var n = NodoTreeCorrente();
        if (n == null)
            return;
        TreeShellHelper.CopiaNome(n.FullPath);
        _host.ImpostaStatus("Nome copiato.");
    }

    public void TreeMenu_Rinomina_OnClick(object sender, RoutedEventArgs e)
    {
        var n = NodoTreeCorrente();
        if (n == null)
            return;
        if (!_host._contestoUtente.PuoApplicareModifiche)
        {
            MessageBox.Show(_host, _host._contestoUtente.MessaggioSeNonPuoApplicare()
                                  ?? ModalitaLavoroPolicy.MessaggioServeStatoModifica(),
                "Analizza", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var nuovo = TreeShellHelper.Rinomina(_host, n.FullPath);
        if (nuovo == null)
            return;
        AggiornaSoluzioneTree();
        EspandiESelezionaInTree(nuovo);
        _host.ImpostaStatus("Rinominato: " + Path.GetFileName(nuovo));
    }

    public void TreeMenu_Elimina_OnClick(object sender, RoutedEventArgs e)
    {
        var n = NodoTreeCorrente();
        if (n == null)
            return;
        if (!_host._contestoUtente.ModalitaScelta
            || !ModalitaLavoroPolicy.PuoEliminareFile(_host._contestoUtente.Modalita)
            || _host._contestoUtente.Stato != StatoComunicazione.Modifica)
        {
            var msg = _host._contestoUtente.Stato != StatoComunicazione.Modifica
                ? (_host._contestoUtente.MessaggioSeNonPuoApplicare() ?? ModalitaLavoroPolicy.MessaggioServeStatoModifica())
                : ModalitaLavoroPolicy.MessaggioBlocco(_host._contestoUtente.Modalita, "eliminare file");
            MessageBox.Show(_host, msg, "Elimina", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var riepilogo = "Sposta nel Cestino:\n\n" + n.FullPath;
        if (!ConfermaFraseHost.Chiedi(_host, "Elimina", riepilogo, ConfermaFraseHost.FraseElimina))
            return;

        if (!TreeShellHelper.EliminaNelCestino(_host, n.FullPath, saltaConfermaSiNo: true))
            return;
        AggiornaSoluzioneTree();
        _host.ImpostaStatus("Spostato nel Cestino: " + n.Name);
        AggiungiLogServizio("Cestino: " + n.FullPath);
    }

    public void TreeMenu_Proprieta_OnClick(object sender, RoutedEventArgs e)
    {
        var n = NodoTreeCorrente();
        if (n == null)
            return;
        if (!TreeShellHelper.MostraProprieta(n.FullPath))
            MessageBox.Show(_host, "Impossibile aprire le proprietà.", "Esplora soluzione",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void MainWindow_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.A
            && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
            && (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
        {
            if (PercorsiAllegabiliDaTree().Count > 0)
            {
                e.Handled = true;
                AllegaSelezioneTreeAllaDomanda();
            }
            return;
        }
        if (e.Key == Key.F3)
        {
            e.Handled = true;
            AvviaRicercaPerNome();
            return;
        }
        if (e.Key == Key.F4)
        {
            e.Handled = true;
            RicercaSuccessiva();
            return;
        }
        if (e.Key == Key.F5)
        {
            e.Handled = true;
            AggiornaSoluzioneTree();
            return;
        }
        if (e.Key == Key.F6)
        {
            e.Handled = true;
            AvviaRicercaPerContenuto();
        }
    }

    public void RicercaTree_OnClick(object sender, RoutedEventArgs e) => AvviaRicercaPerNome();

    public void RicercaContenuto_OnClick(object sender, RoutedEventArgs e) => AvviaRicercaPerContenuto();

    public void AggiornaTree_OnClick(object sender, RoutedEventArgs e) => AggiornaSoluzioneTree();

    public void AvviaRicercaPerNome()
    {
        if (!AssicuraSoluzioneAperta("Ricerca file"))
            return;
        var query = Microsoft.VisualBasic.Interaction.InputBox(
            "Cerca file per nome (anche parziale):",
            "Ricerca file (F3)",
            _ricercaTipo == TipoRicercaSessione.NomeFile ? _ricercaQuery : "");
        if (string.IsNullOrWhiteSpace(query))
            return;

        _host.ImpostaStatus("Ricerca file…", busy: true, allowCancel: false);
        ForzaAggiornamentoStatusUi();
        AggiungiLogServizio("F3 ricerca nome: «" + query.Trim() + "»");

        List<string> trovati;
        try
        {
            trovati = TreeSearchHelper.CercaPerNome(
                _host._solutionInfo!.SolutionDirectory, query, _host._gitIgnore).ToList();
        }
        catch (Exception ex)
        {
            _host.ImpostaStatus("Ricerca file fallita.", busy: false);
            MessageBox.Show(_host, ex.Message, "Ricerca file", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        trovati = FiltraPercorsiVisibiliInTree(trovati);
        _ricercaTipo = TipoRicercaSessione.NomeFile;
        _ricercaQuery = query.Trim();
        _ricercaPath.Clear();
        _ricercaPath.AddRange(trovati);
        _ricercaHit.Clear();
        _ricercaIndice = -1;

        if (trovati.Count == 0)
        {
            _host.ImpostaStatus("Ricerca conclusa: nessun file per «" + _ricercaQuery + "».", busy: false);
            MessageBox.Show(_host, "Nessun file trovato per «" + _ricercaQuery + "».", "Ricerca file",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _host.ImpostaStatus(
            "Ricerca conclusa: " + trovati.Count + " file per «" + _ricercaQuery + "».",
            busy: false);
        RicercaSuccessiva();
    }

    public void AvviaRicercaPerContenuto()
    {
        if (!AssicuraSoluzioneAperta("Ricerca contenuto"))
            return;
        var query = Microsoft.VisualBasic.Interaction.InputBox(
            "Cerca nel contenuto dei file della soluzione:",
            "Ricerca contenuto (F6)",
            _ricercaTipo == TipoRicercaSessione.Contenuto ? _ricercaQuery : "");
        if (string.IsNullOrWhiteSpace(query))
            return;

        _host.ImpostaStatus("Ricerca contenuto…", busy: true, allowCancel: false);
        ForzaAggiornamentoStatusUi();
        AggiungiLogServizio("F6 ricerca contenuto: «" + query.Trim() + "»");

        List<HitRicercaContenuto> hits;
        try
        {
            hits = TreeSearchHelper.CercaPerContenuto(
                _host._solutionInfo!.SolutionDirectory, query, _host._gitIgnore).ToList();
        }
        catch (Exception ex)
        {
            _host.ImpostaStatus("Ricerca contenuto fallita.", busy: false);
            MessageBox.Show(_host, ex.Message, "Ricerca contenuto",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        hits = hits.Where(h => !_treeEsclusi.EscludiDaRicerca(h.Percorso, _host._solutionInfo!.SolutionDirectory))
            .ToList();
        _ricercaTipo = TipoRicercaSessione.Contenuto;
        _ricercaQuery = query.Trim();
        _ricercaHit.Clear();
        _ricercaHit.AddRange(hits);
        _ricercaPath.Clear();
        foreach (var h in hits)
        {
            if (!_ricercaPath.Any(p => string.Equals(p, h.Percorso, StringComparison.OrdinalIgnoreCase)))
                _ricercaPath.Add(h.Percorso);
        }
        _ricercaIndice = -1;

        if (hits.Count == 0)
        {
            _host.ImpostaStatus("Ricerca conclusa: nessun contenuto per «" + _ricercaQuery + "».", busy: false);
            MessageBox.Show(_host, "Nessun risultato per «" + _ricercaQuery + "».", "Ricerca contenuto",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _host.ImpostaStatus(
            "Ricerca conclusa: " + hits.Count + " match per «" + _ricercaQuery + "». Scegli da aprire…",
            busy: false);

        var dlg = new RisultatiRicercaWindow { Owner = _host };
        dlg.Imposta(_ricercaQuery, hits);
        if (dlg.ShowDialog() != true || dlg.Selezionato == null)
        {
            _host.ImpostaStatus(
                "Ricerca conclusa: " + hits.Count + " match. Premi F4 per scorrere (o riapri Contenuto F6).",
                busy: false);
            return;
        }

        var hit = dlg.Selezionato;
        var idx = _ricercaHit.FindIndex(h =>
            string.Equals(h.Percorso, hit.Percorso, StringComparison.OrdinalIgnoreCase)
            && h.Riga == hit.Riga);
        _ricercaIndice = idx >= 0 ? idx : 0;
        EspandiESelezionaInTree(hit.Percorso);
        ApriHitInVisualStudio(hit.Percorso, hit.Riga);
        _host.ImpostaStatus(
            "Trovato " + (_ricercaIndice + 1) + "/" + _ricercaHit.Count
            + ": " + Path.GetFileName(hit.Percorso) + ":" + hit.Riga
            + " · F4 = successivo",
            busy: false);
    }

    public void RicercaSuccessiva()
    {
        if (_ricercaTipo == TipoRicercaSessione.Nessuna
            || (_ricercaPath.Count == 0 && _ricercaHit.Count == 0))
        {
            _host.ImpostaStatus("Nessuna ricerca attiva. Usa F3 (file) o F6 (contenuto).", busy: false);
            return;
        }

        if (_ricercaTipo == TipoRicercaSessione.Contenuto && _ricercaHit.Count > 0)
        {
            _ricercaIndice = (_ricercaIndice + 1) % _ricercaHit.Count;
            var hit = _ricercaHit[_ricercaIndice];
            EspandiESelezionaInTree(hit.Percorso);
            ApriHitInVisualStudio(hit.Percorso, hit.Riga);
            _host.ImpostaStatus(
                "Trovato " + (_ricercaIndice + 1) + "/" + _ricercaHit.Count
                + ": " + Path.GetFileName(hit.Percorso) + ":" + hit.Riga
                + " · F4 = successivo",
                busy: false);
            return;
        }

        if (_ricercaPath.Count == 0)
        {
            _host.ImpostaStatus("Nessun risultato per la ricerca corrente.", busy: false);
            return;
        }

        _ricercaIndice = (_ricercaIndice + 1) % _ricercaPath.Count;
        var path = _ricercaPath[_ricercaIndice];
        if (!EspandiESelezionaInTree(path))
        {
            _host.ImpostaStatus(
                "Trovato " + (_ricercaIndice + 1) + "/" + _ricercaPath.Count
                + " ma non è nella tree: " + path,
                busy: false);
            return;
        }

        _host.ImpostaStatus(
            "Trovato " + (_ricercaIndice + 1) + "/" + _ricercaPath.Count
            + ": " + Path.GetFileName(path)
            + " · F4 = successivo",
            busy: false);
        AggiungiLogServizio("Ricerca successiva: " + path);
    }

    private void ForzaAggiornamentoStatusUi()
    {
        try
        {
            _host.Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
        }
        catch
        {
            // ignore
        }
    }

    public void AggiornaSoluzioneTree()
    {
        if (!AssicuraSoluzioneAperta("Aggiorna soluzione"))
            return;
        try
        {
            _host.ImpostaStatus("Aggiornamento tree…", busy: true, allowCancel: false);
            if (File.Exists(_host._solutionInfo!.SolutionPath)
                && (_host._solutionInfo.SolutionPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)
                    || _host._solutionInfo.SolutionPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)))
            {
                _host._solutionInfo = SolutionExplorerService.LoadSolution(_host._solutionInfo.SolutionPath);
                _host._gitIgnore = SolutionExplorerService.CreateGitIgnore(_host._solutionInfo.SolutionDirectory);
                RicaricaTree(_host._solutionInfo, _host._gitIgnore);
            }
            else
            {
                RicaricaTreeCartella(_host._solutionInfo.SolutionDirectory);
            }
            _host.ImpostaStatus("Tree aggiornata.", busy: false);
            AggiungiLogServizio("Tree soluzione ricaricata (manuale)");
        }
        catch (Exception ex)
        {
            _host.ImpostaStatus("Aggiornamento fallito.", busy: false);
            MessageBox.Show(_host, ex.Message, "Aggiorna soluzione",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool AssicuraSoluzioneAperta(string titolo)
    {
        if (_host._solutionInfo != null && !string.IsNullOrWhiteSpace(_host._solutionInfo.SolutionDirectory))
            return true;
        MessageBox.Show(_host, "Apri prima una soluzione o una cartella.", titolo,
            MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    public bool EspandiESelezionaInTree(string pathCompleto)
    {
        if (string.IsNullOrWhiteSpace(pathCompleto) || _treeRoots.Count == 0)
            return false;
        pathCompleto = Path.GetFullPath(pathCompleto);
        FileItem? trovato = null;
        foreach (var root in _treeRoots)
        {
            trovato = EspandiFinoAlPercorso(root, pathCompleto);
            if (trovato != null)
                break;
        }
        if (trovato == null)
            return false;
        _selezione = trovato;
        _host.TreeSoluzione.UpdateLayout();
        var ok = SelezionaTreeViewItem(_host.TreeSoluzione, trovato);
        SalvaEspansioneTreePersistita();
        return ok;
    }

    private FileItem? EspandiFinoAlPercorso(FileItem nodo, string pathCompleto)
    {
        if (string.Equals(nodo.FullPath, pathCompleto, StringComparison.OrdinalIgnoreCase))
            return nodo;
        if (!NodoPuoContenerePercorso(nodo, pathCompleto))
            return null;
        if ((nodo.Kind == ExplorerNodeKind.Project || nodo.Kind == ExplorerNodeKind.Folder)
            && !nodo.ChildrenLoaded)
            LoadTreeChildren(nodo);
        if (nodo.Kind == ExplorerNodeKind.Solution || nodo.Kind == ExplorerNodeKind.Project
            || nodo.Kind == ExplorerNodeKind.Folder)
            nodo.IsExpanded = true;
        foreach (var figlio in nodo.Children.ToList())
        {
            if (figlio.IsPlaceholder)
                continue;
            var hit = EspandiFinoAlPercorso(figlio, pathCompleto);
            if (hit != null)
                return hit;
        }
        return null;
    }

    private static bool NodoPuoContenerePercorso(FileItem nodo, string pathCompleto)
    {
        if (string.Equals(nodo.FullPath, pathCompleto, StringComparison.OrdinalIgnoreCase))
            return true;
        if (nodo.Kind == ExplorerNodeKind.Solution)
            return true;
        string? baseDir = null;
        if (nodo.Kind == ExplorerNodeKind.Project)
            baseDir = nodo.ProjectDirectory ?? Path.GetDirectoryName(nodo.FullPath);
        else if (nodo.Kind == ExplorerNodeKind.Folder || nodo.IsDirectory)
            baseDir = nodo.FullPath;
        if (string.IsNullOrEmpty(baseDir))
            return false;
        baseDir = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var target = Path.GetFullPath(pathCompleto);
        return target.StartsWith(baseDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
               || string.Equals(target, baseDir, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SelezionaTreeViewItem(ItemsControl parent, FileItem target)
    {
        if (parent == null || target == null)
            return false;
        parent.UpdateLayout();
        for (var i = 0; i < parent.Items.Count; i++)
        {
            if (parent.Items[i] is not FileItem item)
                continue;
            var tvi = parent.ItemContainerGenerator.ContainerFromIndex(i) as TreeViewItem;
            if (tvi == null)
            {
                parent.UpdateLayout();
                tvi = parent.ItemContainerGenerator.ContainerFromIndex(i) as TreeViewItem;
            }
            if (tvi == null)
                continue;
            if (ReferenceEquals(item, target)
                || string.Equals(item.FullPath, target.FullPath, StringComparison.OrdinalIgnoreCase))
            {
                tvi.IsSelected = true;
                tvi.BringIntoView();
                tvi.Focus();
                return true;
            }
            if (!NodoPuoContenerePercorso(item, target.FullPath))
                continue;
            if (!tvi.IsExpanded)
                tvi.IsExpanded = true;
            tvi.UpdateLayout();
            if (SelezionaTreeViewItem(tvi, target))
                return true;
        }
        return false;
    }

    public void TreeSoluzione_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (EClickSuChromeScrollTree(e.OriginalSource as DependencyObject))
        {
            _treeDragPending = false;
            return;
        }
        var item = TrovaFileItemDaDipendenza(e.OriginalSource as DependencyObject);
        if (item == null || item.IsPlaceholder)
        {
            _treeDragPending = false;
            return;
        }
        _treeDragStart = e.GetPosition(null);
        _treeDragPending = true;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        if (!ctrl && !shift)
            return;
        e.Handled = true;
        if (shift)
        {
            if (_multiAncora == null && _selezione != null && !ReferenceEquals(_selezione, item))
                _multiAncora = _selezione;
            ApplicaMultiSelezioneRange(item);
            if (_multiSelezione.Count > 1)
                _host.ImpostaStatus(_multiSelezione.Count + " elementi selezionati (Shift).");
        }
        else
            ToggleMultiSelezione(item);
        SelezionaTreeViewItemPerNodo(item);
        _selezione = item;
        SalvaSelezioneTreePersistita();
    }

    public void TreeSoluzione_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _treeDragPending = false;
    }

    public void TreeSoluzione_OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_treeDragPending || e.LeftButton != MouseButtonState.Pressed)
            return;
        if (EClickSuChromeScrollTree(e.OriginalSource as DependencyObject))
        {
            _treeDragPending = false;
            return;
        }
        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _treeDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(pos.Y - _treeDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        _treeDragPending = false;
        var item = TrovaFileItemDaDipendenza(e.OriginalSource as DependencyObject) ?? _selezione;
        if (item == null || string.IsNullOrWhiteSpace(item.FullPath) || item.IsPlaceholder)
            return;
        if (!item.IsMultiSelected)
            ImpostaMultiSelezioneSingola(item);
        var percorsi = PercorsiAllegabiliDaTree();
        if (percorsi.Count == 0)
            return;
        try
        {
            var data = new DataObject();
            data.SetData(TreePathListFormat, percorsi.ToArray());
            data.SetData(TreePathFormat, percorsi[0]);
            DragDrop.DoDragDrop(_host.TreeSoluzione, data, DragDropEffects.Copy);
        }
        catch
        {
        }
        finally
        {
            _treeDragPending = false;
        }
    }

    private void PulisciMultiSelezione()
    {
        foreach (var n in _multiSelezione)
            n.IsMultiSelected = false;
        _multiSelezione.Clear();
        _multiAncora = null;
    }

    private void ImpostaMultiSelezioneSingola(FileItem item)
    {
        if (item == null || item.IsPlaceholder)
            return;
        PulisciMultiSelezione();
        item.IsMultiSelected = true;
        _multiSelezione.Add(item);
        _multiAncora = item;
    }

    private void ToggleMultiSelezione(FileItem item)
    {
        if (item == null || item.IsPlaceholder)
            return;
        if (item.IsMultiSelected)
        {
            item.IsMultiSelected = false;
            _multiSelezione.Remove(item);
            if (ReferenceEquals(_multiAncora, item))
                _multiAncora = _multiSelezione.Count > 0 ? _multiSelezione[_multiSelezione.Count - 1] : null;
            return;
        }
        item.IsMultiSelected = true;
        _multiSelezione.Add(item);
        _multiAncora = item;
    }

    private void ApplicaMultiSelezioneRange(FileItem target)
    {
        if (target == null || target.IsPlaceholder)
            return;
        var ancora = _multiAncora ?? _selezione ?? target;
        var visibili = EnumeraNodiTreeVisibili().ToList();
        var iAncora = visibili.IndexOf(ancora);
        var iTarget = visibili.IndexOf(target);
        if (iAncora < 0 || iTarget < 0)
        {
            ImpostaMultiSelezioneSingola(target);
            return;
        }
        var from = Math.Min(iAncora, iTarget);
        var to = Math.Max(iAncora, iTarget);
        PulisciMultiSelezione();
        _multiAncora = ancora;
        for (var i = from; i <= to; i++)
        {
            var n = visibili[i];
            if (n.IsPlaceholder)
                continue;
            n.IsMultiSelected = true;
            _multiSelezione.Add(n);
        }
    }

    private IEnumerable<FileItem> EnumeraNodiTreeVisibili()
    {
        foreach (var root in _treeRoots)
        {
            foreach (var n in EnumeraNodiTreeVisibiliRicorsivo(root))
                yield return n;
        }
    }

    private static IEnumerable<FileItem> EnumeraNodiTreeVisibiliRicorsivo(FileItem node)
    {
        if (node == null)
            yield break;
        yield return node;
        if (!node.IsExpanded)
            yield break;
        foreach (var child in node.Children)
        {
            foreach (var n in EnumeraNodiTreeVisibiliRicorsivo(child))
                yield return n;
        }
    }

    private List<string> PercorsiAllegabiliDaTree()
    {
        var list = new List<string>();
        IEnumerable<FileItem> source = _multiSelezione.Count > 0
            ? _multiSelezione
            : (_selezione != null ? new[] { _selezione } : Array.Empty<FileItem>());
        foreach (var n in source)
        {
            if (n == null || n.IsPlaceholder || string.IsNullOrWhiteSpace(n.FullPath))
                continue;
            if (!File.Exists(n.FullPath) && !Directory.Exists(n.FullPath))
                continue;
            list.Add(n.FullPath);
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void AllegaSelezioneTreeAllaDomanda()
    {
        var paths = PercorsiAllegabiliDaTree();
        if (paths.Count == 0)
        {
            _host.ImpostaStatus("Nessun elemento da allegare alla domanda.");
            return;
        }
        var ok = _host.AggiungiFileDiContesto(paths, eAllegato: false);
        if (ok == 1)
            _host.ImpostaStatus("Allegato alla domanda: " + EtichettaModuloContesto(paths[0]));
        else if (ok == 0)
            _host.ImpostaStatus("Già allegato alla domanda.");
        else
            _host.ImpostaStatus(ok + " allegati aggiunti alla domanda.");
        AggiungiLogServizio("Tree → allegati domanda: " + ok);
    }

    private void SelezionaTreeViewItemPerNodo(FileItem item)
    {
        if (item == null)
            return;
        var tvi = TrovaTreeViewItemVisibile(_host.TreeSoluzione, item);
        if (tvi != null)
            tvi.IsSelected = true;
    }

    private static TreeViewItem? TrovaTreeViewItemVisibile(ItemsControl parent, FileItem target)
    {
        if (parent == null || target == null)
            return null;
        for (var i = 0; i < parent.Items.Count; i++)
        {
            if (parent.ItemContainerGenerator.ContainerFromIndex(i) is not TreeViewItem tvi)
                continue;
            if (ReferenceEquals(tvi.DataContext, target) || ReferenceEquals(parent.Items[i], target))
                return tvi;
            if (!tvi.IsExpanded)
                continue;
            var nested = TrovaTreeViewItemVisibile(tvi, target);
            if (nested != null)
                return nested;
        }
        return null;
    }

    private static FileItem? TrovaFileItemDaDipendenza(DependencyObject? start)
    {
        var current = start;
        while (current != null)
        {
            if (current is System.Windows.Controls.Primitives.ScrollBar)
                return null;
            if (current is FrameworkElement fe && fe.DataContext is FileItem fi)
                return fi;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private static bool EClickSuChromeScrollTree(DependencyObject? start)
    {
        var current = start;
        var vistoItem = false;
        while (current != null)
        {
            if (current is System.Windows.Controls.Primitives.ScrollBar)
                return true;
            if (current is TreeViewItem)
                vistoItem = true;
            if (current is TreeView)
                return !vistoItem;
            current = VisualTreeHelper.GetParent(current);
        }
        return true;
    }

    private async Task ApriEsplicitoInVisualStudioAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            _host.ImpostaStatus("Percorso non valido.", busy: false);
            return;
        }
        try
        {
            await IdeAmbienteHelper.ApriInVisualStudioAsync(path).ConfigureAwait(true);
            _host.ImpostaStatus("Apertura in Visual Studio: " + path, busy: false);
        }
        catch (Exception ex)
        {
            _host.ImpostaStatus("Impossibile aprire in Visual Studio: " + ex.Message, busy: false);
        }
    }

    private async void ApriHitInVisualStudio(string path, int riga)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;
        try
        {
            await IdeAmbienteHelper.ApriInVisualStudioAsync(
                path,
                "/edit",
                path,
                "/command",
                "Edit.GoTo " + Math.Max(1, riga)).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _host.ImpostaStatus("Impossibile aprire in Visual Studio: " + ex.Message, busy: false);
        }
    }

    private static string EtichettaModuloContesto(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";
        string full;
        try { full = Path.GetFullPath(path); }
        catch { full = path; }
        if (Directory.Exists(full))
        {
            var name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return name + " (cartella)";
        }
        return Path.GetFileName(full);
    }

    private void AggiungiLogServizio(string? evento, bool aggiornaBarraChat = false)
    {
        _host.AggiungiLogServizio(evento, aggiornaBarraChat);
    }
}
