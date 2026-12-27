using System.Runtime.ExceptionServices;
using WinFontStudio.Core.Catalog;
using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.Services;

internal static class FontFiles
{
    internal static int WorkerLimit => Math.Min(Environment.ProcessorCount, 8);

    // Restrict concurrent disk access and join every worker before a staging directory can be removed.
    internal static void Process(int count, CancellationToken ct, Action<int> work)
    {
        ct.ThrowIfCancellationRequested();
        if (count == 0) return;
        if (count == 1)
        {
            work(0);
            return;
        }
        try
        {
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = WorkerLimit, CancellationToken = ct }, work);
        }
        catch (AggregateException errors)
        {
            // Preserve the original file error for callers and the user-facing status message.
            ExceptionDispatchInfo.Throw(errors.InnerExceptions[0]);
        }
    }

    private static readonly Dictionary<string, FontTargetEntry> Catalog = SystemFontCatalog.CreateDefaultCatalog()
        .ToDictionary(t => t.FileName, StringComparer.OrdinalIgnoreCase);

    internal static IReadOnlySet<string> NativeItalics { get; } = Catalog.Values
        .Where(entry => entry.Category == TargetCategory.ItalicCleanup)
        .Select(entry => entry.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static IReadOnlySet<string> SegoeUiItalics { get; } = NativeItalics
        .Where(name => Catalog[name].RegistryValueName?.StartsWith("Segoe UI ", StringComparison.Ordinal) == true)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static string RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 ||
            name.Any(char.IsControl) || Path.GetExtension(name).ToLowerInvariant() is not (".ttf" or ".ttc" or ".otf") ||
            Catalog.TryGetValue(name, out var entry) && entry.IsProtected)
            throw new InvalidDataException($"字体文件名无效或受保护：{name}");
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem.Length == 0 || name.Length > 255 || stem is "CON" or "PRN" or "AUX" or "NUL" ||
            stem.Length == 4 && stem[3] is >= '1' and <= '9' && stem[..3] is "COM" or "LPT")
            throw new InvalidDataException($"Windows 不支持这个字体文件名：{name}");
        return name;
    }

    internal static string PrimaryName(SourceFontInfo source)
    {
        string name = FontPackageGenerator.MakeSafeFontFileName(source.FamilyName, Path.GetExtension(source.FilePath));
        return RequireName(Catalog.ContainsKey(name) ? $"WFS-{name}" : name);
    }

    internal static FileStream LockOperation(string root)
    {
        if (OperatingSystem.IsWindows() && !string.Equals(Path.GetPathRoot(Path.GetFullPath(root)),
                Path.GetPathRoot(AclAndCacheService.WindowsFontsDir), StringComparison.OrdinalIgnoreCase))
            throw new IOException("启动时移动字体要求工作目录和 Windows 字体目录位于同一驱动器。");
        Directory.CreateDirectory(root);
        try
        {
            return File.Open(Path.Combine(root, ".operation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            throw new IOException("无法锁定字体工作目录，请检查是否有其他备份、替换或还原正在执行。", ex);
        }
    }
}
