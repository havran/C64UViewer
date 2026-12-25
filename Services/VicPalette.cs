using System;
using System.Globalization;
using System.IO;

namespace C64UViewer.Services;

/// <summary>Reads VIC-II palettes from .vpl files and from Ultimate palette packets (0xAARRGGBB).</summary>
public static class VicPalette
{
    private const int ColorCount = 16;
    private const int PacketLength = 60;
    private const int PacketHeaderLength = 12;
    private const long MaxFileSize = 8192; // same limit as the Ultimate firmware

    /// <summary>Colors the Ultimate uses when no palette file is configured (default_colors in u64_config.cc).</summary>
    public static readonly uint[] UltimateDefault =
    [
        0xFF000000, 0xFFF7F7F7, 0xFF8D2F34, 0xFF6AD4CD, 0xFF9835A4, 0xFF4CB442, 0xFF2C29B1, 0xFFEFEF5D,
        0xFF984E20, 0xFF5B3800, 0xFFD1676D, 0xFF4A4A4A, 0xFF7B7B7B, 0xFF9FEF93, 0xFF6D6AEF, 0xFFB2B2B2
    ];

    /// <summary>
    /// Palette packets (firmware 3.16+, video:start with palette=1) share the video port.
    /// They have the 12-byte video header with 1 line, 4 bits per pixel and type 1, then 16 RGB triplets.
    /// </summary>
    public static bool TryParsePacket(byte[] data, out uint[] palette)
    {
        palette = [];
        if (data.Length != PacketLength || data[8] != 1 || data[9] != 4 || data[10] != 1 || data[11] != 0)
            return false;

        palette = FromRgb(data.AsSpan(PacketHeaderLength));
        return true;
    }

    /// <summary>Converts 16 RGB triplets.</summary>
    public static uint[] FromRgb(ReadOnlySpan<byte> rgb)
    {
        var palette = new uint[ColorCount];
        for (int i = 0; i < ColorCount; i++)
            palette[i] = ToColor(rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]);
        return palette;
    }

    /// <exception cref="InvalidDataException">The file is not a palette with 16 colors.</exception>
    public static uint[] LoadVpl(string path)
    {
        if (new FileInfo(path).Length > MaxFileSize)
            throw new InvalidDataException("The palette file is too large.");

        return ParseVpl(File.ReadAllText(path));
    }

    /// <summary>One color per line as hex "RR GG BB"; '#' starts a comment, further values are ignored.</summary>
    public static uint[] ParseVpl(string text)
    {
        var palette = new uint[ColorCount];
        int count = 0;
        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.Split('#')[0];
            var values = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (values.Length == 0)
                continue;

            if (values.Length < 3 || !TryHex(values[0], out byte r) || !TryHex(values[1], out byte g) ||
                !TryHex(values[2], out byte b))
                throw new InvalidDataException("The palette file contains an invalid line.");

            palette[count++] = ToColor(r, g, b);
            if (count == ColorCount)
                return palette;
        }

        throw new InvalidDataException($"The palette file has {count} colors instead of {ColorCount}.");
    }

    private static bool TryHex(string text, out byte value)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            text = text[2..];
        return byte.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    private static uint ToColor(byte r, byte g, byte b) => 0xFF000000u | (uint)r << 16 | (uint)g << 8 | b;
}
