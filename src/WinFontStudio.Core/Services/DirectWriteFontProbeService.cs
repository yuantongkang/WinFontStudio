using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace WinFontStudio.Core.Services;

public sealed record DirectWriteProbeEntry(
    string RequestedFamily,
    bool Found,
    string ResolvedFileName,
    string ResolvedFullPath,
    uint FaceIndex,
    int Weight,
    string StatusText);

/// <summary>
/// Native Windows 11 DirectWrite (dwrite.dll) COM interop font resolver.
/// Queries the live system font collection directly without spawning PowerShell or WPF,
/// verifying which exact .ttf/.ttc file and face index Windows 11 renders for each system family.
/// </summary>
public sealed class DirectWriteFontProbeService
{
    public static readonly string[] DefaultAuditFamilies =
    {
        "Segoe UI Variable Text",
        "Segoe UI Variable Display",
        "Segoe UI Variable Small",
        "Segoe UI",
        "Microsoft YaHei UI",
        "Microsoft YaHei",
        "SimSun",
        "NSimSun",
        "SimHei",
        "DengXian",
        "Tahoma",
        "Microsoft Sans Serif",
        "Consolas",
        "OPPO Sans 4.0",
        "HarmonyOS Sans SC",
        "MiSans"
    };

    public List<DirectWriteProbeEntry> ProbeFamilies(IEnumerable<string>? familyNames = null)
    {
        var targets = (familyNames ?? DefaultAuditFamilies).ToList();
        var results = new List<DirectWriteProbeEntry>(targets.Count);

        if (!OperatingSystem.IsWindows())
        {
            foreach (string f in targets)
            {
                results.Add(new DirectWriteProbeEntry(f, false, "-", "-", 0, 0, "仅在 Windows 11 上可用"));
            }
            return results;
        }

        Guid factoryGuid = typeof(IDWriteFactory).GUID;
        int hr = DWriteCreateFactory(0 /* DWRITE_FACTORY_TYPE_SHARED */, ref factoryGuid, out var factory);
        if (hr != 0 || factory == null)
        {
            foreach (string f in targets)
            {
                results.Add(new DirectWriteProbeEntry(f, false, "-", "-", 0, 0, $"DWriteCreateFactory 失败 (0x{hr:X8})"));
            }
            return results;
        }

        try
        {
            hr = factory.GetSystemFontCollection(out var collection, checkForUpdates: true);
            if (hr != 0 || collection == null)
            {
                foreach (string f in targets)
                {
                    results.Add(new DirectWriteProbeEntry(f, false, "-", "-", 0, 0, $"GetSystemFontCollection 失败 (0x{hr:X8})"));
                }
                return results;
            }

            try
            {
                foreach (string familyName in targets)
                {
                    results.Add(ProbeSingleFamily(collection, familyName));
                }
            }
            finally
            {
                Marshal.ReleaseComObject(collection);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }

        return results;
    }

    [SupportedOSPlatform("windows")]
    private static DirectWriteProbeEntry ProbeSingleFamily(IDWriteFontCollection collection, string familyName)
    {
        try
        {
            int hr = collection.FindFamilyName(familyName, out uint index, out bool exists);
            if (hr != 0 || !exists)
            {
                return new DirectWriteProbeEntry(familyName, false, "-", "-", 0, 0, "系统未注册此字体族");
            }

            hr = collection.GetFontFamily(index, out var family);
            if (hr != 0 || family == null)
            {
                return new DirectWriteProbeEntry(familyName, false, "-", "-", 0, 0, $"GetFontFamily 失败 (0x{hr:X8})");
            }

            try
            {
                hr = family.GetFirstMatchingFont(400, 5, 0, out var font);
                if (hr != 0 || font == null)
                {
                    return new DirectWriteProbeEntry(familyName, false, "-", "-", 0, 0, "未找到匹配字形");
                }

                try
                {
                    int weight = font.GetWeight();
                    hr = font.CreateFontFace(out var face);
                    if (hr != 0 || face == null)
                    {
                        return new DirectWriteProbeEntry(familyName, true, "(无法解析文件)", "-", 0, weight, "已注册但无法创建 FontFace");
                    }

                    try
                    {
                        uint faceIndex = face.GetIndex();
                        uint fileCount = 0;
                        face.GetFiles(ref fileCount, null);
                        if (fileCount == 0)
                        {
                            return new DirectWriteProbeEntry(familyName, true, "(无文件)", "-", faceIndex, weight, "无关联字体文件");
                        }

                        var filePtrs = new IntPtr[fileCount];
                        hr = face.GetFiles(ref fileCount, filePtrs);
                        if (hr != 0 || filePtrs[0] == IntPtr.Zero)
                        {
                            return new DirectWriteProbeEntry(familyName, true, "(获取文件失败)", "-", faceIndex, weight, $"GetFiles 0x{hr:X8}");
                        }

                        try
                        {
                            var fontFile = (IDWriteFontFile)Marshal.GetObjectForIUnknown(filePtrs[0]);
                            try
                            {
                                hr = fontFile.GetReferenceKey(out IntPtr keyPtr, out uint keySize);
                                if (hr != 0)
                                    return new DirectWriteProbeEntry(familyName, true, "(无 Key)", "-", faceIndex, weight, "无法读取文件 Key");

                                hr = fontFile.GetLoader(out var loader);
                                if (hr != 0 || loader == null)
                                    return new DirectWriteProbeEntry(familyName, true, "(无 Loader)", "-", faceIndex, weight, "无法读取 FontFileLoader");

                                try
                                {
                                    if (loader is IDWriteLocalFontFileLoader localLoader)
                                    {
                                        localLoader.GetFilePathLengthFromKey(keyPtr, keySize, out uint len);
                                        var buf = new char[len + 1];
                                        localLoader.GetFilePathFromKey(keyPtr, keySize, buf, len + 1);
                                        string fullPath = new string(buf, 0, (int)len);
                                        string leaf = Path.GetFileName(fullPath);
                                        string displayLeaf = faceIndex > 0 ? $"{leaf}#{faceIndex}" : leaf;
                                        return new DirectWriteProbeEntry(
                                            familyName,
                                            true,
                                            displayLeaf,
                                            fullPath,
                                            faceIndex,
                                            weight,
                                            $"DirectWrite 命中 {displayLeaf} (wght={weight})");
                                    }

                                    return new DirectWriteProbeEntry(familyName, true, "(非本地字体)", "-", faceIndex, weight, "非本地文件加载器");
                                }
                                finally
                                {
                                    Marshal.ReleaseComObject(loader);
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(fontFile);
                            }
                        }
                        finally
                        {
                            foreach (IntPtr p in filePtrs)
                            {
                                if (p != IntPtr.Zero) Marshal.Release(p);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(face);
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(font);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(family);
            }
        }
        catch (Exception ex)
        {
            return new DirectWriteProbeEntry(familyName, false, "-", "-", 0, 0, $"探测异常: {ex.Message}");
        }
    }

    [DllImport("dwrite.dll", ExactSpelling = true)]
    private static extern int DWriteCreateFactory(int factoryType, ref Guid iid, out IDWriteFactory? factory);

    [ComImport, Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDWriteFactory
    {
        [PreserveSig]
        int GetSystemFontCollection(out IDWriteFontCollection? fontCollection, [MarshalAs(UnmanagedType.Bool)] bool checkForUpdates);
    }

    [ComImport, Guid("a84cee02-3eea-4eee-a827-87c1a02a0fcc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDWriteFontCollection
    {
        [PreserveSig]
        uint GetFontFamilyCount();

        [PreserveSig]
        int GetFontFamily(uint index, out IDWriteFontFamily? fontFamily);

        [PreserveSig]
        int FindFamilyName([MarshalAs(UnmanagedType.LPWStr)] string familyName, out uint index, [MarshalAs(UnmanagedType.Bool)] out bool exists);
    }

    [ComImport, Guid("da20d8ef-812a-4c43-9802-62ec4abd7add"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDWriteFontFamily
    {
        [PreserveSig]
        int GetFontCollection(out IDWriteFontCollection? fontCollection);

        [PreserveSig]
        uint GetFontCount();

        [PreserveSig]
        int GetFont(uint index, out IDWriteFont? font);

        [PreserveSig]
        int GetFamilyNames(out IntPtr names);

        [PreserveSig]
        int GetFirstMatchingFont(int weight, int stretch, int style, out IDWriteFont? matchingFont);
    }

    [ComImport, Guid("acd16696-8c14-4f5d-877e-fe3fc1d32737"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDWriteFont
    {
        [PreserveSig] int GetFontFamily(out IDWriteFontFamily? fontFamily);
        [PreserveSig] int GetWeight();
        [PreserveSig] int GetStretch();
        [PreserveSig] int GetStyle();
        [PreserveSig] [return: MarshalAs(UnmanagedType.Bool)] bool IsSymbolFont();
        [PreserveSig] int GetFaceNames(out IntPtr names);
        [PreserveSig] int GetInformationalStrings(int informationalStringId, out IntPtr informationalStrings, [MarshalAs(UnmanagedType.Bool)] out bool exists);
        [PreserveSig] int GetSimulations();
        [PreserveSig] void GetMetrics(IntPtr fontMetrics);
        [PreserveSig] int HasCharacter(uint unicodeValue, [MarshalAs(UnmanagedType.Bool)] out bool exists);
        [PreserveSig] int CreateFontFace(out IDWriteFontFace? fontFace);
    }

    [ComImport, Guid("5f49804d-7024-4d43-bfa9-d25984f53849"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDWriteFontFace
    {
        [PreserveSig] int GetType();
        [PreserveSig] int GetFiles(ref uint numberOfFiles, [Out, MarshalAs(UnmanagedType.LPArray)] IntPtr[]? fontFiles);
        [PreserveSig] uint GetIndex();
    }

    [ComImport, Guid("739d886a-cef5-47dc-8769-1a8b41bebbb0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDWriteFontFile
    {
        [PreserveSig] int GetReferenceKey(out IntPtr fontFileReferenceKey, out uint fontFileReferenceKeySize);
        [PreserveSig] int GetLoader(out IDWriteFontFileLoader? fontFileLoader);
    }

    [ComImport, Guid("727cad4e-d6af-4c9e-8a08-d695b11caa49"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDWriteFontFileLoader
    {
        [PreserveSig] int CreateStreamFromKey(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, out IntPtr fontFileStream);
    }

    [ComImport, Guid("b2d9f3ec-c9fe-4a11-a2ec-d86208f7c0a2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDWriteLocalFontFileLoader
    {
        [PreserveSig] int CreateStreamFromKey(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, out IntPtr fontFileStream);
        [PreserveSig] int GetFilePathLengthFromKey(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, out uint filePathLength);
        [PreserveSig] int GetFilePathFromKey(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, [Out, MarshalAs(UnmanagedType.LPArray)] char[] filePath, uint filePathSize);
    }
}
