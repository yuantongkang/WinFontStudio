using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace WinFontStudio.Core.Services;

public sealed record DirectWriteProbeEntry(
    string RequestedFamily,
    bool Found,
    string ResolvedFileName,
    string ResolvedFullPath,
    uint FaceIndex,
    int Weight,
    string StatusText)
{
    public bool HasLocalFile => Found && ResolvedFullPath != "-" && !string.IsNullOrWhiteSpace(ResolvedFullPath);
}

/// <summary>
/// Native Windows 11 DirectWrite (dwrite.dll) probe using .NET 10 source-generated COM interop
/// ([GeneratedComInterface] + [LibraryImport]). Zero runtime reflection, 100% trim &amp; AOT safe.
/// </summary>
public sealed partial class DirectWriteFontProbeService
{
    private static readonly Guid IidIDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");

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

        Guid factoryGuid = IidIDWriteFactory;
        int hr = DWriteCreateFactory(0 /* DWRITE_FACTORY_TYPE_SHARED */, ref factoryGuid, out var factory);
        if (hr != 0 || factory == null)
        {
            foreach (string f in targets)
            {
                results.Add(new DirectWriteProbeEntry(f, false, "-", "-", 0, 0, $"无法启动 DirectWrite（0x{hr:X8}）"));
            }
            return results;
        }

        hr = factory.GetSystemFontCollection(out var collection, checkForUpdates: 1);
        if (hr != 0 || collection == null)
        {
            foreach (string f in targets)
            {
                results.Add(new DirectWriteProbeEntry(f, false, "-", "-", 0, 0, $"无法读取系统字体列表（0x{hr:X8}）"));
            }
            return results;
        }

        foreach (string familyName in targets)
        {
            results.Add(ProbeSingleFamily(collection, familyName));
        }

