using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Archify.Net.CodeAnalysis;

// One captured .cs file. Lines end at CR, LF or CRLF (SourceRange's policy); Roslyn also breaks on U+0085, U+2028 and U+2029.
sealed partial class CSharpSource(string path, string text, SyntaxTree tree)
{
    [GeneratedRegex(@"\r\n?|\n")] private static partial Regex LineBreak();

    public string Path { get; } = path;
    public string Text { get; } = text;
    public SyntaxTree Tree { get; } = tree;
    public SyntaxNode Root { get; } = tree.GetRoot();
    readonly int[] lineStarts = [0, .. LineBreak().Matches(text).Select(m => m.Index + m.Length)];

    public (int Line, int Column) Point(int offset)
    {
        var at = Array.BinarySearch(lineStarts, offset);
        if (at < 0) at = ~at - 1;
        return (at + 1, offset - lineStarts[at] + 1);
    }

    public int LineCount => Text.Length == 0 ? 0 : lineStarts.Length - (Text[^1] is '\r' or '\n' ? 1 : 0);
}

// PORT-043: raw facts of a C# repository, after upstream's Java adapter (extract/java). One compilation over the captured sources and the
// framework assemblies: no restore, no MSBuild, no generators. NuGet types stay unresolved. `calls` (PORT-038) is read by `task --question`.
static class CSharpAdapter
{
    const int Revision = 2;   // 2: calls and methodDeclarations (PORT-038)

    static readonly string[] TestRoles = ["**/{Test,Tests}/**", "**/*.{Test,Tests,UnitTests,IntegrationTests}/**", "**/*{Test,Tests}.cs"];
    static readonly string[] GeneratedRoles = ["**/*.g.cs", "**/*.g.i.cs", "**/*.{D,d}esigner.cs", "**/*ModelSnapshot.cs"];

    static readonly CSharpParseOptions Options = new CSharpParseOptions(LanguageVersion.Latest, DocumentationMode.None,
        preprocessorSymbols: ["DEBUG", "TRACE", "NET", .. Enumerable.Range(5, 6).Select(v => $"NET{v}_0_OR_GREATER")])
        .WithFeatures([new("FileBasedProgram", "true")]);   // #:package and friends (dotnet run app.cs)

    // The SDK's implicit usings (Microsoft.NET.Sdk), so that framework extension methods bind in projects that rely on them.
    const string ImplicitUsings = "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; "
        + "global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;";

    static bool IsDefault(JsonNode? value, params string[] path) => JsonNode.DeepEquals(value, path.Aggregate((JsonNode?)Config.Defaults(), (node, key) => node?[key]));

    // Upstream's default include list names no .cs: it widens to them, as for C/C++; a custom list is kept. Build output is never source.
    static List<string> Files(string root, JsonObject config)
    {
        var scope = new JsonObject { ["exclude"] = new JsonArray([.. Ca.StringItems(config["exclude"]).Concat(["**/bin/**", "**/obj/**"])]) };
        return SourceInventory.ListFiles(root, scope, IsDefault(config["include"], "include") ? ["**/*.cs"] : Ca.StringItems(config["include"]))
            .FindAll(f => f.EndsWith(".cs", StringComparison.Ordinal));
    }

