using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.VisualBasic;
using VbFileIo = Microsoft.VisualBasic.FileIO;

namespace CodeMasterAI.Helper;

/// <summary>Operazioni file stile Esplora risorse (cestino, Explorer, proprietà).</summary>
public static class TreeShellHelper
{
    public static void CopiaPercorso(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        Clipboard.SetText(path);
    }

    public static void CopiaNome(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        Clipboard.SetText(Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
    }

    public static bool ApriInExplorer(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "/select,\"" + path + "\"",
                    UseShellExecute = true
                });
                return true;
            }
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
                return true;
            }
        }
        catch
        {
            // fallito
        }
        return false;
    }

    public static bool EliminaNelCestino(Window owner, string path, bool saltaConfermaSiNo = false)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        var isDir = Directory.Exists(path);
        var isFile = File.Exists(path);
        if (!isDir && !isFile)
        {
            MessageBox.Show(owner, "Percorso non trovato:\n" + path, "Elimina",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!saltaConfermaSiNo)
        {
            var nome = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var msg = isDir
                ? "Spostare la cartella «" + nome + "» nel Cestino?"
                : "Spostare il file «" + nome + "» nel Cestino?";
            if (MessageBox.Show(owner, msg, "Elimina", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
                return false;
        }
        try
        {
            if (isFile)
            {
                VbFileIo.FileSystem.DeleteFile(path, VbFileIo.UIOption.OnlyErrorDialogs,
                    VbFileIo.RecycleOption.SendToRecycleBin);
                return true;
            }
            VbFileIo.FileSystem.DeleteDirectory(path, VbFileIo.UIOption.OnlyErrorDialogs,
                VbFileIo.RecycleOption.SendToRecycleBin);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, ex.Message, "Elimina", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    public static string? Rinomina(Window owner, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        var isDir = Directory.Exists(path);
        var isFile = File.Exists(path);
        if (!isDir && !isFile)
        {
            MessageBox.Show(owner, "Percorso non trovato:\n" + path, "Rinomina",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        var vecchio = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var nuovo = Interaction.InputBox("Nuovo nome:", "Rinomina", vecchio);
        if (string.IsNullOrWhiteSpace(nuovo) || string.Equals(nuovo, vecchio, StringComparison.Ordinal))
            return null;
        if (nuovo.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            MessageBox.Show(owner, "Nome non valido.", "Rinomina",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        var parent = isDir ? Directory.GetParent(path)?.FullName : Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(parent))
            return null;
        var destinazione = Path.Combine(parent!, nuovo.Trim());
        try
        {
            if (isFile)
                File.Move(path, destinazione);
            else
                Directory.Move(path, destinazione);
            return destinazione;
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, ex.Message, "Rinomina", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    public static bool MostraProprieta(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
            return false;
        var info = new ShellExecuteInfo
        {
            cbSize = Marshal.SizeOf(typeof(ShellExecuteInfo)),
            lpVerb = "properties",
            lpFile = path,
            lpParameters = "",
            lpDirectory = "",
            lpClass = "",
            nShow = 5,
            fMask = 0x0000000C // SEE_MASK_INVOKEIDLIST | SEE_MASK_NOCLOSEPROCESS
        };
        return ShellExecuteEx(ref info);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo lpExecInfo);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        [MarshalAs(UnmanagedType.LPTStr)] public string lpVerb;
        [MarshalAs(UnmanagedType.LPTStr)] public string lpFile;
        [MarshalAs(UnmanagedType.LPTStr)] public string lpParameters;
        [MarshalAs(UnmanagedType.LPTStr)] public string lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        [MarshalAs(UnmanagedType.LPTStr)] public string lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr hProcess;
    }
}
