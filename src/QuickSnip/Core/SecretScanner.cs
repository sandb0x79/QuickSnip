using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;

namespace QuickSnip.Core;

/// <summary>One OCR word: its text and its pixel rectangle in the scanned image.</summary>
public sealed record OcrWord(string Text, Rectangle Bounds);

/// <summary>One OCR line, words in reading order.</summary>
public sealed record OcrLine(IReadOnlyList<OcrWord> Words);

/// <summary>
/// Finds text in OCR output that looks like a secret or personal identifier and returns the pixel
/// rectangles to black out. Best effort by nature (OCR misreads, novel key formats); the user sees
/// and can adjust every box before committing.
/// </summary>
public static class SecretScanner
{
    public const int PaddingPx = 2;

    // Declared before the patterns: static fields initialize in text order, and a zero timeout throws.
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);

    // Where a pattern names a group "v", only that part is boxed (the value, not "Password:").
    private static readonly Regex[] Patterns =
    {
        // Email addresses.
        new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.Compiled, MatchTimeout),
        // IPv4 with every octet 0 to 255.
        new(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b", RegexOptions.Compiled, MatchTimeout),
        // Vendor key prefixes: OpenAI/Anthropic, GitHub, GitLab, Slack, AWS, Google.
        new(@"\b(?:sk-(?:ant-)?[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}"
            + @"|glpat-[A-Za-z0-9_-]{16,}|xox[abprs]-[A-Za-z0-9-]{10,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{30,})",
            RegexOptions.Compiled, MatchTimeout),
        // JSON Web Tokens.
        new(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.Compiled, MatchTimeout),
        // Authorization headers.
        new(@"(?i)\bbearer\s+(?<v>[A-Za-z0-9\-._~+/]{16,}=*)", RegexOptions.Compiled, MatchTimeout),
        // PEM private key headers (the base64 body lines are caught by the entropy rule).
        new(@"-----BEGIN [A-Z ]*PRIVATE KEY-----", RegexOptions.Compiled, MatchTimeout),
        // key = value / key: value where the key names a secret. No \b in front: env names like
        // DB_PASSWORD put an underscore (a word character) before the key. Passwords and PINs
        // may be all digits, so those keys take any value of 4+ characters.
        new(@"(?i)(?<![A-Za-z])(?:pass(?:word|wd|code)?|pwd|pin|secret|client[_\s-]?secret)"
            + @"[""']?\s*[:=]\s*(?<v>\S{4,})", RegexOptions.Compiled, MatchTimeout),
        // The softer keys need a letter in the value, so usage counters like "Tokens: 1,234" stay.
        new(@"(?i)(?<![A-Za-z])(?:token|api[_\s-]?key|access[_\s-]?key"
            + @"|connection[_\s-]?string|shared[_\s-]?access[_\s-]?key|account[_\s-]?key|private[_\s-]?key)"
            + @"[""']?\s*[:=]\s*(?<v>(?=\S*[A-Za-z])\S{4,})", RegexOptions.Compiled, MatchTimeout),
        // Basic auth headers; the value needs a digit or base64 symbol so "Basic Configuration" stays.
        new(@"(?i)\bbasic\s+(?<v>(?=\S*[0-9+/=])[A-Za-z0-9+/]{12,}=*)", RegexOptions.Compiled, MatchTimeout),
    };

    private static readonly Regex LongToken = new(@"[A-Za-z0-9+/_=\-]{32,}", RegexOptions.Compiled, MatchTimeout);

    private static readonly Regex Guid = new(
        @"^\{?[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}?$", RegexOptions.Compiled, MatchTimeout);

    public static List<Rectangle> Scan(IEnumerable<OcrLine> lines)
    {
        var boxes = new List<Rectangle>();
        foreach (var line in lines)
        {
            if (line.Words.Count == 0)
                continue;
            var (text, spans) = Join(line);
            foreach (var pattern in Patterns)
            {
                try
                {
                    foreach (Match m in pattern.Matches(text))
                    {
                        var g = m.Groups["v"];
                        var (start, length) = g.Success ? (g.Index, g.Length) : (m.Index, m.Length);
                        AddCovered(boxes, line, spans, start, length);
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    // A pathological line costs one pattern on that line, not the whole scan.
                    Logger.Log($"Secret scan: pattern timed out on a {text.Length}-char line.");
                }
            }
            try
            {
                foreach (Match m in LongToken.Matches(text))
                {
                    if (LooksLikeSecretToken(m.Value))
                        AddCovered(boxes, line, spans, m.Index, m.Length);
                }
            }
            catch (RegexMatchTimeoutException)
            {
                Logger.Log($"Secret scan: token pattern timed out on a {text.Length}-char line.");
            }
        }
        return boxes.Distinct().ToList();
    }

    /// <summary>
    /// A long run that mixes letters and digits with high character entropy. GUIDs (tenant and
    /// object IDs) and URLs or paths are excluded: they are everywhere and not secrets.
    /// </summary>
    public static bool LooksLikeSecretToken(string token)
    {
        if (token.Length < 32 || Guid.IsMatch(token))
            return false;
        if (token.StartsWith('/') || token.Count(c => c == '/') * 8 > token.Length)
            return false;
        bool letter = token.Any(char.IsAsciiLetter);
        bool digit = token.Any(char.IsAsciiDigit);
        return letter && digit && ShannonEntropy(token) >= 3.5;
    }

    public static double ShannonEntropy(string s)
    {
        if (s.Length == 0)
            return 0;
        double entropy = 0;
        foreach (var group in s.GroupBy(c => c))
        {
            double p = (double)group.Count() / s.Length;
            entropy -= p * Math.Log2(p);
        }
        return entropy;
    }

    /// <summary>Words joined by single spaces, with each word's [start, end) span in the joined text.</summary>
    private static (string Text, (int Start, int End)[] Spans) Join(OcrLine line)
    {
        var sb = new StringBuilder();
        var spans = new (int, int)[line.Words.Count];
        for (int i = 0; i < line.Words.Count; i++)
        {
            if (i > 0)
                sb.Append(' ');
            int start = sb.Length;
            sb.Append(line.Words[i].Text);
            spans[i] = (start, sb.Length);
        }
        return (sb.ToString(), spans);
    }

    /// <summary>Boxes every word the character range touches, as one padded rectangle per line.</summary>
    private static void AddCovered(List<Rectangle> boxes, OcrLine line, (int Start, int End)[] spans, int start, int length)
    {
        int end = start + length;
        Rectangle? union = null;
        for (int i = 0; i < spans.Length; i++)
        {
            if (spans[i].End <= start || spans[i].Start >= end)
                continue;
            var b = line.Words[i].Bounds;
            union = union is { } u ? Rectangle.Union(u, b) : b;
        }
        if (union is { } r)
        {
            r.Inflate(PaddingPx, PaddingPx);
            boxes.Add(r);
        }
    }
}
