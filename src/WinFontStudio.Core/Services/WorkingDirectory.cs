namespace WinFontStudio.Core.Services;

/// <summary>Owns a newly allocated directory until published or retained for a boot move.</summary>
internal sealed class WorkingDirectory : IDisposable
{
    internal string DirectoryPath { get; }
    private bool retained;

    internal WorkingDirectory(string parent)
    {
        DirectoryPath = Path.Combine(parent, $".wfs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(DirectoryPath);
    }

    public void Retain() => retained = true;

    internal void Publish(string destination)
    {
        if (!Directory.Exists(destination))
        {
            Directory.Move(DirectoryPath, destination);
            retained = true;
            return;
        }

        // Callers may supply an existing empty export directory. Never replace their files.
        if (Directory.EnumerateFileSystemEntries(destination).Any())
            throw new IOException("导出目录已有内容，请选择空目录。");
        var published = new List<string>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(DirectoryPath).OrderBy(p => p.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)))
            {
                string path = Path.Combine(destination, Path.GetFileName(file));
                File.Move(file, path);
                published.Add(path);
            }
        }
        catch
        {
            foreach (string path in published) File.Delete(path);
            throw;
        }
    }

    public void Dispose()
    {
        if (retained) return;
        try { Directory.Delete(DirectoryPath, recursive: true); }
        catch (IOException) { /* 未发布的暂存目录不会被当作有效备份。 */ }
        catch (UnauthorizedAccessException) { /* 保留原始错误。 */ }
    }
}