    // extract/shared/files.mjs hasDefaultAnalysisSources, for the one language the port reads itself: a look for one source file that stops
    // after 8,192 entries. Any doubt means no.
    public static bool HasDefaultSources(string root)
    {
        try
        {
            var exclude = Glob.Matcher([.. Ca.StringItems(Config.Defaults()["exclude"]), "**/bin/**", "**/obj/**"]);
            var remaining = 8192;
            var pending = new Stack<(DirectoryInfo Dir, string Rel)>([(new DirectoryInfo(SourceText.RealPath(root) ?? root), "")]);
            while (pending.TryPop(out var at))
                foreach (var entry in at.Dir.EnumerateFileSystemInfos())
                {
                    if (remaining-- == 0) return false;
                    if (entry.Name is ".git" or "node_modules" || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    var rel = at.Rel.Length > 0 ? $"{at.Rel}/{entry.Name}" : entry.Name;
                    if (entry is DirectoryInfo dir) { if (!exclude($"{rel}/")) pending.Push((dir, rel)); }
                    else if (rel.EndsWith(".cs", StringComparison.Ordinal) && !exclude(rel)) return true;
                }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return false;
    }

    // Null when the tree has no C# sources.
    public static JsonObject? Extract(string root, JsonObject config)
    {
        root = SourceText.RealPath(root) ?? root;
        var paths = Files(root, config);
        if (paths.Count == 0) return null;
        // Read one by one: a parallel query would wrap the diagnostic in an AggregateException.
        var units = paths.Select(path =>
        {
            var read = SourceText.ReadInside(root, path);
            if (read.Status != "ok") throw Ca.Fail("extract/source-changed", $"A source file could not be read: {read.Reason}.", new JsonObject { ["file"] = path }, null,
                "stop concurrent source changes and retry analysis");
            return (path, text: read.Text!);
        }).ToList().AsParallel().AsOrdered().Select(source =>
        {
            var (path, text) = source;
            // A byte order mark stays in the captured text, as for every other language; Roslyn gets a space in its place, so offsets agree.
            return new CSharpSource(path, text, CSharpSyntaxTree.ParseText(text is ['\uFEFF', ..] ? " " + text[1..] : text, Options, path));
        }).ToList();
        var errors = new Dictionary<string, string>();
        foreach (var unit in units)
            if (unit.Tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error) is { } error)
                errors[unit.Path] = $"line {unit.Point(error.Location.SourceSpan.Start).Line}: {error.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}";

        var compilation = CSharpCompilation.Create("facts", units.Select(u => u.Tree).Append(CSharpSyntaxTree.ParseText(ImplicitUsings, Options)), FrameworkReferences(),
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, allowUnsafe: true));
        var scope = new Scope(units, compilation);
        var parsed = units.FindAll(u => !errors.ContainsKey(u.Path));
        var records = parsed.AsParallel().AsOrdered().SelectMany(scope.Dependencies).ToList();
        var measured = parsed.AsParallel().AsOrdered().Select(unit => (unit, functions: CSharpFunctions.Measure(unit))).ToList();
        var calls = new CSharpCalls(compilation, measured);

        var isTest = Glob.Matcher(Ca.StringItems(config["roles"]?["test"]).Concat(IsDefault(config["roles"]?["test"], "roles", "test") ? TestRoles : []));
        var ownGenerated = IsDefault(config["roles"]?["generated"], "roles", "generated");
        var isGenerated = Glob.Matcher(Ca.StringItems(config["roles"]?["generated"]).Concat(ownGenerated ? GeneratedRoles : []));
        var facts = new JsonObject
        {
            ["schema_version"] = 1,
            ["callModel"] = "csharp-source-v1",
            ["repository"] = DescribeRepository(root),
            ["files"] = new JsonArray([.. units.Select(u => (JsonNode?)new JsonObject
            {
                ["path"] = u.Path, ["sourceText"] = u.Text, ["loc"] = u.LineCount,
                ["role"] = isTest(u.Path) ? "test" : isGenerated(u.Path) || ownGenerated && Scope.HasGeneratedHeader(u) ? "generated" : "source",
            })]),
            ["packageMarkers"] = new JsonArray(),   // modules group by directory depth (plan, decided 2)
            ["imports"] = new JsonArray([.. records.Select(r => (JsonNode?)r.Record)]),
            ["symbols"] = new JsonArray(),
            ["methodDeclarations"] = new JsonArray([.. measured.SelectMany(m => m.functions.Declarations)]),
            ["functions"] = new JsonArray([.. measured.SelectMany(m => m.functions.Functions)]),
            ["calls"] = new JsonArray([.. measured.AsParallel().AsOrdered().SelectMany(m => calls.Of(m.unit, m.functions))]),
        };
        if (errors.Count > 0) facts["parse_errors"] = new JsonArray([.. units.Where(u => errors.ContainsKey(u.Path)).Select(u => (JsonNode?)new JsonObject { ["path"] = u.Path, ["message"] = errors[u.Path] })]);
        facts["unresolved"] = new JsonObject
        {
            ["external"] = records.Count(r => r.Reason == "external"), ["outside"] = 0, ["unknown"] = records.Count(r => r.Reason == "unknown"), ["opaque"] = 0,
        };
        return facts;
    }

