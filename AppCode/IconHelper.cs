using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodeMasterAI.AppCode;

public static class IconHelper
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static ImageSource? _appIconCache;
    private static bool _appIconRisolta;
    private static IntPtr _hIconBig = IntPtr.Zero;
    private static IntPtr _hIconSmall = IntPtr.Zero;
    private static bool _iconeNativeCaricate;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_SMALLICON = 0x000000001;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeNormal = 0x80;
    private const int WM_SETICON = 0x0080;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;

    /// <summary>
    /// Icona app: pack .ico → pack .png → HICON dall’exe. Non restituisce null se l’exe ha ApplicationIcon.
    /// </summary>
    public static ImageSource? GetAppWindowIcon()
    {
        if (_appIconRisolta)
            return _appIconCache;

        _appIconRisolta = true;
        _appIconCache = ProvaPackIcona("pack://application:,,,/Assets/codemaster.ico", preferWidth: 32)
                        ?? ProvaPackIcona("pack://application:,,,/Assets/codemaster-app-icon.png", preferWidth: 32)
                        ?? ProvaIconaDaExe(preferWidth: 32);
        return _appIconCache;
    }

    /// <summary>
    /// Imposta Icon solo se disponibile (non azzera quella XAML) e forza l’icona nativa in taskbar.
    /// </summary>
    public static void AssicuraIconaFinestra(Window window)
    {
        if (window == null)
            return;

        var src = GetAppWindowIcon();
        if (src != null)
            window.Icon = src;

        void Applica() => ApplicaIconaNativaTaskbar(window);
        if (PresentationSource.FromVisual(window) != null)
            Applica();
        else
            window.SourceInitialized += (_, __) => Applica();
    }

    private static ImageSource? ProvaPackIcona(string packUri, int preferWidth)
    {
        try
        {
            var uri = new Uri(packUri, UriKind.Absolute);
            var decoder = BitmapDecoder.Create(uri, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames
                .OrderBy(f => Math.Abs(f.PixelWidth - preferWidth))
                .FirstOrDefault()
                ?? decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
            frame?.Freeze();
            return frame;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? ProvaIconaDaExe(int preferWidth)
    {
        try
        {
            AssicuraIconeNative();
            var h = _hIconBig != IntPtr.Zero ? _hIconBig : _hIconSmall;
            if (h == IntPtr.Zero)
                return null;

            var bmp = Imaging.CreateBitmapSourceFromHIcon(
                h,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(preferWidth, preferWidth));
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Con WindowStyle.None (ThemedWindow) WPF non sempre propaga Icon alla taskbar:
    /// forza WM_SETICON sull'HWND (icone dall'exe / ApplicationIcon).
    /// </summary>
    public static void ApplicaIconaNativaTaskbar(Window window)
    {
        if (window == null)
            return;
        try
        {
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            if (hwnd == IntPtr.Zero)
                return;
            AssicuraIconeNative();
            if (_hIconBig != IntPtr.Zero)
                SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_BIG, _hIconBig);
            if (_hIconSmall != IntPtr.Zero)
                SendMessage(hwnd, WM_SETICON, (IntPtr)ICON_SMALL, _hIconSmall);
        }
        catch
        {
            /* best effort */
        }
    }

    private static void AssicuraIconeNative()
    {
        if (_iconeNativeCaricate)
            return;
        _iconeNativeCaricate = true;
        var exe = "";
        try { exe = Process.GetCurrentProcess().MainModule?.FileName ?? ""; }
        catch { /* ignore */ }
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            exe = Assembly.GetExecutingAssembly().Location;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            return;
        IntPtr large;
        IntPtr small;
        if (ExtractIconEx(exe, 0, out large, out small, 1) == 0)
            return;
        _hIconBig = large;
        _hIconSmall = small;
    }

    /// <summary>Icona shell di Windows (Explorer) per file/cartella.</summary>
    public static ImageSource? GetSystemIcon(string path, bool isDirectory)
    {
        var ext = isDirectory ? "dir" : (Path.GetExtension(path) ?? ".file");
        var exists = isDirectory ? Directory.Exists(path) : File.Exists(path);
        var cacheKey = exists ? ("real:" + ext) : ("attr:" + ext);
        if (Cache.TryGetValue(cacheKey, out var cached))
            return cached;

        try
        {
            var shinfo = new SHFILEINFO();
            uint flags = SHGFI_ICON | SHGFI_SMALLICON;
            uint attrs = isDirectory ? FileAttributeDirectory : FileAttributeNormal;
            string probe;
            if (exists)
            {
                probe = path;
            }
            else
            {
                flags |= SHGFI_USEFILEATTRIBUTES;
                probe = isDirectory ? "folder" : ("file" + ext);
            }

            SHGetFileInfo(probe, attrs, ref shinfo, (uint)Marshal.SizeOf(shinfo), flags);
            if (shinfo.hIcon == IntPtr.Zero)
            {
                Cache[cacheKey] = null;
                return null;
            }

            BitmapSource bitmapSource = Imaging.CreateBitmapSourceFromHIcon(
                shinfo.hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bitmapSource.Freeze();
            DestroyIcon(shinfo.hIcon);
            Cache[cacheKey] = bitmapSource;
            return bitmapSource;
        }
        catch
        {
            Cache[cacheKey] = null;
            return null;
        }
    }

    /// <summary>
    /// Icona nodo progetto in Explorer: dedicata (cartella + badge).
    /// Non usare l’icona shell del .vbproj/.csproj: spesso è un foglio bianco vuoto.
    /// </summary>
    public static ImageSource GetProjectIcon(string? projectPath = null, string? projectDirectory = null)
        => AssicuraIconaProgettoDisegnata();

    static ImageSource? _iconaProgettoDisegnata;

    /// <summary>Icona 16×16 stile progetto (cartella + badge), indipendente dalla shell.</summary>
    static ImageSource AssicuraIconaProgettoDisegnata()
    {
        if (_iconaProgettoDisegnata != null)
            return _iconaProgettoDisegnata;

        // Cartella giallo chiaro + rettangolo progetto blu (leggibile su tema chiaro/scuro).
        var cartella = new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0xF5, 0xC0, 0x42)),
            new Pen(new SolidColorBrush(Color.FromRgb(0xC4, 0x8A, 0x1A)), 0.7),
            Geometry.Parse("M1,4 L5,4 L6.5,2.5 L15,2.5 L15,14 L1,14 Z"));
        var badge = new GeometryDrawing(
            new SolidColorBrush(Color.FromRgb(0x4A, 0x7A, 0xD0)),
            new Pen(new SolidColorBrush(Color.FromRgb(0x2E, 0x55, 0xA0)), 0.6),
            new RectangleGeometry(new Rect(6.5, 6, 7, 6.5), 0.8, 0.8));
        var gruppo = new DrawingGroup();
        gruppo.Children.Add(cartella);
        gruppo.Children.Add(badge);
        var img = new DrawingImage(gruppo);
        img.Freeze();
        _iconaProgettoDisegnata = img;
        return img;
    }
}
