using System.Text;

namespace Archify.Net.CodeAnalysis;

// `new URL(value, base)` for what a lint report holds (import/sarif.mjs, lib/external.mjs repoPath): file: URLs after the WHATWG
// file states, http(s) with the same path rules, and other schemes ("C:/x", "urn:…") kept as text. Null where `new URL` throws.
// ponytail: an http(s) host is lower-cased only (no IDNA, IPv4 or percent-decoding); Core's RepositoryLocation has that parser.
internal sealed record FileUrl(string Scheme, string Host, List<string> Path, string? Opaque, string? Query, string? Fragment)
{
    public string PathName => Opaque ?? "/" + string.Join("/", Path);
    // URL.hostname, URL.search and URL.hash: an empty query or fragment reads "".
    public bool HasSearch => !string.IsNullOrEmpty(Query);
    public bool HasHash => !string.IsNullOrEmpty(Fragment);
    public string Href => $"{Scheme}:{(Scheme is "file" or "http" or "https" ? "//" + Host : "")}{PathName}{(Query is null ? "" : "?" + Query)}{(Fragment is null ? "" : "#" + Fragment)}";

    public static FileUrl? Parse(string input, string? baseHref = null)
    {
        var text = new string([.. input.Trim([.. Enumerable.Range(0, 33).Select(c => (char)c)]).Where(c => c is not ('\t' or '\n' or '\r'))]);
        string? fragment = null, query = null;
        if (text.IndexOf('#') is >= 0 and var hash) { fragment = Encode(text[(hash + 1)..], " \"<>`"); text = text[..hash]; }
        var scheme = SchemeOf(text);
        var rest = scheme is null ? text : text[(scheme.Length + 1)..];
        scheme = scheme?.ToLowerInvariant();
        FileUrl? parent = null;
        if (scheme is null or "file")
        {
            parent = baseHref is null ? null : Parse(baseHref);
            if (scheme is null && parent is null || scheme is null && parent!.Opaque is not null && (text.Length > 0 || fragment is null)) return null;
            if (scheme is not null && parent?.Scheme != "file") parent = null;
        }
        var special = (scheme ?? parent!.Scheme) is "file" or "http" or "https";
        if (rest.IndexOf('?') is >= 0 and var mark) { query = Encode(rest[(mark + 1)..], special ? " \"#<>'" : " \"#<>"); rest = rest[..mark]; }
        scheme ??= parent!.Scheme;
        if (special) rest = rest.Replace('\\', '/');
        // "C:/x" has a path a relative reference resolves against; "urn:x" and "git://host/x" stay as written.
        else if (parent is null && (!rest.StartsWith('/') || rest.StartsWith("//", StringComparison.Ordinal))) return new(scheme, "", [], Encode(rest, ""), query, fragment);

        var file = scheme == "file";
        var host = parent?.Host ?? "";
        List<string> path = [];
        if (rest.StartsWith("//", StringComparison.Ordinal) || special && !file && parent is null)
        {
            var authority = file ? rest[2..] : rest.TrimStart('/');
            var slash = authority.IndexOf('/');
            var name = slash < 0 ? authority : authority[..slash];
            if (file && IsDriveLetter(name)) { host = ""; rest = "/" + authority; }
            else
            {
                host = HostOf(scheme, name);
                if (!file && host.Length == 0) return null;
                rest = slash < 0 ? "/" : authority[slash..];
            }
        }
        else if (rest.StartsWith('/'))
        {
            // The file slash state: an absolute path keeps the base's drive unless it names its own.
            if (file && parent?.Path is [var drive, ..] && IsNormalizedDrive(drive) && !StartsWithDrive(rest[1..])) path.Add(drive);
        }
        else if (parent is not null)
        {
            if (rest.Length == 0) return parent with { Query = query ?? parent.Query, Fragment = fragment };
            if (!(file && StartsWithDrive(rest))) { path.AddRange(parent.Path); Shorten(path, file); }
        }
        AddSegments(path, rest.StartsWith('/') ? rest[1..] : rest, file);
        return new(scheme, host, path, null, query, fragment);
    }

    static string? SchemeOf(string text)
    {
        var colon = text.IndexOf(':');
        return colon > 0 && char.IsAsciiLetter(text[0]) && text[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.') ? text[..colon] : null;
    }

    static void AddSegments(List<string> path, string rest, bool file)
    {
        var segments = rest.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var (segment, last) = (segments[i], i == segments.Length - 1);
            var dots = segment.Replace("%2e", ".", StringComparison.OrdinalIgnoreCase);
            if (dots == "..") { Shorten(path, file); if (last) path.Add(""); }
            else if (dots == ".") { if (last) path.Add(""); }
            else path.Add(file && path.Count == 0 && IsDriveLetter(segment) ? segment[0] + ":" : Encode(segment, " \"#<>?^`{}"));
        }
    }

    static void Shorten(List<string> path, bool file)
    {
        if (path.Count == 0 || file && path.Count == 1 && IsNormalizedDrive(path[0])) return;
        path.RemoveAt(path.Count - 1);
    }

    static string HostOf(string scheme, string authority)
    {
        var at = authority.LastIndexOf('@') + 1;
        var host = authority[at..].ToLowerInvariant();
        if (scheme == "file") return host == "localhost" ? "" : host;
        foreach (var (name, port) in new[] { ("http", ":80"), ("https", ":443") }) if (scheme == name && host.EndsWith(port, StringComparison.Ordinal)) host = host[..^port.Length];
        return authority[..at] + host;
    }

    static bool IsDriveLetter(string s) => s.Length == 2 && char.IsAsciiLetter(s[0]) && s[1] is ':' or '|';
    static bool IsNormalizedDrive(string s) => s.Length == 2 && char.IsAsciiLetter(s[0]) && s[1] == ':';
    static bool StartsWithDrive(string s) => s.Length >= 2 && IsDriveLetter(s[..2]) && (s.Length == 2 || s[2] == '/');

    // UTF-8 percent-encode: controls, everything past 0x7E, and the set's own characters; an existing escape stays.
    static string Encode(string s, string set)
    {
        var output = new StringBuilder(s.Length);
        foreach (var rune in s.EnumerateRunes())
        {
            if (rune.Value is >= 0x20 and <= 0x7E && !set.Contains((char)rune.Value)) { output.Append((char)rune.Value); continue; }
            foreach (var b in Encoding.UTF8.GetBytes(rune.ToString())) output.Append('%').Append(b.ToString("X2"));
        }
        return output.ToString();
    }
}