    // ponytail: the running process's framework. A single-file app has no assembly files: framework extension methods then stay unbound.
    static IEnumerable<MetadataReference> FrameworkReferences() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(file => Path.GetFileName(file) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal)
                || name is "mscorlib.dll" or "netstandard.dll" or "Microsoft.CSharp.dll") && File.Exists(file))
            .Select(file => MetadataReference.CreateFromFile(file));

    // extract/shared/git.mjs describeRepository: HEAD is context only, the working tree is what was read.
    static JsonObject DescribeRepository(string root)
    {
        string? Git(params string[] args) => new GitRunner().Run(root, args, 1024 * 1024) is { Error: null, Status: 0 } run ? Js.Trim(run.Text) : null;
        var top = Git("rev-parse", "--show-toplevel");
        var head = top is null ? null : Git("rev-parse", "HEAD");
        var url = top is null ? null : Git("remote", "get-url", "origin");
        var version = typeof(CSharpCompilation).Assembly.GetName().Version!;
        return new JsonObject
        {
            ["revision"] = null,
            ["baseRevision"] = head is { Length: 40 } && head.All(char.IsAsciiHexDigitLower) ? head : null,
            ["sourceKind"] = "working-tree",
            ["root"] = string.IsNullOrEmpty(top) ? "." : Path.GetRelativePath(SourceText.RealPath(top) ?? top, root).Replace('\\', '/'),
            // The credential in https://user:token@host/... must not land in any artifact.
            ["url"] = string.IsNullOrEmpty(url) ? null : Regex.Replace(url, @"^([a-z][a-z0-9+.-]*://)[^/@\s]+@", "$1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            ["language"] = "csharp", ["adapter"] = $"roslyn@{version.ToString(3)}", ["adapterRevision"] = Revision,
        };
    }

    // What the analyzed sources declare, and the type dependencies of one file.
    sealed class Scope
    {
        readonly CSharpCompilation compilation;
        readonly HashSet<string> typeNames = [], namespaces = [], enclosingNamespaces = [];
        readonly HashSet<string> generated;

        public Scope(List<CSharpSource> units, CSharpCompilation compilation)
        {
            this.compilation = compilation;
            generated = [.. units.Where(HasGeneratedHeader).Select(u => u.Path)];
            foreach (var node in units.SelectMany(u => u.Root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)))
            {
                if (node is BaseTypeDeclarationSyntax type) typeNames.Add(type.Identifier.ValueText);
                else if (node is DelegateDeclarationSyntax @delegate) typeNames.Add(@delegate.Identifier.ValueText);
                else if (node is BaseNamespaceDeclarationSyntax ns)
                {
                    var parts = ns.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>().Reverse().SelectMany(n => n.Name.ToString().Split('.')).Select(p => p.Trim()).ToArray();
                    namespaces.Add(string.Join('.', parts));
                    for (var i = 1; i <= parts.Length; i++) enclosingNamespaces.Add(string.Join('.', parts[..i]));
                }
            }
        }

        public static bool HasGeneratedHeader(CSharpSource unit) =>
            unit.Root.GetLeadingTrivia().Any(t => t.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia && t.ToString() is var text
                && (text.Contains("<auto-generated", StringComparison.OrdinalIgnoreCase) || text.Contains("<autogenerated", StringComparison.OrdinalIgnoreCase)));

        public List<(JsonObject Record, string? Reason)> Dependencies(CSharpSource unit)
        {
            var model = compilation.GetSemanticModel(unit.Tree);
            var entries = new HashSet<(int Line, string Specifier, string? To, string? Reason)>();
            foreach (var node in unit.Root.DescendantNodes())
            {
                if (node is UsingDirectiveSyntax { Alias: null, Name: { } name } directive && directive.StaticKeyword.RawKind == 0)
                {
                    var target = model.GetSymbolInfo(name).Symbol is INamespaceSymbol bound ? bound.ToDisplayString() : name.ToString().Replace("global::", "");
                    // The type references carry the dependency on a namespace of the tree.
                    if (enclosingNamespaces.Contains(target)) continue;
                    var inProject = target.Select((c, i) => (c, i)).Any(p => p.c == '.' && namespaces.Contains(target[..p.i]));
                    entries.Add((unit.Point(directive.SpanStart).Line, target, null, inProject ? "unknown" : "external"));
                }
                else if (node is SimpleNameSyntax { IsVar: false, Identifier.IsMissing: false } simple)
                {
                    var info = model.GetSymbolInfo(simple);
                    var line = unit.Point(simple.SpanStart).Line;
                    if ((info.Symbol ?? Only(info.CandidateSymbols.Where(c => info.CandidateReason != CandidateReason.NotAnAttributeType && TypeOf(c) is { } t && FilesOf(t).Count > 0))) is { } symbol)
                    {
                        if ((TypeOf(symbol) ?? ImportedStatic(simple, symbol)) is not { } type || FilesOf(type) is not { Count: > 0 } files || files.Contains(unit.Path)) continue;
                        var to = files.Count == 1 ? files[0] : PartOf(type, files);
                        entries.Add((line, type.ToDisplayString(FullName), to, to is null ? "unknown" : null));
                    }
                    else if (typeNames.Contains(Written(simple)) && SyntaxFacts.IsInTypeOnlyContext(simple)) entries.Add((line, simple.Identifier.ValueText, null, "unknown"));
                }
            }
            var sorted = entries.ToList();
            Js.Sort(sorted, (a, b) => a.Line != b.Line ? a.Line - b.Line : Ca.CompareText(a.Specifier, b.Specifier) is var c and not 0 ? c : Ca.CompareText(a.To ?? "", b.To ?? ""));
            return [.. sorted.Select(e =>
            {
                var record = new JsonObject { ["from"] = unit.Path, ["specifier"] = e.Specifier, ["kind"] = "static", ["line"] = e.Line, ["resolved"] = e.To is not null };
                if (e.To is not null) record["to"] = e.To;
                return (record, e.Reason);
            })];
        }

        static readonly SymbolDisplayFormat FullName = new(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

        // [Test] can only mean TestAttribute (or an attribute class of exactly that name, which nobody writes): a class Test is no match.
        static string Written(SimpleNameSyntax name) =>
            name.FirstAncestorOrSelf<AttributeSyntax>() is { } attribute && attribute.Name.Span.End == name.Span.End && !name.Identifier.ValueText.EndsWith("Attribute", StringComparison.Ordinal)
                ? name.Identifier.ValueText + "Attribute" : name.Identifier.ValueText;

        static ISymbol? Only(IEnumerable<ISymbol> candidates) => candidates.Take(2).ToList() is [var one] ? one : null;

        // The type a name stands for: itself, an attribute's constructor, or the class that declares an extension member.
        static INamedTypeSymbol? TypeOf(ISymbol symbol)
        {
            var type = symbol switch
            {
                INamedTypeSymbol named => named,
                IMethodSymbol { MethodKind: MethodKind.Constructor } constructor => constructor.ContainingType,
                IMethodSymbol method when (method.ReducedFrom ?? method).IsExtensionMethod => method.ContainingType,
                _ => null,
            };
            while (type is { Name: "" }) type = type.ContainingType;   // a C# 14 extension block
            return type?.OriginalDefinition;
        }

        // An unqualified static member of another type: `using static`, which may be a global one in another file.
        static INamedTypeSymbol? ImportedStatic(SimpleNameSyntax name, ISymbol symbol) =>
            symbol is { IsStatic: true, Kind: SymbolKind.Method or SymbolKind.Field or SymbolKind.Property or SymbolKind.Event }
                && !(name.Parent is MemberAccessExpressionSyntax access && access.Name == name) ? symbol.ContainingType?.OriginalDefinition : null;

        static List<string> FilesOf(INamedTypeSymbol type) =>
            [.. type.DeclaringSyntaxReferences.Select(r => r.SyntaxTree.FilePath).Where(f => f.Length > 0).Distinct().Order(StringComparer.Ordinal)];

        // One file for a partial type: an edge to every part would invent cycles. Null when the parts are not partial: the same full name
        // declared twice, for example in two projects.
        string? PartOf(INamedTypeSymbol type, List<string> files) =>
            type.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is not TypeDeclarationSyntax declaration || !declaration.Modifiers.Any(SyntaxKind.PartialKeyword)) ? null
            : files.Find(f => Path.GetFileName(f) == $"{type.Name}.cs") ?? files.Find(f => !generated.Contains(f)) ?? files[0];
    }
}
