using System.Diagnostics;
using System.Text;

namespace WinFontStudio.Core.OpenType;

public sealed record FontToolsProbeResult(bool IsAvailable, string? PythonExecutable, string? VersionText);

/// <summary>
/// Optional bridge to local Python + fontTools.varLib.instancer for mathematically exact
/// static weight instancing from Variable Fonts (e.g. OPPO Sans 4.0 wght 100..700).
/// When unavailable, WinFontStudio falls back cleanly to pure-C# OpenType rewriting.
/// </summary>
public sealed class FontToolsBridge
{
    private static async Task<string> RunAsync(Process proc, CancellationToken ct)
    {
        var stdout = proc.StandardOutput.ReadToEndAsync();
        var stderr = proc.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try { await proc.WaitForExitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* 进程已退出。 */ }
            await proc.WaitForExitAsync().ConfigureAwait(false);
            throw;
        }
        await stderr.ConfigureAwait(false);
        return (await stdout.ConfigureAwait(false)).Trim();
    }

    public async Task<FontToolsProbeResult> ProbeAsync(CancellationToken ct = default)
    {
        string[] candidates = OperatingSystem.IsWindows()
            ? new[] { "python", "py", "python3" }
            : new[] { "python3", "python" };

        foreach (string exe in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "-c \"import fontTools; print(fontTools.__version__)\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) continue;

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                string stdout = await RunAsync(proc, timeout.Token);
                if (proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
                {
                    return new FontToolsProbeResult(true, exe, stdout);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // try next candidate
            }
        }

        return new FontToolsProbeResult(false, null, null);
    }

    public async Task<string?> TryInstantiateStaticWeightAsync(
        string pythonExe,
        string variableFontPath,
        int weight,
        string outputTtfPath,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputTtfPath))!);

        const string pyCode = """
            import sys
            from fontTools.ttLib import TTFont
            from fontTools.varLib.instancer import instantiateVariableFont
            src, dst, w = sys.argv[1], sys.argv[2], float(sys.argv[3])
            f = TTFont(src)
            if 'fvar' in f:
                axes = {a.axisTag: (a.minValue, a.maxValue) for a in f['fvar'].axes}
                if 'wght' in axes:
                    lo, hi = axes['wght']
                    clamped = max(lo, min(hi, w))
                    s = instantiateVariableFont(f, {'wght': clamped}, inplace=False, updateFontNames=False)
                    s.save(dst)
                    sys.exit(0)
            f.save(dst)
            """;

        string tempScript = Path.Combine(Path.GetTempPath(), $"wfs_inst_{Guid.NewGuid():N}.py");
        await File.WriteAllTextAsync(tempScript, pyCode, Encoding.UTF8, ct);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(tempScript);
            psi.ArgumentList.Add(variableFontPath);
            psi.ArgumentList.Add(outputTtfPath);
            psi.ArgumentList.Add(weight.ToString());

            using var proc = Process.Start(psi);
            if (proc == null) return null;

            await RunAsync(proc, ct);
            return proc.ExitCode == 0 && File.Exists(outputTtfPath) ? outputTtfPath : null;
        }
        finally
        {
            try { File.Delete(tempScript); } catch { /* ignore */ }
        }
    }
}
