namespace QuickSnip.Core;

/// <summary>
/// Converts scRGB half-float channel values (1.0 = 80 nits) from an HDR desktop capture to 8-bit sRGB.
/// SDR white (the monitor's "SDR content brightness") maps to 255; brighter highlights clip.
/// </summary>
public static class HdrToneMap
{
    private static readonly Dictionary<int, byte[]> Cache = new();

    /// <summary>
    /// A table indexed by the raw 16-bit half-float pattern. <paramref name="sdrWhiteLevel"/> is the
    /// DISPLAYCONFIG_SDR_WHITE_LEVEL value, where 1000 means 80 nits. NaN, infinities and negatives map to 0.
    /// </summary>
    public static byte[] BuildTable(int sdrWhiteLevel)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sdrWhiteLevel);
        lock (Cache)
        {
            if (Cache.TryGetValue(sdrWhiteLevel, out var cached))
                return cached;

            double white = sdrWhiteLevel / 1000.0;
            var table = new byte[65536];
            for (int bits = 0; bits < table.Length; bits++)
            {
                double v = (double)BitConverter.UInt16BitsToHalf((ushort)bits);
                if (!double.IsFinite(v) || v <= 0)
                    continue; // stays 0
                double x = v / white;
                table[bits] = x >= 1.0 ? (byte)255 : (byte)Math.Round(255 * SrgbEncode(x));
            }
            Cache[sdrWhiteLevel] = table;
            return table;
        }
    }

    // The sRGB transfer function (OETF) for a linear value in 0..1.
    private static double SrgbEncode(double x) =>
        x < 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055;
}
