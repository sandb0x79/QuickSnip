// Console test harness for QuickSnip.Core, QBJ Tools style: dotnet run prints pass/fail.
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using QuickSnip.Core;

int passed = 0, failed = 0;

void Check(string name, bool condition)
{
    if (condition) { passed++; Console.WriteLine($"  PASS  {name}"); }
    else { failed++; Console.WriteLine($"* FAIL  {name}"); }
}

Console.WriteLine("SelectionMath");
{
    var r = SelectionMath.FromDrag(new Point(10, 10), new Point(50, 40));
    Check("drag down-right", r == new Rectangle(10, 10, 40, 30));

    r = SelectionMath.FromDrag(new Point(50, 40), new Point(10, 10));
    Check("drag up-left normalizes", r == new Rectangle(10, 10, 40, 30));

    r = SelectionMath.FromDrag(new Point(10, 40), new Point(50, 10));
    Check("drag up-right normalizes", r == new Rectangle(10, 10, 40, 30));

    r = SelectionMath.Clamp(new Rectangle(-10, -10, 30, 30), new Rectangle(0, 0, 100, 100));
    Check("clamp trims negative origin", r == new Rectangle(0, 0, 20, 20));

    r = SelectionMath.Clamp(new Rectangle(90, 90, 30, 30), new Rectangle(0, 0, 100, 100));
    Check("clamp trims overflow", r == new Rectangle(90, 90, 10, 10));

    r = SelectionMath.Clamp(new Rectangle(200, 200, 10, 10), new Rectangle(0, 0, 100, 100));
    Check("clamp with no overlap is empty", r.IsEmpty);

    Check("2x2 is not viable", !SelectionMath.IsViableSelection(new Rectangle(0, 0, 2, 2)));
    Check("3x3 is viable", SelectionMath.IsViableSelection(new Rectangle(0, 0, 3, 3)));
}

Console.WriteLine("ImageComposer");
{
    // 10x10 source: all white.
    using var source = new Bitmap(10, 10, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(source))
        g.Clear(Color.White);

    using var cropped = ImageComposer.Compose(source, new Rectangle(2, 2, 6, 6), Array.Empty<Rectangle>());
    Check("crop size", cropped.Width == 6 && cropped.Height == 6);
    Check("crop keeps pixels", cropped.GetPixel(0, 0).ToArgb() == Color.White.ToArgb());

    using var redacted = ImageComposer.Compose(source, new Rectangle(2, 2, 6, 6),
        new[] { new Rectangle(1, 1, 2, 2) });
    Check("redacted pixel is black", redacted.GetPixel(1, 1).ToArgb() == Color.Black.ToArgb());
    Check("pixel outside redaction untouched", redacted.GetPixel(4, 4).ToArgb() == Color.White.ToArgb());

    using var overflowRedact = ImageComposer.Compose(source, new Rectangle(2, 2, 6, 6),
        new[] { new Rectangle(4, 4, 50, 50) });
    Check("overflowing redaction is clamped", overflowRedact.GetPixel(5, 5).ToArgb() == Color.Black.ToArgb());

    using var clampedCrop = ImageComposer.Compose(source, new Rectangle(8, 8, 10, 10), Array.Empty<Rectangle>());
    Check("overflowing crop is clamped", clampedCrop.Width == 2 && clampedCrop.Height == 2);

    // Crop origin clamped from (-2,-2) to (0,0): the redaction at crop-relative (2,2)
    // targets screen pixel (0,0) and must land there after the shift.
    using var originClamped = ImageComposer.Compose(source, new Rectangle(-2, -2, 6, 6),
        new[] { new Rectangle(2, 2, 2, 2) });
    Check("clamped-origin redaction lands on the same screen pixels",
        originClamped.GetPixel(0, 0).ToArgb() == Color.Black.ToArgb()
        && originClamped.GetPixel(1, 1).ToArgb() == Color.Black.ToArgb()
        && originClamped.GetPixel(2, 2).ToArgb() == Color.White.ToArgb());

    // Zero-alpha pixels from GDI grabs must not survive into the output.
    using var alphaSource = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(alphaSource))
        g.Clear(Color.White);
    alphaSource.SetPixel(1, 1, Color.FromArgb(0, 0, 0, 0));
    using var flattened = ImageComposer.Compose(alphaSource, new Rectangle(0, 0, 4, 4), Array.Empty<Rectangle>());
    Check("zero-alpha pixel becomes opaque", flattened.GetPixel(1, 1).A == 255);

    bool threw = false;
    try { ImageComposer.Compose(source, new Rectangle(50, 50, 5, 5), Array.Empty<Rectangle>()); }
    catch (ArgumentException) { threw = true; }
    Check("off-screen crop throws", threw);
}

