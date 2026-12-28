using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WinFontStudio.Core.OpenType;
using static WinFontStudio.Core.OpenType.BigEndianIO;

namespace WinFontStudio.Core.Services;

public sealed partial class DirectWriteFontProbeService
{
    internal static unsafe TrueTypeFace ReadCff(SfntFont template, string path, string expected, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("合并 CFF 轮廓需要 Windows DirectWrite。");
        using var input = File.OpenRead(path);
        if (HashOpenFile(input) != expected) throw new InvalidDataException("读取期间源字体发生变化，请重新选择字体。");
        Guid id = IidIDWriteFactory;
        Marshal.ThrowExceptionForHR(DWriteCreateFactory(1, ref id, out var factory));
        if (factory == null) throw new InvalidDataException("无法启动 DirectWrite。");
        Marshal.ThrowExceptionForHR(factory.CreateFontFileReference(path, IntPtr.Zero, out var file));
        Marshal.ThrowExceptionForHR(file.Analyze(out int supported, out _, out int type, out uint faceCount));
        if (supported == 0 || faceCount == 0) throw new InvalidDataException("DirectWrite 无法读取该字体的轮廓。");
        var pointer = (IntPtr)ComInterfaceMarshaller<IDWriteFontFile>.ConvertToUnmanaged(file);
        IDWriteFontFace face;
        try { Marshal.ThrowExceptionForHR(factory.CreateFontFace(type, 1, &pointer, 0, 0, out face)); }
        finally { ComInterfaceMarshaller<IDWriteFontFile>.Free(pointer.ToPointer()); }

        int count = face.GetGlyphCount();
        if (count != ReadUInt16(template.Tables["maxp"], 4)) throw new InvalidDataException("CFF 字形数量不一致。");
        var donor = template.Clone();
        var head = donor.Tables["head"] = template.Tables["head"].ToArray();
        int units = ReadUInt16(head, 18);
        WriteUInt16(head, 50, 1);
        var loca = donor.Tables["loca"] = new byte[(count + 1) * 4];
        var maxp = donor.Tables["maxp"] = new byte[32];
        WriteUInt32(maxp, 0, 0x10000);
        WriteUInt16(maxp, 4, (ushort)count);
        using var outlines = new MemoryStream();
        var sink = new OutlineSink();
        for (int index = 0; index < count; index++)
        {
            if ((index & 127) == 0) ct.ThrowIfCancellationRequested();
            sink.Outline.Clear();
            ushort glyph = (ushort)index;
            Marshal.ThrowExceptionForHR(face.GetGlyphRunOutline(units, &glyph, IntPtr.Zero, IntPtr.Zero, 1, 0, 0, sink));
            if (sink.Invalid) throw new InvalidDataException($"CFF 字形 {index} 的轮廓无效。");
            outlines.Write(sink.Outline.Encode(1, 1, 0));
            WriteUInt32(loca, (index + 1) * 4, (uint)outlines.Position);
        }
        donor.Tables["glyf"] = outlines.ToArray();
        return new TrueTypeFace(donor);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct OutlinePoint
    {
        public float X, Y;
    }

    [GeneratedComInterface(Options = ComInterfaceOptions.ManagedObjectWrapper)]
    [Guid("2cd9069e-12e2-11dc-9fed-001143a055f9")]
    internal partial interface IOutlineSink
    {
        [PreserveSig] void SetFillMode(int mode);
        [PreserveSig] void SetSegmentFlags(int flags);
        [PreserveSig] void BeginFigure(OutlinePoint start, int type);
        [PreserveSig] unsafe void AddLines(Vector2* points, uint count);
        [PreserveSig] unsafe void AddBeziers(Vector2* points, uint count);
        [PreserveSig] void EndFigure(int type);
        [PreserveSig] int Close();
    }

    [GeneratedComClass]
    private sealed partial class OutlineSink : IOutlineSink
    {
        private Vector2 last;
        internal TrueTypeOutline Outline { get; } = new();
        internal bool Invalid { get; private set; }
        public void SetFillMode(int mode) { }
        public void SetSegmentFlags(int flags) { }
        public int Close() => Invalid ? unchecked((int)0x80004005) : 0;
        public void BeginFigure(OutlinePoint start, int type) => Add(new Vector2(start.X, start.Y), true);
        public void EndFigure(int type)
        {
            try { Outline.EndContour(); }
            catch (InvalidDataException) { Invalid = true; }
        }

        private void Add(Vector2 point, bool onCurve)
        {
            if (Invalid) return;
            try { Outline.AddPoint(point.X, -point.Y, onCurve); }
            catch (InvalidDataException) { Invalid = true; }
            last = point;
        }

        public unsafe void AddLines(Vector2* points, uint count)
        {
            for (int index = 0; index < count; index++) Add(points[index], true);
        }

        public unsafe void AddBeziers(Vector2* points, uint count)
        {
            for (int index = 0; index < count; index++, points += 3)
                Quadratic(last, points[0], points[1], points[2], 0);
        }

        private void Quadratic(Vector2 start, Vector2 control1, Vector2 control2, Vector2 end, int depth)
        {
            if (Invalid) return;
            var left = (3 * control1 - start) / 2;
            var right = (3 * control2 - end) / 2;
            if (Vector2.DistanceSquared(left, right) <= 4 || depth == 10)
            {
                Add((left + right) / 2, false);
                Add(end, true);
                return;
            }
            var startHalf = (start + control1) / 2;
            var endHalf = (control2 + end) / 2;
            var middle = (control1 + control2) / 2;
            var first = (startHalf + middle) / 2;
            var second = (middle + endHalf) / 2;
            var split = (first + second) / 2;
            Quadratic(start, startHalf, first, split, depth + 1);
            Quadratic(split, second, endHalf, end, depth + 1);
        }
    }
}
