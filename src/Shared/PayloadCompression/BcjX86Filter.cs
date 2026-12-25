// x86 BCJ filter (CALL/JMP rel32 preprocessing), derived from x86.c in XZ Utils.
// XZ Utils simple filter is licensed under 0BSD; original authors: Igor Pavlov, Lasse Collin.

namespace WinFontStudio.Launcher.Compression;

public static class BcjX86Filter
{
    public static void Encode(byte[] buffer, int offset, int count)
        => Transform(buffer, offset, count, isEncoder: true);

    public static void Decode(byte[] buffer, int offset, int count)
        => Transform(buffer, offset, count, isEncoder: false);

    private static bool TestMsByte(byte b) => ((b + 1) & 0xFE) == 0;

    private static void Transform(byte[] buffer, int offset, int count, bool isEncoder)
    {
        // Must keep at least 5 bytes of lookahead. The tail is copied verbatim.
        if (count <= 4) return;

        int limit = count - 4;
        uint nowPos = 5u;
        uint prevMask = 0;
        int prevPos = 0;

        for (int i = 0; i < limit; )
        {
            if ((buffer[offset + i] & 0xFE) != 0xE8)
            {
                i++;
                continue;
            }

            int dist = i - prevPos;
            prevMask = dist > 3 ? 0u : prevMask >> dist;
            prevPos = i;

            byte b4 = buffer[offset + i + 4];
            bool canConvert = TestMsByte(b4) &&
                (prevMask == 0 ||
                 (prevMask <= 4 && prevMask != 3 &&
                  !TestMsByte(buffer[offset + i + 1 + (int)(prevMask >> 1)])));

            if (canConvert)
            {
                uint src =
                    (uint)buffer[offset + i + 1] |
                    ((uint)buffer[offset + i + 2] << 8) |
                    ((uint)buffer[offset + i + 3] << 16) |
                    ((uint)buffer[offset + i + 4] << 24);

                uint pc = nowPos + (uint)i;
                if (!isEncoder) pc = 0u - pc;

                uint dest = src + pc;
                if (prevMask != 0)
                {
                    int j = (int)((prevMask & 6u) << 2);
                    if (TestMsByte((byte)(dest >> j)))
                    {
                        dest ^= (0x100u << j) - 1u;
                        dest += pc;
                    }
                }

                dest &= 0x01FFFFFFu;
                dest |= 0u - (dest & 0x01000000u);

                buffer[offset + i + 1] = (byte)dest;
                buffer[offset + i + 2] = (byte)(dest >> 8);
                buffer[offset + i + 3] = (byte)(dest >> 16);
                buffer[offset + i + 4] = (byte)(dest >> 24);
                i += 5;
            }
            else
            {
                prevMask |= 1u << 3;
                i++;
            }
        }
    }
}
