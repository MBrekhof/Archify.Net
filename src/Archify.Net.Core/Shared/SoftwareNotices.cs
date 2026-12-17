using System.Text.Json.Nodes;

namespace Archify.Net.Shared;

// renderers/shared/software-notices.mjs (v3.3.5): the licence and notice texts that every rendered page carries as
// `<script type="application/json" id="archify-software-notices">`, one JSON string.
public static class SoftwareNotices
{
    // Upstream's order.
    internal static readonly string[] Files = ["NOTICE", "LICENSE", "LICENSE-MIT", "THIRD_PARTY_NOTICES.md"];

    // `${name}\n${content.trimEnd()}` per file, joined by a blank line.
    internal static string Text(Func<string, string> read) =>
        string.Join("\n\n", Files.Select(name => name + "\n" + Js.TrimEnd(read(name))));

    // JSON keeps the exact notice text; `<` is escaped so the text cannot close the script element.
    internal static string Script(string notices) =>
        "<script type=\"application/json\" id=\"archify-software-notices\">"
        + Js.Stringify(JsonValue.Create(notices)).Replace("<", "\\u003c") + "</script>";

    // The port's four files (repo root), not upstream's: a stated deviation (PORT-034).
    static readonly Lazy<string> Embedded = new(() => Script(Text(name => Resources.Text($"notices/{name}"))));

    // Test seam (PORT-034): each test assembly sets it to upstream's block (FromDirectory) so that the goldens, receipt
    // byte counts and hashes stay Node's output. Null in every real run.
    internal static string? Override;

    internal static string FromDirectory(string directory) =>
        Script(Text(name => File.ReadAllText(Path.Combine(directory, name))));

    // Public for the CLI: the contact sheet carries the block too (bin/visual-check-observation.mjs:124).
    public static string Html => Override ?? Embedded.Value;

    // cli.mjs loadDiagram: `template.replace('</head>', `${softwareNoticesHtml}\n</head>`)`, the first `</head>` only.
    // The notice files hold no `$`, so JS's replacement patterns never apply (SoftwareNoticesTests pins that).
    internal static string InTemplate(string template, string html) =>
        Js.ReplaceFirst(template, "</head>", _ => html + "\n</head>");
}
