using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Velora.Services;

public sealed record DesktopEntry(
    string FullPath,
    string Name,
    string DisplayName,
    string Extension,
    bool IsDirectory,
    string CategoryKey,
    string CategoryLabel,
    int CategoryOrder);

public static class ShellIconService
{
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const int SHIL_EXTRALARGE = 2; // 48x48
    private const uint ILD_TRANSPARENT = 0x00000001;

    private static readonly Guid IID_IImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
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

    [ComImport]
    [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList
    {
        int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
        int ReplaceIcon(int i, IntPtr hicon, ref int pi);
        int SetOverlayImage(int iImage, int iOverlay);
        int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
        int Draw(IntPtr pimldp);
        int Remove(int i);
        int GetIcon(int i, uint flags, out IntPtr picon);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", EntryPoint = "#727")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList ppv);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static void ClearCache() => Cache.Clear();

    public static ImageSource? GetIcon(string path)
    {
        return Cache.GetOrAdd(path, ExtractIconInternal);
    }

    private static ImageSource? ExtractIconInternal(string path)
    {
        IntPtr hIcon = IntPtr.Zero;
        try
        {
            var shfi = new SHFILEINFO();
            // Try 48x48 Extra Large shell icon first
            IntPtr res = SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_SYSICONINDEX);
            if (res != IntPtr.Zero)
            {
                Guid iid = IID_IImageList;
                if (SHGetImageList(SHIL_EXTRALARGE, ref iid, out var imgList) == 0 && imgList != null)
                {
                    if (imgList.GetIcon(shfi.iIcon, ILD_TRANSPARENT, out IntPtr xlIcon) == 0 && xlIcon != IntPtr.Zero)
                        hIcon = xlIcon;
                }
            }

            // Fallback to standard 32x32 SHGFI_LARGEICON
            if (hIcon == IntPtr.Zero)
            {
                SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_LARGEICON);
                hIcon = shfi.hIcon;
            }

            // Fallback to System.Drawing.Icon.ExtractAssociatedIcon (thread-safe on MTA threads)
            if (hIcon == IntPtr.Zero && File.Exists(path))
            {
                using var assoc = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (assoc != null)
                {
                    var srcAssoc = Imaging.CreateBitmapSourceFromHIcon(assoc.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    srcAssoc.Freeze();
                    return srcAssoc;
                }
            }

            if (hIcon == IntPtr.Zero) return null;

            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
        }
    }

    public static List<DesktopEntry> ScanDirectory(string primaryDir, bool includePublicDesktop)
    {
        var paths = new List<string>();
        void Collect(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    string name = Path.GetFileName(entry);
                    if (string.IsNullOrEmpty(name)) continue;
                    if (name.StartsWith('.')) continue;
                    if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        var attr = File.GetAttributes(entry);
                        if ((attr & FileAttributes.Hidden) != 0 || (attr & FileAttributes.System) != 0)
                            continue;
                    }
                    catch { }
                    paths.Add(entry);
                }
            }
            catch { }
        }

        Collect(primaryDir);

        string userDesk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string pubDesk = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        if (includePublicDesktop &&
            string.Equals(Path.GetFullPath(primaryDir).TrimEnd('\\'), Path.GetFullPath(userDesk).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(userDesk, pubDesk, StringComparison.OrdinalIgnoreCase))
        {
            Collect(pubDesk);
        }

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<DesktopEntry>();
        foreach (var p in paths)
        {
            string name = Path.GetFileName(p);
            if (!seenNames.Add(name)) continue;

            bool isDir = Directory.Exists(p);
            string ext = isDir ? "folder" : Path.GetExtension(p).ToLowerInvariant();
            string display = isDir
                ? name
                : (ext is ".lnk" or ".url" ? Path.GetFileNameWithoutExtension(p) : Path.GetFileNameWithoutExtension(p));
            if (string.IsNullOrWhiteSpace(display)) display = name;

            var (catKey, catLabel, order) = Classify(isDir, ext);
            result.Add(new DesktopEntry(p, name, display, isDir ? "pasta" : (string.IsNullOrEmpty(ext) ? "arquivo" : ext), isDir, catKey, catLabel, order));
        }

        return result
            .OrderBy(e => e.CategoryOrder)
            .ThenBy(e => e.Extension, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static (string Key, string Label, int Order) Classify(bool isDir, string ext)
    {
        if (isDir) return ("folders", "Pastas", 1);
        return ext switch
        {
            ".exe" or ".lnk" or ".url" or ".msi" or ".bat" or ".cmd" or ".appref-ms" => ("apps", "Apps (.exe)", 0),
            ".pdf" => ("pdf", "PDF (.pdf)", 2),
            ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".md" or ".csv" or ".rtf" or ".odt" => ("docs", "Docs", 3),
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".svg" or ".bmp" or ".ico" or ".psd" => ("images", "Imagens", 4),
            ".mp3" or ".wav" or ".flac" or ".m4a" or ".ogg" or ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" => ("media", "Mídia", 5),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".iso" => ("archives", "Compactados", 6),
            ".cs" or ".py" or ".js" or ".ts" or ".tsx" or ".jsx" or ".html" or ".css" or ".json" or ".xml" or ".sql" or ".ps1" or ".cpp" or ".c" or ".java" or ".go" or ".rs" => ("code", "Código", 7),
            _ => ("other", "Outros", 8)
        };
    }
}
