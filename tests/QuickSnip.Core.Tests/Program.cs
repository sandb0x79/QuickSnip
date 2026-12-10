// Console test harness for QuickSnip.Core: dotnet run prints pass/fail.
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

// Sizes written into the exe icon; Explorer picks the closest for each view.
int[] IcoSizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

// Writes a multi-size .ico with PNG-compressed entries (supported since Windows Vista).
static void WriteIco(Stream output, IReadOnlyList<int> sizes)
{
    var images = sizes.Select(s =>
    {
        using var bmp = LogoRenderer.Render(s);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return (Size: s, Png: ms.ToArray());
    }).ToList();

    using var w = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
    w.Write((ushort)0);            // reserved
    w.Write((ushort)1);            // type: icon
    w.Write((ushort)images.Count);
    int offset = 6 + 16 * images.Count;
    foreach (var (size, png) in images)
    {
        w.Write((byte)(size >= 256 ? 0 : size)); // 0 means 256
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0);          // palette colors
        w.Write((byte)0);          // reserved
        w.Write((ushort)1);        // color planes
        w.Write((ushort)32);       // bits per pixel
        w.Write(png.Length);
        w.Write(offset);
        offset += png.Length;
    }
    foreach (var (_, png) in images)
        w.Write(png);
}

// Asset generator mode: regenerates the exe icon from LogoRenderer (see README, "Logo").
if (args.Length == 2 && args[0] == "--write-icon")
{
    using var icoFile = File.Create(args[1]);
    WriteIco(icoFile, IcoSizes);
    Console.WriteLine($"Wrote {args[1]}");
    return;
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

    using var cropped = ImageComposer.Compose(source, new Rectangle(2, 2, 6, 6), Array.Empty<Annotation>());
    Check("crop size", cropped.Width == 6 && cropped.Height == 6);
    Check("crop keeps pixels", cropped.GetPixel(0, 0).ToArgb() == Color.White.ToArgb());

    using var redacted = ImageComposer.Compose(source, new Rectangle(2, 2, 6, 6),
        new[] { Annotation.Redaction(new Rectangle(1, 1, 2, 2)) });
    Check("redacted pixel is black", redacted.GetPixel(1, 1).ToArgb() == Color.Black.ToArgb());
    Check("pixel outside redaction untouched", redacted.GetPixel(4, 4).ToArgb() == Color.White.ToArgb());

    using var overflowRedact = ImageComposer.Compose(source, new Rectangle(2, 2, 6, 6),
        new[] { Annotation.Redaction(new Rectangle(4, 4, 50, 50)) });
    Check("overflowing redaction is clamped", overflowRedact.GetPixel(5, 5).ToArgb() == Color.Black.ToArgb());

    using var clampedCrop = ImageComposer.Compose(source, new Rectangle(8, 8, 10, 10), Array.Empty<Annotation>());
    Check("overflowing crop is clamped", clampedCrop.Width == 2 && clampedCrop.Height == 2);

    // Crop origin clamped from (-2,-2) to (0,0): the redaction at crop-relative (2,2)
    // targets screen pixel (0,0) and must land there after the shift.
    using var originClamped = ImageComposer.Compose(source, new Rectangle(-2, -2, 6, 6),
        new[] { Annotation.Redaction(new Rectangle(2, 2, 2, 2)) });
    Check("clamped-origin redaction lands on the same screen pixels",
        originClamped.GetPixel(0, 0).ToArgb() == Color.Black.ToArgb()
        && originClamped.GetPixel(1, 1).ToArgb() == Color.Black.ToArgb()
        && originClamped.GetPixel(2, 2).ToArgb() == Color.White.ToArgb());

    // Zero-alpha pixels from GDI grabs must not survive into the output.
    using var alphaSource = new Bitmap(4, 4, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(alphaSource))
        g.Clear(Color.White);
    alphaSource.SetPixel(1, 1, Color.FromArgb(0, 0, 0, 0));
    using var flattened = ImageComposer.Compose(alphaSource, new Rectangle(0, 0, 4, 4), Array.Empty<Annotation>());
    Check("zero-alpha pixel becomes opaque", flattened.GetPixel(1, 1).A == 255);

    bool threw = false;
    try { ImageComposer.Compose(source, new Rectangle(50, 50, 5, 5), Array.Empty<Annotation>()); }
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

Console.WriteLine("Startup entry");
{
    Check("quoted path parsed", StartupEntry.ParseExePath("\"C:\\A B\\QuickSnip.exe\"") == @"C:\A B\QuickSnip.exe");
    Check("quoted path with args parsed", StartupEntry.ParseExePath("\"C:\\x\\q.exe\" --tray") == @"C:\x\q.exe");
    Check("bare path parsed", StartupEntry.ParseExePath(@"C:\x\q.exe") == @"C:\x\q.exe");
    Check("unquoted path with spaces and args parsed",
        StartupEntry.ParseExePath(@"C:\Program Files\QuickSnip\QuickSnip.exe --tray") == @"C:\Program Files\QuickSnip\QuickSnip.exe");
    Check("empty value is null", StartupEntry.ParseExePath("") is null);
    Check("unterminated quote is null", StartupEntry.ParseExePath("\"C:\\x") is null);

    const string installed = @"C:\Programs\QuickSnip\QuickSnip.exe";
    const string dev = @"C:\src\bin\Release\QuickSnip.exe";
    Check("dev build does not take over a live entry",
        !StartupEntry.ShouldRepoint(installed, dev, _ => true));
    Check("missing registered exe is repointed",
        StartupEntry.ShouldRepoint(installed, dev, _ => false));
    Check("same exe (case-insensitive) is left alone",
        !StartupEntry.ShouldRepoint(installed, installed.ToUpperInvariant(), _ => false));
    Check("no entry is never repointed",
        !StartupEntry.ShouldRepoint(null, dev, _ => false));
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
        Check("save reports success", SettingsStore.Save(s, tempPath) && !File.Exists(tempPath + ".tmp"));
        var loaded = SettingsStore.Load(tempPath);
        Check("hotkey survives", loaded.Hotkey == s.Hotkey);
        Check("folder survives", loaded.SaveFolder == s.SaveFolder);
        Check("startup flag survives", loaded.LaunchAtStartup);
        Check("mouse trigger survives", loaded.MouseTrigger == s.MouseTrigger);

        File.WriteAllText(tempPath, """{"SaveFolder":null,"HotkeyDisplay":null,"MouseDisplay":null,"LastNotifiedUpdate":null}""");
        var nulls = SettingsStore.Load(tempPath);
        Check("hand-edited null strings load as empty", nulls.SaveFolder == "" && nulls.HotkeyDisplay == ""
            && nulls.MouseDisplay == "" && nulls.LastNotifiedUpdate == "");
        Check("null folder resolves to the default", nulls.ResolveSaveFolder().EndsWith(Path.Combine("Pictures", "QuickSnip")));
    }
    finally
    {
        if (File.Exists(tempPath)) File.Delete(tempPath);
    }

    var defaults = SettingsStore.Load(Path.Combine(Path.GetTempPath(), "QuickSnipTests", "does-not-exist.json"));
    Check("missing file gives defaults", defaults.Hotkey == HotkeyDescriptor.Default);
    Check("mouse trigger defaults to disabled", !defaults.MouseTrigger.IsEnabled);
    Check("update check defaults on", defaults.CheckForUpdates);
    Check("no update announced by default", defaults.LastNotifiedUpdate == "");

    var outOfRange = new AppSettings { MouseButton = 9, MouseModifiers = 0, MouseDisplay = "???" };
    Check("out-of-range stored button degrades to disabled", !outOfRange.MouseTrigger.IsEnabled);

    var bareMiddle = new AppSettings { MouseButton = 3, MouseModifiers = 0 };
    Check("hand-edited bare middle degrades to disabled", !bareMiddle.MouseTrigger.IsEnabled);

    var junkMods = new AppSettings { MouseButton = 1, MouseModifiers = 0xFF02 };
    Check("unknown modifier bits are masked off",
        junkMods.MouseTrigger.Modifiers == HotkeyDescriptor.ModControl);
    Check("default folder is Pictures\\QuickSnip",
        defaults.ResolveSaveFolder().EndsWith(Path.Combine("Pictures", "QuickSnip")));
    Check("drive-relative folder is refused", new AppSettings { SaveFolder = @"C:Shots" }.ResolveSaveFolder() != @"C:Shots");
    Check("current-drive folder is refused", new AppSettings { SaveFolder = @"\Shots" }.ResolveSaveFolder() != @"\Shots");
    Check("absolute folder is kept", new AppSettings { SaveFolder = @" D:\Shots " }.ResolveSaveFolder() == @"D:\Shots");

    Check("hand-edited bare ordinary key falls back to the default",
        new AppSettings { HotkeyModifiers = 0, HotkeyVirtualKey = 0x41, HotkeyDisplay = "A" }.Hotkey == HotkeyDescriptor.Default);
    Check("unknown hotkey modifier bits alone fall back to the default",
        new AppSettings { HotkeyModifiers = 0xFF00, HotkeyVirtualKey = 0x41 }.Hotkey == HotkeyDescriptor.Default);
    Check("hotkey modifier bits are masked",
        new AppSettings { HotkeyModifiers = 0xFF02, HotkeyVirtualKey = 0x41 }.Hotkey.Modifiers == HotkeyDescriptor.ModControl);
    Check("bare Pause and F13 stay as configured",
        new AppSettings { HotkeyModifiers = 0, HotkeyVirtualKey = 0x13 }.Hotkey.VirtualKey == 0x13
        && new AppSettings { HotkeyModifiers = 0, HotkeyVirtualKey = 0x7C }.Hotkey.VirtualKey == 0x7C);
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

Console.WriteLine("PathFormatter");
{
    Check("windows path without spaces is bare",
        PathFormatter.ForClipboard(@"C:\x\a.png", PathStyle.Windows) == @"C:\x\a.png");
    Check("windows path with spaces is double-quoted",
        PathFormatter.ForClipboard(@"C:\x y\a.png", PathStyle.Windows) == "\"C:\\x y\\a.png\"");
    Check("wsl maps drive and slashes",
        PathFormatter.ForClipboard(@"D:\Pics\a.png", PathStyle.Wsl) == "/mnt/d/Pics/a.png");
    Check("wsl path with spaces is single-quoted",
        PathFormatter.ForClipboard(@"C:\Users\g\Pictures\QuickSnip\QuickSnip 2026-12-02 10.00.00.png", PathStyle.Wsl)
        == "'/mnt/c/Users/g/Pictures/QuickSnip/QuickSnip 2026-12-02 10.00.00.png'");
    Check("wsl escapes embedded single quote",
        PathFormatter.ForClipboard(@"C:\it's\a.png", PathStyle.Wsl) == @"'/mnt/c/it'\''s/a.png'");
    Check("wsl falls back to windows form for UNC",
        PathFormatter.ForClipboard(@"\\server\share\a b.png", PathStyle.Wsl) == "\"\\\\server\\share\\a b.png\"");
}

Console.WriteLine("Downscale");
{
    using var wide = new Bitmap(4000, 1000, PixelFormat.Format24bppRgb);
    using var scaled = ImageComposer.Downscale(wide, 1568);
    Check("long side capped", scaled is not null && scaled.Width == 1568);
    Check("aspect ratio kept", scaled is not null && scaled.Height == 392);
    Check("cap off returns null", ImageComposer.Downscale(wide, 0) is null);
    Check("already within cap returns null", ImageComposer.Downscale(wide, 4000) is null);

    var s = new AppSettings { MaxLongEdgePx = 10 };
    Check("tiny cap reads as minimum", s.EffectiveLongEdgeCap == AppSettings.MinLongEdgeCap);
    s.MaxLongEdgePx = -5;
    Check("negative cap reads as off", s.EffectiveLongEdgeCap == 0);
    s.ClipboardPathStyle = 99;
    Check("unknown path style reads as windows", s.PathStyle == PathStyle.Windows);
    Check("auto redact defaults on", new AppSettings().AutoRedactSecrets);
}

Console.WriteLine("Annotations");
{
    using var white = new Bitmap(20, 20, PixelFormat.Format32bppRgb);
    using (var g = Graphics.FromImage(white)) g.Clear(Color.White);

    // Highlight drawn AFTER the redaction in the list must still not tint the redaction.
    var marks = new List<Annotation>
    {
        Annotation.Redaction(new Rectangle(2, 2, 6, 6)),
        Annotation.Highlight(new Rectangle(0, 0, 10, 10)),
    };
    using var burned = ImageComposer.Compose(white, new Rectangle(0, 0, 20, 20), marks);
    Check("redaction stays pure black under a later highlight", burned.GetPixel(4, 4).ToArgb() == Color.Black.ToArgb());
    Check("redaction edge pixel stays black under a highlight", burned.GetPixel(2, 2).ToArgb() == Color.Black.ToArgb());

    // Highlight alone: box (0,0)-(10,10) is pixels 0..9; the 2 px frame is rows/columns 0-1 and 8-9.
    using var lit = ImageComposer.Compose(white, new Rectangle(0, 0, 20, 20),
        new List<Annotation> { Annotation.Highlight(new Rectangle(0, 0, 10, 10)) });
    int borderArgb = ImageComposer.HighlightBorderColor.ToArgb();
    Check("highlight outer edge is the solid border", lit.GetPixel(9, 9).ToArgb() == borderArgb);
    Check("highlight border is 2 px wide", lit.GetPixel(8, 5).ToArgb() == borderArgb && lit.GetPixel(7, 5).ToArgb() != borderArgb);
    var tint = lit.GetPixel(5, 5);
    Check("highlight fill inside the border tints toward yellow", tint.R > 200 && tint.G > 200 && tint.B < 200);
    Check("highlight never grows past its box", lit.GetPixel(10, 10).ToArgb() == Color.White.ToArgb());
    Check("outside marks untouched", burned.GetPixel(15, 15).ToArgb() == Color.White.ToArgb());

    using var arrowed = ImageComposer.Compose(white, new Rectangle(0, 0, 20, 20),
        new List<Annotation> { new(AnnotationKind.Arrow, new Point(1, 10), new Point(19, 10)) });
    var mid = arrowed.GetPixel(8, 10);
    Check("arrow shaft is red", mid.R > 200 && mid.G < 100 && mid.B < 100);

    var (shaftEnd, tip, left, right) = ArrowGeometry.Compute(new PointF(0, 0), new PointF(100, 0));
    Check("arrow tip is the end point", tip == new PointF(100, 0));
    Check("arrow head length is 4.5x stroke", Math.Abs(shaftEnd.X - (100 - ArrowGeometry.StrokePx * 4.5f)) < 0.01f);
    Check("arrow head is symmetric", Math.Abs(left.Y + right.Y) < 0.01f && left.X == right.X);
    var (_, shortTip, _, _) = ArrowGeometry.Compute(new PointF(0, 0), new PointF(5, 0));
    Check("short arrow head fits inside it", shortTip == new PointF(5, 0));
    var (zs, zt, _, _) = ArrowGeometry.Compute(new PointF(3, 3), new PointF(3, 3));
    Check("zero-length arrow does not throw", zs == zt);
}

Console.WriteLine("Text labels");
{
    using var white = new Bitmap(200, 60, PixelFormat.Format32bppRgb);
    using (var g = Graphics.FromImage(white)) g.Clear(Color.White);
    var crop = new Rectangle(0, 0, 200, 60);
    static bool IsRed(Color c) => c.R > 200 && c.G < 100 && c.B < 100;

    using var tag = LabelRenderer.Render("Hello", 1f)!;
    int midY = 10 + tag.Height / 2;
    using var labelled = ImageComposer.Compose(white, crop,
        new List<Annotation> { Annotation.Label(new Point(10, 10), "Hello", 1f) });
    Check("label tag is red in its left padding", IsRed(labelled.GetPixel(12, midY)));
    Check("label leaves pixels outside it alone", labelled.GetPixel(5, 5).ToArgb() == Color.White.ToArgb());
    bool hasWhiteText = false;
    for (int x = 10 + (int)LabelRenderer.PadX; x < 10 + tag.Width - LabelRenderer.PadX; x++)
        for (int y = 10; y < 10 + tag.Height; y++)
            if (labelled.GetPixel(x, y) is { R: > 240, G: > 240, B: > 240 }) hasWhiteText = true;
    Check("label text is white on the tag", hasWhiteText);

    using var hidden = ImageComposer.Compose(white, crop, new List<Annotation>
    {
        Annotation.Redaction(new Rectangle(0, 0, 100, 60)),
        Annotation.Label(new Point(10, 10), "Hello", 1f),
    });
    Check("redaction over a label stays pure black", hidden.GetPixel(12, midY).ToArgb() == Color.Black.ToArgb());

    Check("whitespace label renders nothing", LabelRenderer.Render("   ", 1f) is null);
    using var blank = ImageComposer.Compose(white, crop,
        new List<Annotation> { Annotation.Label(new Point(10, 10), " ", 1f) });
    Check("whitespace label draws nothing", blank.GetPixel(12, midY).ToArgb() == Color.White.ToArgb());

    // Placed 5 px from the right edge, the tag shifts left so all of it stays inside.
    using var edge = ImageComposer.Compose(white, crop,
        new List<Annotation> { Annotation.Label(new Point(195, 10), "Hello", 1f) });
    Check("label at the right edge is shifted inside", IsRed(edge.GetPixel(200 - tag.Width + 2, midY)));
    Check("fit shifts left and up to stay inside",
        LabelRenderer.Fit(new Point(195, 55), new Size(50, 20), new Size(200, 60)) == new Point(150, 40));
    Check("fit pins an oversized label at 0 and clips",
        LabelRenderer.Fit(new Point(30, 5), new Size(300, 20), new Size(200, 60)) == new Point(0, 5));

    using var big = LabelRenderer.Render("Hello", 2f)!;
    Check("label grows with scale", big.Width > tag.Width * 1.8 && big.Height > tag.Height * 1.8);
    Console.WriteLine($"  info  'Hello' tag at scale 1: {tag.Width} x {tag.Height}");
}

Console.WriteLine("WindowPicker");
{
    var monitor = new Rectangle(0, 0, 1920, 1080);
    var zOrder = new List<Rectangle>
    {
        new(100, 100, 300, 200),   // topmost, small
        new(0, 0, 1000, 800),      // behind it
        new(1800, 500, 400, 300),  // spans off the monitor's right edge
    };
    Check("topmost window wins", WindowPicker.HitTest(zOrder, new Point(150, 150), monitor) == zOrder[0]);
    Check("lower window when topmost misses", WindowPicker.HitTest(zOrder, new Point(900, 700), monitor) == zOrder[1]);
    Check("nothing under point is empty", WindowPicker.HitTest(zOrder, new Point(1500, 1000), monitor).IsEmpty);
    Check("window clipped to monitor",
        WindowPicker.HitTest(zOrder, new Point(1850, 600), monitor) == new Rectangle(1800, 500, 120, 300));
}

Console.WriteLine("SecretScanner");
{
    // Words laid out 100 px apart so a box's X tells which word it covers.
    OcrLine Line(params string[] words) =>
        new(words.Select((w, i) => new OcrWord(w, new Rectangle(i * 100, 0, 90, 20))).ToList());
    List<Rectangle> Scan(params string[] words) => SecretScanner.Scan(new[] { Line(words) });
    bool Covers(List<Rectangle> boxes, int wordIndex) => boxes.Any(b => b.Contains(wordIndex * 100 + 45, 10));

    Check("email boxed", Covers(Scan("contact", "gregg@example.com"), 1));
    Check("ipv4 boxed", Covers(Scan("host", "203.0.113.30"), 1));
    Check("out-of-range dotted quad ignored", Scan("ver", "10.0.19041.0").Count == 0);
    Check("anthropic key boxed", Covers(Scan("sk-ant-api03-AbCdEfGhIjKlMnOpQrSt"), 0));
    Check("github token boxed", Covers(Scan("ghp_ABCDEFGHIJKLMNOPQRSTuvwx1234"), 0));
    Check("aws key id boxed", Covers(Scan("AKIAIOSFODNN7EXAMPLE"), 0));
    Check("jwt boxed", Covers(Scan("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.dozjgNryP4J3jVmNHl0w5N"), 0));

    var bearer = Scan("Authorization:", "Bearer", "abcdef0123456789ABCDEF");
    Check("bearer value boxed", Covers(bearer, 2));
    Check("bearer keyword left visible", !Covers(bearer, 0));

    var split = Scan("Password", "=", "hunter2x");
    Check("split key=value boxes the value", Covers(split, 2));
    Check("split key=value leaves the key", !Covers(split, 0));
    Check("joined key=value word boxed", Covers(Scan("DB_PASSWORD=s3cretValue"), 0));
    Check("connection string account key boxed",
        Covers(Scan("AccountName=x;AccountKey=Zm9vYmFyYmF6cXV4MTIzNDU2Nzg5MGFiY2RlZg=="), 0));
    Check("numeric usage counter not boxed", Scan("Tokens:", "1,234").Count == 0);
    Check("numeric password boxed", Covers(Scan("Password:", "12345678"), 1));
    Check("PIN boxed", Covers(Scan("PIN=4821"), 0));
    Check("word containing pin not boxed", Scan("Pinned:", "yes", "Spinning:", "true").Count == 0);
    Check("basic auth value boxed", Covers(Scan("Authorization:", "Basic", "dXNlcjpwYXNzd29yZDEyMw=="), 2));
    Check("basic plus a plain word not boxed", Scan("Basic", "Configuration").Count == 0);
    var longLine = Enumerable.Repeat("aaaa.aaaa.aaaa", 400).ToArray();
    Check("very long line scans without throwing", Scan(longLine) is not null);

    Check("high-entropy token boxed", Covers(Scan("key", "Q7x9Lm2Pz8Rt4Vb6Nc1Kd5Fg3Hj0Ws8Yq"), 1));
    Check("guid not boxed", Scan("tenant", "3f2504e0-4f89-11d3-9a0c-0305e82c3301").Count == 0);
    Check("url path not boxed", !SecretScanner.LooksLikeSecretToken("/docs/plans/2026-12-02-v2-features-design"));
    Check("long plain word not boxed", Scan("supercalifragilisticexpialidociousness").Count == 0);
    Check("ordinary sentence not boxed", Scan("The", "build", "passed", "in", "4.68", "seconds").Count == 0);
    Check("boxes are padded", Scan("a@b.co")[0] == new Rectangle(-SecretScanner.PaddingPx, -SecretScanner.PaddingPx,
        90 + 2 * SecretScanner.PaddingPx, 20 + 2 * SecretScanner.PaddingPx));
}

Console.WriteLine("LogoRenderer");
{
    using var logo = LogoRenderer.Render(32);
    Check("logo corner is transparent", logo.GetPixel(0, 0).A == 0);
    Check("logo tile is graphite", logo.GetPixel(16, 3).ToArgb() == LogoRenderer.Graphite.ToArgb());
    Check("logo bar center is black", logo.GetPixel(16, 16).ToArgb() == Color.Black.ToArgb());
    using var warn = LogoRenderer.Render(32, warning: true);
    Check("warning tile is red", warn.GetPixel(16, 3).ToArgb() == LogoRenderer.WarningTile.ToArgb());

    using var ms = new MemoryStream();
    WriteIco(ms, IcoSizes);
    var bytes = ms.ToArray();
    Check("ico header type is icon", BitConverter.ToUInt16(bytes, 2) == 1);
    Check("ico has every size", BitConverter.ToUInt16(bytes, 4) == IcoSizes.Length);
    int lastEntry = 6 + 16 * (IcoSizes.Length - 1);
    Check("256 px entry is written as 0", bytes[lastEntry] == 0);
    int lastOffset = BitConverter.ToInt32(bytes, lastEntry + 12);
    int lastLength = BitConverter.ToInt32(bytes, lastEntry + 8);
    Check("ico entries end exactly at end of file", lastOffset + lastLength == bytes.Length);
    Check("ico entry data is png", bytes[lastOffset + 1] == (byte)'P' && bytes[lastOffset + 2] == (byte)'N');
}

Console.WriteLine("SecretDetector (Windows OCR, end to end)");
{
    // Exercises the real OCR adapter: crop copy, scaling, BGRA buffer, coordinate mapping back.
    if (Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages() is null)
    {
        Console.WriteLine("  SKIP  no Windows OCR language installed");
    }
    else
    {
        using var page = new Bitmap(900, 200, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(page))
        using (var font = new Font("Consolas", 14f, GraphicsUnit.Pixel))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.DrawString("DB_HOST=localhost", font, Brushes.Black, 120, 60);
            g.DrawString("DB_PASSWORD=Tr0ub4dor3xyz", font, Brushes.Black, 120, 90);
        }
        // Crop offset from the page origin, so the mapping back to page pixels is really tested.
        var crop = new Rectangle(100, 40, 500, 100);
        var found = QuickSnip.Capture.SecretDetector.DetectAsync(page, crop).GetAwaiter().GetResult();
        Check("ocr scan ran", found is not null);
        var boxes = found ?? new List<Rectangle>();
        Check("ocr boxed exactly the password line", boxes.Count == 1);
        Check("ocr box sits on the password line in page pixels",
            boxes.Count == 1 && boxes[0].Top >= 80 && boxes[0].Top <= 95 && boxes[0].Left >= 110 && boxes[0].Left < 200);    }
}