Console.WriteLine("FileNaming");
{
    var t = new DateTime(2026, 8, 11, 14, 32, 5);
    Check("base name format", FileNaming.BaseName(t) == "QuickSnip 2026-08-11 14.32.05");

    var taken = new HashSet<string>();
    string p1 = FileNaming.NextAvailablePath(@"C:\x", t, taken.Contains);
    Check("first path has no suffix", p1 == @"C:\x\QuickSnip 2026-08-11 14.32.05.png");

    taken.Add(p1);
    string p2 = FileNaming.NextAvailablePath(@"C:\x", t, taken.Contains);
    Check("second same-second path gets (2)", p2 == @"C:\x\QuickSnip 2026-08-11 14.32.05 (2).png");

    taken.Add(p2);
    string p3 = FileNaming.NextAvailablePath(@"C:\x", t, taken.Contains);
    Check("third gets (3)", p3.EndsWith("(3).png"));
}

Console.WriteLine("Settings round-trip");
{
    string tempPath = Path.Combine(Path.GetTempPath(), "QuickSnipTests", $"settings-{Guid.NewGuid():N}.json");
    try
    {
        var s = new AppSettings
        {
            Hotkey = new HotkeyDescriptor(
                HotkeyDescriptor.ModControl | HotkeyDescriptor.ModShift, 0x51, "Ctrl+Shift+Q"),
            SaveFolder = @"D:\Shots",
            LaunchAtStartup = true,
        };
        s.MouseTrigger = new MouseTriggerDescriptor(MouseTriggerButton.XButton1,
            HotkeyDescriptor.ModControl, "Ctrl+Mouse4");
        SettingsStore.Save(s, tempPath);
        var loaded = SettingsStore.Load(tempPath);
        Check("hotkey survives", loaded.Hotkey == s.Hotkey);
        Check("folder survives", loaded.SaveFolder == s.SaveFolder);
        Check("startup flag survives", loaded.LaunchAtStartup);
        Check("mouse trigger survives", loaded.MouseTrigger == s.MouseTrigger);
    }
    finally
    {
        if (File.Exists(tempPath)) File.Delete(tempPath);
    }

    var defaults = SettingsStore.Load(Path.Combine(Path.GetTempPath(), "QuickSnipTests", "does-not-exist.json"));
    Check("missing file gives defaults", defaults.Hotkey == HotkeyDescriptor.Default);
    Check("mouse trigger defaults to disabled", !defaults.MouseTrigger.IsEnabled);

    var outOfRange = new AppSettings { MouseButton = 9, MouseModifiers = 0, MouseDisplay = "???" };
    Check("out-of-range stored button degrades to disabled", !outOfRange.MouseTrigger.IsEnabled);

    var bareMiddle = new AppSettings { MouseButton = 3, MouseModifiers = 0 };
    Check("hand-edited bare middle degrades to disabled", !bareMiddle.MouseTrigger.IsEnabled);

    var junkMods = new AppSettings { MouseButton = 1, MouseModifiers = 0xFF02 };
    Check("unknown modifier bits are masked off",
        junkMods.MouseTrigger.Modifiers == HotkeyDescriptor.ModControl);
    Check("default folder is Pictures\\QuickSnip",
        defaults.ResolveSaveFolder().EndsWith(Path.Combine("Pictures", "QuickSnip")));
}

Console.WriteLine("Hotkey display");
{
    Check("plain key", HotkeyDescriptor.BuildDisplay(0, "PrintScreen") == "PrintScreen");
    Check("full combo order",
        HotkeyDescriptor.BuildDisplay(
            HotkeyDescriptor.ModControl | HotkeyDescriptor.ModShift | HotkeyDescriptor.ModAlt, "Q")
        == "Ctrl+Shift+Alt+Q");
}

Console.WriteLine("Mouse trigger display");
{
    Check("bare side button", MouseTriggerDescriptor.BuildDisplay(0, MouseTriggerButton.XButton1) == "Mouse4");
    Check("modified side button",
        MouseTriggerDescriptor.BuildDisplay(HotkeyDescriptor.ModControl, MouseTriggerButton.XButton2)
        == "Ctrl+Mouse5");
    Check("middle with modifiers",
        MouseTriggerDescriptor.BuildDisplay(
            HotkeyDescriptor.ModControl | HotkeyDescriptor.ModShift, MouseTriggerButton.Middle)
        == "Ctrl+Shift+MiddleClick");
    Check("none renders empty", MouseTriggerDescriptor.BuildDisplay(0, MouseTriggerButton.None) == "");
    Check("None descriptor is disabled", !MouseTriggerDescriptor.None.IsEnabled);
}

Console.WriteLine();
Console.WriteLine($"{passed} passed, {failed} failed");
Environment.Exit(failed == 0 ? 0 : 1);
