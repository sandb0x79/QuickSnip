# HDR capture

2026-12-10. Fixes the known limitation "GDI capture washes out HDR content". Gregg asked for it; he tests on an HDR monitor at home from a pre-release build. Rulings are Claude's calls unless marked.

## Why GDI washes out

With Windows HDR on, DWM composes in linear scRGB FP16 where 1.0 is 80 nits and SDR content is scaled up to the user's SDR white level (the "SDR content brightness" slider, often 200 to 300 nits). An 8-bit readback clips at 1.0 and sRGB-encodes, so mid-tones lift and everything above roughly grey 157 (at 240 nits) turns white. No GDI or DXGI setting fixes it, and clipped pixels cannot be recovered afterwards. Sources: Microsoft "Use DirectX with Advanced Color" (high-dynamic-range doc) and "Screen capture" doc; measurements in weblings/Aurora PR 35; Microsoft Q&A 4309236 (slider at 0 fixes screenshots).

## Approaches

1. **Recommended: Windows.Graphics.Capture (WGC) in FP16 on HDR monitors only, converted with a per-monitor lookup table; GDI stays for SDR monitors.** SDR content round-trips exactly, the brightness slider is respected, about 300 to 400 lines. Same approach as ToneSnip, Glint, tiny-clips and OBS's HDR default.
2. Rejected: WGC with an 8-bit frame pool. Smallest, but Microsoft's screen-capture doc says 8-bit pools on HDR "look washed out"; the reports that it works are unmeasured.
3. Rejected: Desktop Duplication FP16. Same fidelity, more interop (DXGI enumeration, a device per adapter, rotation, a four-app limit); its only gain is no yellow border on Windows 10.

## Rulings

1. **Per-monitor choice.** For each monitor, `DisplayConfig` (QueryDisplayConfig plus DisplayConfigGetDeviceInfo) reports advanced color and the SDR white level, matched to `Screen.DeviceName` through the source GDI device name. HDR means advanced color enabled and wide-color-enforced clear. Anything else, or any query failure, uses GDI as today.
2. **Conversion (pure Core, harness-tested).** `HdrToneMap.BuildTable(sdrWhiteLevel)` returns a `byte[65536]` indexed by the raw half-float bits: value divided by `SDRWhiteLevel / 1000`, NaN and negatives to 0, clipped at 1.0, sRGB-encoded, rounded. Applied per channel; alpha is ignored (output stays Format32bppRgb). Highlights above SDR white clip; a roll-off curve is a later add only if HDR game captures matter. Tables are cached per white level.
3. **WGC path.** One D3D11 device (BGRA support) created on first HDR capture and kept for the run. Per monitor: `CreateForMonitor` item, free-threaded frame pool in `R16G16B16A16Float`, cursor capture off, border off where `IsBorderRequired` exists, one frame via `TryGetNextFrame` with a short wait (timeout 500 ms total), copy `ContentSize` to a staging texture, map, convert into the frozen Bitmap. Any failure falls back to GDI for that monitor and logs once per run.
4. **Interop style.** D3D11 has no WinRT projection: hand-written COM calls with `delegate* unmanaged` function pointers (`AllowUnsafeBlocks`), only the methods used. WinRT types come from the existing SDK projection. No NuGet.
5. **Target framework** moves to `net10.0-windows10.0.22621.0` so `IsBorderRequired` is in the projection; `SupportedOSPlatformVersion` stays `10.0.19041.0` and the property is guarded with `ApiInformation.IsPropertyPresent`. On Windows 10 the yellow capture border may flash; accepted. The bin and publish paths change: update README, release notes in the handoff, and delete the stale `bin\...19041.0` folder.
6. **Freeze timing.** GDI monitors are grabbed first (instant), then HDR monitors. A few tens of ms between monitors is acceptable.
7. **Visibility.** The log records per monitor: HDR or SDR, white level, WGC or GDI, and any fallback reason. No new setting and no UI.

## Testing

Harness: `HdrToneMap` (white 1000 and 3000: SDR grey ramp round-trips within 1 LSB, value at white maps to 255, above white clips to 255, negatives, NaN and infinities map to 0, a known half bit pattern), and the DisplayConfig flag decoding if it is separable. Manual (Gregg, home HDR monitor): with HDR on and the SDR slider at 0, 50 and 100, capture a grey ramp page and a normal app window; compare with the screen and with HDR off. Check the log line names WGC for the HDR monitor and GDI for an SDR one. Check no yellow border on Windows 11.

## Build slice

One slice (the pieces are not demoable apart): Core/HdrToneMap.cs, Interop/DisplayConfig.cs, Capture/HdrCapture.cs (WGC plus D3D11 calls), ScreenFreezer branch, csproj and README changes. Seams: `HdrToneMap` in the harness; the rest is manual on HDR hardware.