Console.WriteLine("UpdateCheck");
{
    Check("tag v2.1.0", UpdateCheck.ParseTag("v2.1.0") == new Version(2, 1, 0));
    Check("tag without v", UpdateCheck.ParseTag("2.1.0") == new Version(2, 1, 0));
    Check("two-part tag", UpdateCheck.ParseTag("v3.0") == new Version(3, 0, 0));
    Check("prerelease tag ignored", UpdateCheck.ParseTag("v2.1.0-beta") is null);
    Check("four-part tag ignored", UpdateCheck.ParseTag("v2.1.0.4") is null);
    Check("junk tag ignored", UpdateCheck.ParseTag("latest") is null);
    Check("empty tag ignored", UpdateCheck.ParseTag("") is null && UpdateCheck.ParseTag(null) is null);
    Check("signed number ignored", UpdateCheck.ParseTag("v-1.2.3") is null && UpdateCheck.ParseTag("v+1.2.3") is null);
    Check("huge number ignored", UpdateCheck.ParseTag("v99999999.0.0") is null);

    Check("release json read",
        UpdateCheck.ParseLatestRelease("""{"tag_name":"v2.3.1","draft":false,"prerelease":false,"html_url":"https://evil.example"}""")
            == new Version(2, 3, 1));
    Check("prerelease json ignored", UpdateCheck.ParseLatestRelease("""{"tag_name":"v9.0.0","prerelease":true}""") is null);
    Check("draft json ignored", UpdateCheck.ParseLatestRelease("""{"tag_name":"v9.0.0","draft":true}""") is null);
    Check("missing tag ignored", UpdateCheck.ParseLatestRelease("""{"message":"Not Found"}""") is null);
    Check("non-string tag ignored", UpdateCheck.ParseLatestRelease("""{"tag_name":5}""") is null);
    Check("array body ignored", UpdateCheck.ParseLatestRelease("[]") is null);
    Check("lone surrogate tag ignored, not thrown",
        UpdateCheck.ParseLatestRelease("""{"tag_name":"\ud800"}""") is null);
    Check("current version is the csproj version", UpdateCheck.CurrentVersion.Major >= 2);
    Check("malformed body ignored", UpdateCheck.ParseLatestRelease("<html>rate limited</html>") is null);
    Check("deep nesting rejected, not thrown",
        UpdateCheck.ParseLatestRelease(new string('[', 100) + new string(']', 100)) is null);

    var current = new Version(2, 0, 0, 0); // assembly versions carry a revision part
    Check("newer minor is newer", UpdateCheck.IsNewer(new Version(2, 1, 0), current));
    Check("same version is not newer", !UpdateCheck.IsNewer(new Version(2, 0, 0), current));
    Check("older is not newer", !UpdateCheck.IsNewer(new Version(1, 9, 9), current));
    Check("revision part ignored", !UpdateCheck.IsNewer(new Version(2, 0, 0), new Version(2, 0, 0, 7)));
    Check("display form", UpdateCheck.Display(new Version(2, 1, 0, 0)) == "v2.1.0");
    Check("notify a new version", UpdateCheck.ShouldNotify(new Version(2, 1, 0), current, ""));
    Check("announce once", !UpdateCheck.ShouldNotify(new Version(2, 1, 0), current, "v2.1.0"));
    Check("announce the next one", UpdateCheck.ShouldNotify(new Version(2, 2, 0), current, "v2.1.0"));
    Check("never announce the running version", !UpdateCheck.ShouldNotify(new Version(2, 0, 0), current, ""));
}

