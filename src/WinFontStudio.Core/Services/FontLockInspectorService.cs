using System.Runtime.InteropServices;

namespace WinFontStudio.Core.Services;

public sealed record LockingProcessInfo(int ProcessId, string ApplicationName, string ServiceShortName, string AppType);

/// <summary>
/// Uses Windows Restart Manager (rstrtmgr.dll) to detect which live Windows 11 processes
/// (such as fontdrvhost, explorer, StartMenuExperienceHost, dwm) currently lock target font files.
/// </summary>
public sealed class FontLockInspectorService
{
    public List<LockingProcessInfo> InspectLocks(IEnumerable<string> filePaths)
    {
        var results = new List<LockingProcessInfo>();
        if (!OperatingSystem.IsWindows()) return results;

        var existing = filePaths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (existing.Length == 0) return results;

        var sessionKey = new System.Text.StringBuilder(33);
        int res = RmStartSession(out uint handle, 0, sessionKey);
        if (res != 0) throw new System.ComponentModel.Win32Exception(res);

        try
        {
            res = RmRegisterResources(handle, (uint)existing.Length, existing, 0, null, 0, null);
            if (res != 0) throw new System.ComponentModel.Win32Exception(res);

            uint pnProcInfoNeeded = 0;
            uint pnProcInfo = 0;
            uint lpdwRebootReasons = 0;

            res = RmGetList(handle, out pnProcInfoNeeded, ref pnProcInfo, null, ref lpdwRebootReasons);
            for (int attempt = 0; attempt < 4 && res == 234 && pnProcInfoNeeded > 0; attempt++)
            {
                var processInfo = new RM_PROCESS_INFO[pnProcInfoNeeded];
                pnProcInfo = pnProcInfoNeeded;
                res = RmGetList(handle, out pnProcInfoNeeded, ref pnProcInfo, processInfo, ref lpdwRebootReasons);
                if (res == 0)
                {
                    for (int i = 0; i < pnProcInfo; i++)
                    {
                        var p = processInfo[i];
                        results.Add(new LockingProcessInfo(
                            ProcessId: p.Process.dwProcessId,
                            ApplicationName: p.strAppName,
                            ServiceShortName: p.strServiceShortName,
                            AppType: p.ApplicationType.ToString()));
                    }
                }
            }
            if (res != 0) throw new System.ComponentModel.Win32Exception(res);
        }
        finally
        {
            RmEndSession(handle);
        }

        return results.OrderBy(r => r.ApplicationName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    private enum RM_APP_TYPE
    {
        RmUnknownApp = 0,
        RmMainWindow = 1,
        RmOtherWindow = 2,
        RmService = 3,
        RmExplorer = 4,
        RmConsole = 5,
        RmCritical = 1000
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;
        public RM_APP_TYPE ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, [Out] System.Text.StringBuilder strSessionKey);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        uint pSessionHandle,
        uint nFiles,
        string[] rgsFilenames,
        uint nApplications,
        RM_UNIQUE_PROCESS[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        uint dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
        ref uint lpdwRebootReasons);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);
}
