using System.Runtime.InteropServices;

namespace QuickSnip.Interop;

/// <summary>Whether a monitor runs in HDR, and its SDR white level (1000 means 80 nits).</summary>
public readonly record struct DisplayColor(bool IsHdr, int SdrWhiteLevel);

/// <summary>Reads each active monitor's advanced-color state through the Display Configuration API.</summary>
public static class DisplayConfig
{
    /// <summary>
    /// HDR means advanced color enabled and wide color not enforced (the latter is SDR with wide-gamut
    /// color management, which GDI captures correctly). Bits of DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO.value:
    /// 0 supported, 1 enabled, 2 wide color enforced, 3 force disabled.
    /// </summary>
    public static bool IsHdr(uint advancedColorValue) =>
        (advancedColorValue & 0b10) != 0 && (advancedColorValue & 0b100) == 0;

    /// <summary>Keyed by GDI device name (matches Screen.DeviceName). Null if the query fails; never throws.</summary>
    public static Dictionary<string, DisplayColor>? Query()
    {
        try
        {
            PathInfo[] paths;
            ModeInfo[] modes;
            int err, attempts = 0;
            do
            {
                if (GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out uint pathCount, out uint modeCount) != 0)
                    return null;
                paths = new PathInfo[pathCount];
                modes = new ModeInfo[modeCount];
                err = QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                Array.Resize(ref paths, (int)pathCount);
            } while (err == ErrorInsufficientBuffer && ++attempts < 3); // the topology changed between the two calls
            if (err != 0)
                return null;

            var result = new Dictionary<string, DisplayColor>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths)
            {
                var name = new SourceName { Header = Header(GetSourceName, Marshal.SizeOf<SourceName>(), path.SourceAdapter, path.SourceId) };
                var color = new AdvancedColorInfo { Header = Header(GetAdvancedColorInfo, Marshal.SizeOf<AdvancedColorInfo>(), path.TargetAdapter, path.TargetId) };
                var white = new SdrWhiteLevel { Header = Header(GetSdrWhiteLevel, Marshal.SizeOf<SdrWhiteLevel>(), path.TargetAdapter, path.TargetId) };
                if (DisplayConfigGetDeviceInfo(ref name) == 0
                    && DisplayConfigGetDeviceInfo(ref color) == 0
                    && DisplayConfigGetDeviceInfo(ref white) == 0)
                    result[name.ViewGdiDeviceName] = new DisplayColor(IsHdr(color.Value), (int)white.Level);
            }
            return result;
        }
        catch
        {
            return null;
        }
    }

    private const uint QdcOnlyActivePaths = 0x2;
    private const int ErrorInsufficientBuffer = 122;
    private const int GetSourceName = 1;
    private const int GetAdvancedColorInfo = 9;
    private const int GetSdrWhiteLevel = 11;

    private static DeviceInfoHeader Header(int type, int size, Luid adapter, uint id) =>
        new() { Type = type, Size = (uint)size, Adapter = adapter, Id = id };

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid { public uint Low; public int High; }

    // DISPLAYCONFIG_PATH_INFO, 72 bytes: source info (20), target info (48), flags. Only the ids are read.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    private struct PathInfo
    {
        [FieldOffset(0)] public Luid SourceAdapter;
        [FieldOffset(8)] public uint SourceId;
        [FieldOffset(20)] public Luid TargetAdapter;
        [FieldOffset(28)] public uint TargetId;
    }

    // DISPLAYCONFIG_MODE_INFO is 64 bytes; never read, only sized.
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ModeInfo { }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public int Type;
        public uint Size;
        public Luid Adapter;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceName
    {
        public DeviceInfoHeader Header;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ViewGdiDeviceName;
    }

    // DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO: header, value bitfield, color encoding, bits per channel.
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct AdvancedColorInfo
    {
        public DeviceInfoHeader Header;
        public uint Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SdrWhiteLevel
    {
        public DeviceInfoHeader Header;
        public uint Level;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] PathInfo[] pathArray,
        ref uint numModeInfoArrayElements, [Out] ModeInfo[] modeInfoArray, IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceName request);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref AdvancedColorInfo request);

    [DllImport("user32.dll")]
    private static extern int DisplayConfigGetDeviceInfo(ref SdrWhiteLevel request);
}