Console.WriteLine("RunMarker");
{
    string dir = Path.Combine(Path.GetTempPath(), "qs-runmarker-" + Guid.NewGuid().ToString("N"));
    string marker = Path.Combine(dir, "running.marker");
    try
    {
        var t = new DateTime(2026, 12, 3, 8, 0, 0);
        Check("first run reports no unclean previous", RunMarker.Begin(marker, 11, t, "a.exe") is null);
        Check("marker exists while running", File.Exists(marker));

        string? prev = RunMarker.Begin(marker, 22, t, "b.exe");
        Check("leftover marker reports the previous run", prev is not null && prev.Contains("pid 11"));

        RunMarker.End(marker);
        Check("clean exit removes marker", !File.Exists(marker));
        Check("run after clean exit reports nothing", RunMarker.Begin(marker, 33, t, "c.exe") is null);
        RunMarker.End(marker);
        RunMarker.End(marker);
        Check("End on a missing marker does not throw", true);
    }
    finally
    {
        try { Directory.Delete(dir, true); } catch { }
    }
}

Console.WriteLine("HdrToneMap");
{
    static ushort Bits(double v) => BitConverter.HalfToUInt16Bits((Half)v);
    static double SrgbDecode(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    foreach (int white in new[] { 1000, 3000 })
    {
        byte[] t = HdrToneMap.BuildTable(white);
        double scale = white / 1000.0;
        // How DWM composes SDR content on an HDR desktop: linear sRGB scaled up to the SDR white level.
        int worst = 0;
        for (int g = 0; g <= 255; g++)
            worst = Math.Max(worst, Math.Abs(t[Bits(SrgbDecode(g / 255.0) * scale)] - g));
        Check($"white {white}: SDR grey ramp round-trips within 1 LSB (worst {worst})", worst <= 1);
        Check($"white {white}: SDR white maps to 255", t[Bits(scale)] == 255);
        Check($"white {white}: above white clips to 255", t[Bits(scale * 4)] == 255 && t[0x7BFF] == 255);
        Check($"white {white}: zero and negatives map to 0", t[0] == 0 && t[Bits(-0.5)] == 0 && t[0x8000] == 0);
        Check($"white {white}: NaN and infinities map to 0", t[0x7E00] == 0 && t[0x7C00] == 0 && t[0xFC00] == 0);
    }
    // 0x3400 is 0.25; sRGB(0.25) * 255 = 136.96.
    Check("known half pattern 0x3400 maps to 137 at 80 nits white", HdrToneMap.BuildTable(1000)[0x3400] == 137);
    Check("tables are cached per white level", ReferenceEquals(HdrToneMap.BuildTable(1000), HdrToneMap.BuildTable(1000)));

    Check("advanced color enabled is HDR", QuickSnip.Interop.DisplayConfig.IsHdr(0b0011));
    Check("wide color enforced is not HDR", !QuickSnip.Interop.DisplayConfig.IsHdr(0b0111));
    Check("supported but off is not HDR", !QuickSnip.Interop.DisplayConfig.IsHdr(0b0001));
    Check("force disabled is not HDR", !QuickSnip.Interop.DisplayConfig.IsHdr(0b1001));

    // Read-only query of this machine's monitors; printed, not asserted.
    var displays = QuickSnip.Interop.DisplayConfig.Query();
    if (displays is null)
        Console.WriteLine("  info  DisplayConfig query failed");
    else
        foreach (var (name, color) in displays)
            Console.WriteLine($"  info  {name}: {(color.IsHdr ? "HDR" : "SDR")}, SDR white level {color.SdrWhiteLevel}");
}

Console.WriteLine();
Console.WriteLine($"{passed} passed, {failed} failed");
Environment.Exit(failed == 0 ? 0 : 1);
