using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// lib/evidence.mjs readInside and decodeSource, core/source-decoding.mjs, core/typescript-text.mjs: a repository file's text as
// the extractor that captured it decoded it, read from inside the analysis root only.
internal static partial class SourceText
{
    static SourceText() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    // Status: ok | missing | unverifiable. BomText: the file's text with the UTF-8 signature that its decoder dropped, when that is all it changed.
    internal sealed record Read(string Status, string? Text = null, string? ByteSha256 = null, string? Reason = null, string? BomText = null)
    {
        string[]? lines;
        string? sha;
        public string[] Lines => lines ??= SplitLines(Text!);
        public string TextSha256 => sha ??= Ca.Sha256(Text!);
        // lib/evidence.mjs matchesSourceTextHash: a tool may have hashed the text with its signature.
        public bool MatchesText(string hash) => TextSha256 == hash || BomText is not null && Ca.Sha256(BomText) == hash;
    }

    // text.split(/\r\n|\r|\n/)
    public static string[] SplitLines(string text) => text.Split(["\r\n", "\r", "\n"], StringSplitOptions.None);

    // `root` is a real path.
    public static Read ReadInside(string root, string rel)
    {
        if (rel.Length == 0 || Path.IsPathRooted(rel) || rel.Split('/', '\\').Contains("..")) return new("unverifiable", Reason: "path is not a plain repository-relative path");
        var target = Path.GetFullPath(rel, root);
        if (!Path.Exists(target)) return new("missing", Reason: "file no longer exists");
        string? real;
        try { real = RealPath(target); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { real = null; }
        if (real is null) return new("unverifiable", Reason: "file cannot be resolved");
        if (!IsInside(root, real)) return new("unverifiable", Reason: "file resolves outside the analysis root");
        try
        {
            if (!File.Exists(real)) return new("missing", Reason: "path is no longer a file");
            var bytes = File.ReadAllBytes(real);
            var text = Decode(bytes, rel);
            var raw = bytes is [0xef, 0xbb, 0xbf, ..] ? Encoding.UTF8.GetString(bytes) : null;
            return new("ok", text, Convert.ToHexStringLower(SHA256.HashData(bytes)), BomText: raw is not null && raw.AsSpan(1).SequenceEqual(text) ? raw : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // ponytail: Node prints error.code (EACCES, EBUSY); .NET has no such code here.
            return new("unverifiable", Reason: $"file cannot be read ({(error is UnauthorizedAccessException ? "EACCES" : error.Message)})");
        }
    }

    static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    // fs.realpathSync (the JS one): every link resolved, 8.3 names and case left alone. Null when the path does not exist.
    public static string? RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full) ?? "";
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Join(current, part);
            if (!Path.Exists(current)) return null;
            if (new FileInfo(current).ResolveLinkTarget(returnFinalTarget: true) is { } target) current = target.FullName;
        }
        return Path.Exists(current) ? Path.TrimEndingDirectorySeparator(current) : null;
    }

    [GeneratedRegex(@"\.(?:[mc]?[jt]s|[jt]sx)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex TypeScriptFile();
    [GeneratedRegex(@"\.pyi?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex PythonFile();
    [GeneratedRegex(@"^[ \t\f]*#.*?coding[:=][ \t]*([-A-Za-z0-9_.]+)")] private static partial Regex Cookie();
    [GeneratedRegex(@"^[ \t\f]*(?:#.*)?\z")] private static partial Regex BlankOrComment();
    [GeneratedRegex(@"[-\s.]")] private static partial Regex Separators();
    [GeneratedRegex(@"^(?:latin_1|iso_8859_1|iso_latin_1)_")] private static partial Regex PrefixedLatin1();

    public static string Decode(byte[] bytes, string file)
    {
        if (TypeScriptFile().IsMatch(file))
        {
            if (bytes is [0xff, 0xfe, ..]) return Encoding.Unicode.GetString(bytes, 2, (bytes.Length - 2) & ~1);
            if (bytes is [0xfe, 0xff, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, (bytes.Length - 2) & ~1);
            return Encoding.UTF8.GetString(bytes);
        }
        if (file.EndsWith(".kt", StringComparison.Ordinal)) return DecodeKotlin(bytes);
        return PythonFile().IsMatch(file) ? DecodePython(bytes) : Encoding.UTF8.GetString(bytes);
    }

    // decodeKotlinSource: valid UTF-8 loses its signature; malformed input stays as it reads, signature included, as evidence.
    static string DecodeKotlin(byte[] bytes) =>
        Encoding.UTF8.GetString(bytes is [0xef, 0xbb, 0xbf, ..] && System.Text.Unicode.Utf8.IsValid(bytes) ? bytes[3..] : bytes);

    static readonly HashSet<string> Latin1 = ["latin_1", "latin1", "latin", "l1", "iso_8859_1", "iso8859_1", "8859", "cp819", "iso_latin_1", "iso_ir_100", "csisolatin1"];
    static readonly HashSet<string> Cp1252 = ["cp1252", "windows_1252", "1252"];
    static readonly HashSet<string> Utf8 = ["utf_8", "utf8", "utf_8_sig"];
    const string Cp1252High = "\u20ac\ufffd\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0160\u2039\u0152\ufffd\u017d\ufffd\ufffd\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u02dc\u2122\u0161\u203a\u0153\ufffd\u017e\u0178";

    // tokenize.detect_encoding: a UTF-8 signature is dropped, then a PEP 263 cookie in the first two lines names the encoding.
    static string DecodePython(byte[] bytes)
    {
        if (bytes is [0xef, 0xbb, 0xbf, ..]) bytes = bytes[3..];
        string? declared = null;
        foreach (var line in SplitLines(Encoding.Latin1.GetString(bytes)).Take(2))
        {
            if (Cookie().Match(line) is { Success: true } match) { declared = match.Groups[1].Value.ToLowerInvariant(); break; }
            if (!BlankOrComment().IsMatch(line)) break;
        }
        // TextDecoder('utf-8') drops one more signature; Buffer.toString does not.
        string AsUtf8() => Encoding.UTF8.GetString(bytes is [0xef, 0xbb, 0xbf, ..] ? bytes[3..] : bytes);
        if (declared is null) return AsUtf8();
        var name = Separators().Replace(declared, "_");
        if (Latin1.Contains(name) || PrefixedLatin1().IsMatch(name)) return Encoding.Latin1.GetString(bytes);
        if (Cp1252.Contains(name)) return string.Concat(bytes.Select(b => b is >= 0x80 and < 0xa0 ? Cp1252High[b - 0x80] : (char)b));
        if (Utf8.Contains(declared.Replace('-', '_'))) return AsUtf8();
        // ponytail: .NET's code-page names stand in for TextDecoder's label table; an unknown name reads as UTF-8 in both.
        try { return Encoding.GetEncoding(declared.Replace('_', '-')).GetString(bytes); }
        catch (ArgumentException) { return Encoding.UTF8.GetString(bytes); }
    }
}