        return results;
    }

    private static unsafe DirectWriteProbeEntry ProbeSingleFamily(IDWriteFontCollection collection, string familyName)
    {
        try
        {
            int hr = collection.FindFamilyName(familyName, out uint index, out int exists);
            if (hr != 0) return new(familyName, false, "-", "-", 0, 0, $"查找字体失败（0x{hr:X8}）");
            if (exists == 0)
            {
                return new DirectWriteProbeEntry(familyName, false, "-", "-", 0, 0, "未注册此字体");
            }

            hr = collection.GetFontFamily(index, out var family);
            if (hr != 0 || family == null)
            {
                return new DirectWriteProbeEntry(familyName, false, "-", "-", 0, 0, $"读取字体族失败（0x{hr:X8}）");
            }

            // Weight 400 (Normal), Stretch 5 (Normal), Style 0 (Normal)
            hr = family.GetFirstMatchingFont(400, 5, 0, out var font);
            if (hr != 0 || font == null)
            {
                return new DirectWriteProbeEntry(familyName, false, "-", "-", 0, 0, "未找到匹配字形");
            }

            int weight = font.GetWeight();
            hr = font.CreateFontFace(out var face);
            if (hr != 0 || face == null)
            {
                return new DirectWriteProbeEntry(familyName, true, "-", "-", 0, weight, "字体已注册，无法读取字形");
            }

            uint faceIndex = face.GetIndex();
            uint fileCount = 0;
            face.GetFiles(ref fileCount, null);
            if (fileCount == 0)
            {
                return new DirectWriteProbeEntry(familyName, true, "-", "-", faceIndex, weight, "找不到关联的字体文件");
            }

            var filePtrs = new IntPtr[fileCount];
            fixed (IntPtr* pFiles = filePtrs)
            {
                hr = face.GetFiles(ref fileCount, pFiles);
            }

            if (hr != 0 || filePtrs[0] == IntPtr.Zero)
            {
                return new DirectWriteProbeEntry(familyName, true, "-", "-", faceIndex, weight, $"读取字体文件失败（0x{hr:X8}）");
            }

            try
            {
                var fontFile = ComInterfaceMarshaller<IDWriteFontFile>.ConvertToManaged(filePtrs[0].ToPointer());
                if (fontFile == null)
                {
                    return new DirectWriteProbeEntry(familyName, true, "-", "-", faceIndex, weight, "无法读取字体文件信息");
                }

                hr = fontFile.GetReferenceKey(out IntPtr keyPtr, out uint keySize);
                if (hr != 0)
                {
                    return new DirectWriteProbeEntry(familyName, true, "-", "-", faceIndex, weight, "无法读取字体文件标识");
                }

                hr = fontFile.GetLoader(out var loader);
                if (hr != 0 || loader == null)
                {
                    return new DirectWriteProbeEntry(familyName, true, "-", "-", faceIndex, weight, "无法加载字体文件");
                }

                if (loader is IDWriteLocalFontFileLoader localLoader)
                {
                    hr = localLoader.GetFilePathLengthFromKey(keyPtr, keySize, out uint len);
                    if (hr != 0 || len == 0)
                    {
                        return new DirectWriteProbeEntry(familyName, true, "-", "-", faceIndex, weight, "未找到本地文件路径");
                    }

                    var buf = new char[len + 1];
                    fixed (char* pBuf = buf)
                    {
                        hr = localLoader.GetFilePathFromKey(keyPtr, keySize, pBuf, len + 1);
                    }
                    if (hr != 0)
                    {
                        return new DirectWriteProbeEntry(familyName, true, "-", "-", faceIndex, weight, $"读取路径失败（0x{hr:X8}）");
                    }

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
                        $"字重 {weight}");
                }

                return new DirectWriteProbeEntry(familyName, true, "-", "-", faceIndex, weight, "字体来自其他来源，无法显示本地路径");
            }
            finally
            {
                foreach (IntPtr p in filePtrs)
                {
                    if (p != IntPtr.Zero)
                    {
                        ComInterfaceMarshaller<IDWriteFontFile>.Free(p.ToPointer());
                    }
                }
            }
        }
        catch (Exception ex)
        {
            return new DirectWriteProbeEntry(familyName, false, "-", "-", 0, 0, $"检测失败。{ex.Message}");
        }
    }

    [LibraryImport("dwrite.dll")]
    private static partial int DWriteCreateFactory(int factoryType, ref Guid iid, out IDWriteFactory? factory);

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IDWriteFactory
    {
        [PreserveSig]
        int GetSystemFontCollection(out IDWriteFontCollection? fontCollection, int checkForUpdates);
        [PreserveSig] int CreateCustomFontCollection(IntPtr loader, IntPtr key, uint size, out IntPtr collection);
        [PreserveSig] int RegisterFontCollectionLoader(IntPtr loader);
        [PreserveSig] int UnregisterFontCollectionLoader(IntPtr loader);
        [PreserveSig] int CreateFontFileReference(string path, IntPtr modified, out IDWriteFontFile file);
        [PreserveSig] int CreateCustomFontFileReference(IntPtr key, uint size, IntPtr loader, out IntPtr file);
        [PreserveSig] unsafe int CreateFontFace(int type, uint count, IntPtr* files, uint index, int simulations, out IDWriteFontFace face);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("a84cee02-3eea-4eee-a827-87c1a02a0fcc")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IDWriteFontCollection
    {
        [PreserveSig]
        uint GetFontFamilyCount();

        [PreserveSig]
        int GetFontFamily(uint index, out IDWriteFontFamily? fontFamily);

        [PreserveSig]
        int FindFamilyName(string familyName, out uint index, out int exists);
    }

    [GeneratedComInterface]
    [Guid("da20d8ef-812a-4c43-9802-62ec4abd7add")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IDWriteFontFamily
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

    [GeneratedComInterface]
    [Guid("acd16696-8c14-4f5d-877e-fe3fc1d32737")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IDWriteFont
    {
        [PreserveSig] int GetFontFamily(out IDWriteFontFamily? fontFamily);
        [PreserveSig] int GetWeight();
        [PreserveSig] int GetStretch();
        [PreserveSig] int GetStyle();
        [PreserveSig] int IsSymbolFont();
        [PreserveSig] int GetFaceNames(out IntPtr names);
        [PreserveSig] int GetInformationalStrings(int informationalStringId, out IntPtr informationalStrings, out int exists);
        [PreserveSig] int GetSimulations();
        [PreserveSig] void GetMetrics(IntPtr fontMetrics);
        [PreserveSig] int HasCharacter(uint unicodeValue, out int exists);
        [PreserveSig] int CreateFontFace(out IDWriteFontFace? fontFace);
    }

    [GeneratedComInterface]
    [Guid("5f49804d-7024-4d43-bfa9-d25984f53849")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IDWriteFontFace
    {
        [PreserveSig] int GetFontFaceType();
        [PreserveSig] unsafe int GetFiles(ref uint numberOfFiles, IntPtr* fontFiles);
        [PreserveSig] uint GetIndex();
        [PreserveSig] int GetSimulations();
        [PreserveSig] int IsSymbolFont();
        [PreserveSig] void GetMetrics(IntPtr metrics);
        [PreserveSig] ushort GetGlyphCount();
        [PreserveSig] int GetDesignGlyphMetrics(IntPtr glyphs, uint count, IntPtr metrics, int sideways);
        [PreserveSig] int GetGlyphIndices(IntPtr codes, uint count, IntPtr glyphs);
        [PreserveSig] int TryGetFontTable(uint tag, out IntPtr data, out uint size, out IntPtr context, out int exists);
        [PreserveSig] void ReleaseFontTable(IntPtr context);
        [PreserveSig] unsafe int GetGlyphRunOutline(float size, ushort* glyphs, IntPtr advances, IntPtr offsets,
            uint count, int sideways, int rtl, IOutlineSink sink);
    }

    [GeneratedComInterface]
    [Guid("739d886a-cef5-47dc-8769-1a8b41bebbb0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IDWriteFontFile
    {
        [PreserveSig] int GetReferenceKey(out IntPtr fontFileReferenceKey, out uint fontFileReferenceKeySize);
        [PreserveSig] int GetLoader(out IDWriteFontFileLoader? fontFileLoader);
        [PreserveSig] int Analyze(out int supported, out int fileType, out int faceType, out uint faceCount);
    }

    [GeneratedComInterface]
    [Guid("727cad4e-d6af-4c9e-8a08-d695b11caa49")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IDWriteFontFileLoader
    {
        [PreserveSig] int CreateStreamFromKey(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, out IntPtr fontFileStream);
    }

    [GeneratedComInterface]
    [Guid("b2d9f3ec-c9fe-4a11-a2ec-d86208f7c0a2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IDWriteLocalFontFileLoader : IDWriteFontFileLoader
    {
        [PreserveSig] int GetFilePathLengthFromKey(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, out uint filePathLength);
        [PreserveSig] unsafe int GetFilePathFromKey(IntPtr fontFileReferenceKey, uint fontFileReferenceKeySize, char* filePath, uint filePathSize);
    }
}
