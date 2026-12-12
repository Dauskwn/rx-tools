using System;
using System.IO;
using System.Text;

internal sealed class AppPaths
{
    public readonly string Root, Settings, Favorites, Custom, Images, ImageCache;

    public AppPaths(string dataDir)
    {
        Root = dataDir ?? "";
        Settings = Path.Combine(Root, "settings.ini");
        Favorites = Path.Combine(Root, "servers.txt");
        Custom = Path.Combine(Root, "custom.txt");
        Images = Path.Combine(Root, "custom-images");
        ImageCache = Path.Combine(Images, "cache");
    }

    public string GetRemoteCachePath(string url)
    {
        return Path.Combine(ImageCache, HashUrlKey16(url) + ".img");
    }

    public string ResolveLocalImagePath(string storedPath)
    {
        return ResolveLocalImagePathUnder(Root, storedPath);
    }

    public static bool CanWriteDir(string dir)
    {
        try
        {
            string probe = Path.Combine(dir, ".wtest_" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    public static string ResolveDataDirectory(string exeDir)
    {
        if (CanWriteDir(exeDir)) return exeDir;
        string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RXToolbox");
        try { Directory.CreateDirectory(fallback); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return fallback;
    }

    public static string ResolveLocalImagePathUnder(string baseDir, string storedPath)
    {
        if (string.IsNullOrEmpty(baseDir)) return "";
        string p = (storedPath ?? "").Trim();
        if (p.Length == 0) return "";
        if (p.StartsWith("\\\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal))
            return "";
        try
        {
            string imgRoot = Path.GetFullPath(Path.Combine(baseDir, "custom-images"));
            if (!imgRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                imgRoot += Path.DirectorySeparatorChar;
            string candidate = Path.IsPathRooted(p)
                ? Path.GetFullPath(p)
                : Path.GetFullPath(Path.Combine(baseDir, p));
            if (!candidate.StartsWith(imgRoot, StringComparison.OrdinalIgnoreCase))
                return "";
            return candidate;
        }
        catch { return ""; }
    }

    static string HashUrlKey16(string url)
    {
        byte[] data = Encoding.UTF8.GetBytes((url ?? "").Trim());
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] h = sha.ComputeHash(data);
            var sb = new StringBuilder(16);
            for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
