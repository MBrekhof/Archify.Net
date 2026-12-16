using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// A shorthand row: its pipe-separated cells, already split by the parser, and its 1-based source line.
internal sealed record ShorthandRow(IReadOnlyList<string> Cells, int Line);

// compileExplainerDiagram's options. Locale null is Decision 3's default `en` (upstream: zh-CN): a workflow's branch lanes
// read "分支 N" only on a zh page. SourcePath, PanelId and Pointer place the diagnostics on the explainer block.
internal sealed record ShorthandOptions(string? Title, string? Id, int Line = 1, string Quality = "showcase", string? Locale = null,
    string? SourcePath = null, string? PanelId = null, string Pointer = "/");

// Where a compiled spec came from (diagrams.mjs shorthandLocations): native pointer → author line, the directive line, and the
// spec's JSON text when it was compiled (an edited spec no longer matches).
internal sealed record ShorthandLocation(Dictionary<string, int> RowMap, int DirectiveLine, string Source);

// A diagram read from a file (or a retained one): its absolute path and whether the author can edit it there.
internal sealed record ExternalSource(string Path, bool Editable);

// Where the author wrote a diagram block the patch assembled (patch.mjs `diagramOrigins`): its pointer and source map in the
// replacement file or the live draft, or the frozen panel of a page whose draft is gone.
internal sealed record DiagramOrigin(string Pointer, string? SourcePath, JsonObject? SourceMap, string? FrozenPanel = null);

// archify 3.3.5 explainer/diagrams.mjs:1-451, 453-737: the author shorthand compiled into a native Archify model, and the
// diagnostics shape every diagram failure shares (subject, fail, authoredDiagnostic, rethrowNative).
internal static partial class ExplainerShorthand
{
    static readonly HashSet<string> Types = new(StringComparer.Ordinal)
        { "architecture", "workflow", "sequence", "dataflow", "lifecycle", "erd", "class", "tree", "timeline", "waterfall" };
    static readonly HashSet<string> Roles = new(StringComparer.Ordinal) { "frontend", "backend", "database", "cloud", "security", "messagebus", "external" };
    const string Ws = Js.WsClass;
    const string WsBody = "\t\n\v\f\r    - \u2028\u2029  　﻿";   // Js.WsClass without its brackets
    const string Dot = "[^\n\r\u2028\u2029]";

    // /^[a-zA-Z][a-zA-Z0-9_-]*$/: `$` without the m flag is the end of input.
    [GeneratedRegex(@"\A[a-zA-Z][a-zA-Z0-9_-]*\z")] private static partial Regex Id();
    [GeneratedRegex($@"\A([a-zA-Z][a-zA-Z0-9_-]*){Ws}*>{Ws}*([a-zA-Z][a-zA-Z0-9_-]*)\z")] private static partial Regex Route();
    [GeneratedRegex(@"\A(one|many):(one|many)\z")] private static partial Regex Cardinality();
    [GeneratedRegex(@"\A([a-zA-Z][a-zA-Z0-9_-]*)\.([a-zA-Z][a-zA-Z0-9_]*)\z")] private static partial Regex Field();
    [GeneratedRegex("[^a-z0-9_-]+")] private static partial Regex NotSlug();
    [GeneratedRegex(@"\A-+|-+\z")] private static partial Regex EdgeDashes();

    internal static bool IsId(string? value) => value is not null && Id().IsMatch(value);
    static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // diagrams.mjs:18-21: shorthand locations and automatic alternative layouts, keyed by the spec object (WeakMaps upstream).
    static readonly ConditionalWeakTable<JsonObject, ShorthandLocation> Locations = new();
    static readonly ConditionalWeakTable<JsonObject, Tuple<string, JsonObject>> AutomaticLayouts = new();

    // shorthandFor (:453-456): the location of a spec still serialised as it was compiled.
    internal static ShorthandLocation? ShorthandFor(JsonNode? spec, string? serialized = null) =>
        spec is JsonObject o && Locations.TryGetValue(o, out var entry) && entry.Source == (serialized ?? Js.Stringify(o)) ? entry : null;
    // automaticLayouts.get(spec): the alternative layout and the source it was compiled for.
    internal static (string Source, JsonObject Spec)? AutomaticLayout(JsonNode? spec) =>
        spec is JsonObject o && AutomaticLayouts.TryGetValue(o, out var entry) ? (entry.Item1, entry.Item2) : null;
    // A copied spec (the parser's undefined-free copy of the document) keeps the compiled spec's entries.
    internal static void Rebind(JsonObject from, JsonObject to)
    {
        if (Locations.TryGetValue(from, out var location)) Locations.AddOrUpdate(to, location);
        if (AutomaticLayouts.TryGetValue(from, out var layout)) AutomaticLayouts.AddOrUpdate(to, layout);
    }

    // shorthandRowLine (:458-462)
    static int? ShorthandRowLine(Dictionary<string, int> rowMap, string nativePath)
    {
        var rowPath = nativePath;
        while (rowPath.Length > 0 && !rowMap.ContainsKey(rowPath)) rowPath = rowPath[..Math.Max(0, rowPath.LastIndexOf('/'))];
        return rowMap.TryGetValue(rowPath, out var line) ? line : null;
    }
    // shorthandLineFor (:464-467)
    internal static int? ShorthandLineFor(JsonNode? spec, string nativePath) =>
        ShorthandFor(spec) is { } shorthand ? ShorthandRowLine(shorthand.RowMap, nativePath) ?? shorthand.DirectiveLine : null;

    // The context every diagram diagnostic is built from (diagrams.mjs `context`). Shorthand is set while a shorthand spec is
    // compiled or rendered; prepare's contexts carry a source map, the spec as authored (Original) and as rendered.
    internal sealed record Context(int? Line, string? Pointer, string? Id = null, string? DiagramType = null, JsonObject? Subject = null,
        ShorthandLocation? Shorthand = null, JsonObject? SourceMap = null, string? SourcePath = null, string? PanelId = null)
    {
        public ExternalSource? External { get; init; }
        public JsonNode? Original { get; init; }
        public JsonNode? Rendered { get; init; }
        public Context? BlockContext { get; init; }
        public string? AssembledPointer { get; init; }
        public string? FrozenPanel { get; init; }
        public int LineOffset { get; init; }
        // prepareExplainerDiagrams' `referencedTargetIds: () => referencedTargetIds(block)` (diagrams.mjs:1018).
        public Func<IReadOnlySet<string>>? ReferencedTargetIds { get; init; }
    }

    // diagramInputContext (:57-64): the context re-pointed at where the author wrote the block.
    internal static Context DiagramInputContext(Context context, DiagramOrigin? origin)
    {
        if (origin is null) return context;
        var assembledLine = SourceLocation(context.SourceMap, context.Pointer)?["line"];
        var authoredLine = SourceLocation(origin.SourceMap, origin.Pointer)?["line"];
        return context with
        {
            Pointer = origin.Pointer, SourcePath = origin.SourcePath, SourceMap = origin.SourceMap, FrozenPanel = origin.FrozenPanel,
            AssembledPointer = origin.Pointer != context.Pointer ? context.Pointer : context.AssembledPointer,
            LineOffset = assembledLine.Truthy() && authoredLine.Truthy() ? (int)(authoredLine!.D() - assembledLine!.D()) : 0,
        };
    }

    // sourceLocation (:40-47)
    static JsonObject? SourceLocation(JsonObject? map, string? pointer)
    {
        JsonObject? location = null;
        for (var lookup = pointer ?? ""; lookup.Length > 0 && location is null; lookup = lookup[..Math.Max(0, lookup.LastIndexOf('/'))])
            location = map?[lookup] as JsonObject;
        return location;
    }

    // subject (:49-55)
    internal static JsonObject SubjectOf(Context context, string pointer, JsonObject? extra = null)
    {
        if (context.FrozenPanel is not null)
        {
            var frozen = new JsonObject { ["component"] = "diagram", ["panelId"] = context.FrozenPanel };
            if (context.SourcePath is not null) frozen["input"] = context.SourcePath;
            frozen["path"] = pointer;
            return frozen;
        }
        var location = SourceLocation(context.SourceMap, pointer);
        var subject = new JsonObject
        {
            ["component"] = "diagram",
            ["line"] = location?["line"].Truthy() == true ? location["line"]!.DeepClone() : JsonValue.Create(context.Line is > 0 ? context.Line.Value : 1),
            ["path"] = pointer,
        };
        if (location?["column"].Truthy() == true) subject["column"] = location["column"]!.DeepClone();
        if (!string.IsNullOrEmpty(context.SourcePath)) subject["input"] = context.SourcePath;
        if (!string.IsNullOrEmpty(context.PanelId)) subject["panelId"] = context.PanelId;
        foreach (var (key, value) in extra ?? []) if (value is not null) subject[key] = value.DeepClone();
        return subject;
    }

    static Exception Throw(string message, IEnumerable<Diagnostic> diagnostics) =>
        new ArchifyDiagnosticException(message, [.. diagnostics.Select(Diagnostic.Normalize)]);

    // fail (:66-72)
    internal static Exception Fail(Context context, string reason, string message, string? example, IReadOnlyList<string>? fixes = null, JsonNode? cause = null)
    {
        var evidence = new JsonObject { ["reason"] = reason, ["example"] = string.IsNullOrEmpty(example) ? "Use a native diagram spec with matching diagram_type." : example };
        if (!string.IsNullOrEmpty(context.AssembledPointer)) evidence["assembledPath"] = context.AssembledPointer;
        if (cause is not null) evidence["native"] = cause;
        return Throw(message, [new Diagnostic($"explainer/{reason}", Severity.Error, message,
            SubjectOf(context, string.IsNullOrEmpty(context.Pointer) ? "/" : context.Pointer, context.Subject), evidence,
            fixes is { Count: > 0 } ? [.. fixes] : [$"Use this form: {(string.IsNullOrEmpty(example) ? "native JSON" : example)}"], null)]);
    }

    static string SafeId(string? value, Context context) => IsId(value) ? value!
        : throw Fail(context, "diagram-id", "Diagram identities must use the native identifier syntax.", "api | API | backend");

    // NFKC, then JS toLowerCase (İ becomes i̇), then the slug; a label with no usable slug gets actor-<hash>.
    // A lone surrogate is replaced with U+FFFD before Normalize so .NET does not throw ArgumentException; NotSlug maps both to `-`.
    internal static string InferredId(string label)
    {
        string normalized;
        try { normalized = label.Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException) { normalized = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(label)).Normalize(NormalizationForm.FormKC); }
        var slug = EdgeDashes().Replace(NotSlug().Replace(Js.ToLowerCase(normalized), "-"), "");
        return IsId(slug) ? slug : $"actor-{Hash(label)[..12]}";
    }

    static void DuplicateCheck(IEnumerable<JsonObject> items, Context context, string kind)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var id = item["id"]!.GetValue<string>();
            if (!seen.Add(id)) throw Fail(context, "diagram-id-duplicate", $"Duplicate {kind} identity {id}.", "Use a unique id for every declaration.");
        }
    }

    // diagrams.mjs:98-112. Estimated native workflow canvas width: the widest node per column plus the column gaps, which widen
    // for edge labels. 1100 keeps a margin under the native gate's 1240px.
    const double ReadableWorkflowWidth = 1100;
    internal static double WorkflowWidth(IReadOnlyList<JsonObject> nodes, IReadOnlyList<JsonObject> edges)
    {
        static int Col(JsonObject node) => (int)node["col"]!.D();
        var columns = nodes.Count == 0 ? 0 : nodes.Max(Col) + 1;
        var widest = Enumerable.Range(0, columns).Select(col => Js.MaxOf(nodes.Where(n => Col(n) == col).Select(n => n["width"]?.D() ?? 0), 92)).ToList();
        var colOf = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in nodes) colOf[node["id"]!.GetValue<string>()] = Col(node);
        int? ColOf(JsonObject edge, string key) => colOf.TryGetValue(edge[key]!.GetValue<string>(), out var col) ? col : null;
        var gaps = Enumerable.Range(0, Math.Max(0, columns - 1)).Select(col => Js.MaxOf(edges.Where(e => ColOf(e, "from") == col && ColOf(e, "to") == col + 1)
            .Select(e => (e.Str("label") is { Length: > 0 } label ? Utils.TextUnits(label) * 5.4 : 0) + 16), 34)).ToList();
        return widest.Aggregate(0.0, (sum, width) => sum + width) + gaps.Aggregate(0.0, (sum, gap) => sum + gap) + 80;
    }

    // rankedPlacements (diagrams.mjs:116-165). Native grid/lane hints only: rank by longest path from the sources. The placement
    // graph without DFS back edges proposes an alternative for a cyclic graph; the original assignment (a cyclic remainder in
    // column 0) stays the spec. Returns copies with `row` and `col` appended.
    internal static (List<JsonObject> Legacy, List<JsonObject>? Proposed) RankedPlacements(IReadOnlyList<JsonObject> nodes, IReadOnlyList<JsonObject> edges, int maxColumns = int.MaxValue)
    {
        static string S(JsonObject o, string key) => o[key]!.GetValue<string>();
        var ids = nodes.Select(n => S(n, "id")).ToHashSet(StringComparer.Ordinal);
        var outgoing = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        var forward = new Dictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        foreach (var node in nodes) { outgoing[S(node, "id")] = []; forward[S(node, "id")] = []; }
        foreach (var edge in edges)
            if (ids.Contains(S(edge, "from")) && ids.Contains(S(edge, "to")) && S(edge, "from") != S(edge, "to")) outgoing[S(edge, "from")].Add(edge);
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var feedback = false;
        foreach (var node in nodes)
        {
            if (state.ContainsKey(S(node, "id"))) continue;
            var stack = new List<(string Id, int Next)> { (S(node, "id"), 0) };
            state[S(node, "id")] = 1;
            while (stack.Count > 0)
            {
                var (id, next) = stack[^1];
                stack[^1] = (id, next + 1);
                if (next >= outgoing[id].Count) { state[id] = 2; stack.RemoveAt(stack.Count - 1); continue; }
                var edge = outgoing[id][next];
                var to = S(edge, "to");
                if (state.GetValueOrDefault(to) == 1) { feedback = true; continue; }
                forward[id].Add(edge);
                if (!state.ContainsKey(to)) { state[to] = 1; stack.Add((to, 0)); }
            }
        }
        List<JsonObject>? proposed = null;
        foreach (var links in new[] { forward, outgoing })
        {
            var incoming = nodes.ToDictionary(n => S(n, "id"), _ => 0, StringComparer.Ordinal);
            foreach (var list in links.Values) foreach (var edge in list) incoming[S(edge, "to")]++;
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            var queue = nodes.Where(n => incoming[S(n, "id")] == 0).Select(n => S(n, "id")).ToList();
            for (var cursor = 0; cursor < queue.Count; cursor++)
            {
                var id = queue[cursor];
                rank.TryAdd(id, 0);
                foreach (var edge in links[id])
                {
                    var to = S(edge, "to");
                    incoming[to]--;
                    rank[to] = Math.Max(rank.GetValueOrDefault(to), rank[id] + 1);
                    if (incoming[to] == 0) queue.Add(to);
                }
            }
            var columns = nodes.Select(n => incoming[S(n, "id")] == 0 ? rank[S(n, "id")] : 0).ToList();
            if (links == forward && columns.Any(col => col >= maxColumns)) continue;
            var nextRow = new Dictionary<int, int>();
            var placed = nodes.Select((node, index) =>
            {
                var col = columns[index];
                var row = nextRow.GetValueOrDefault(col);
                nextRow[col] = row + 1;
                return With(node, ("row", row), ("col", col));
            }).ToList();
            if (links == forward && feedback) { proposed = placed; continue; }
            return (placed, proposed);
        }
        throw new InvalidOperationException("unreachable: the authored graph always places");
    }

    // {...node, key: value, ...}: a copy, each key replaced in place or appended.
    static JsonObject With(JsonObject node, params (string Key, JsonNode? Value)[] entries)
    {
        var copy = node.DeepClone().AsObject();
        foreach (var (key, value) in entries) copy[key] = value;
        return copy;
    }
    // ({key, ...node}) => node: a copy without these keys.
    static JsonObject Without(JsonObject node, params string[] keys)
    {
        var copy = node.DeepClone().AsObject();
        foreach (var key in keys) copy.Remove(key);
        return copy;
    }

    sealed record Entry(List<string> Parts, Context Context);

    /// <summary>compileExplainerDiagram (diagrams.mjs:168-451).</summary>
    /// <exception cref="ArchifyDiagnosticException">Any shorthand or native schema failure.</exception>
    internal static JsonObject Compile(string? diagramType, IReadOnlyList<ShorthandRow> rows, ShorthandOptions options)
    {
        var (title, id, line, quality, locale, sourcePath, panelId, pointer) = options;
        var subject = new JsonObject { ["diagram"] = id, ["diagramType"] = diagramType };
        var rowMap = new Dictionary<string, int>(StringComparer.Ordinal);
        // Rows always carry their line here, so the shorthand is never `relative` (diagrams.mjs:172).
        var context = new Context(line, pointer, id, diagramType, subject, new ShorthandLocation(rowMap, line, ""), null, sourcePath, panelId);
        if (diagramType is null || !Types.Contains(diagramType)) throw Fail(context, "diagram-type", "Unknown native diagram type.", "sequence");
        if (rows.Count == 0) throw Fail(context, "diagram-rows", "A shorthand diagram needs at least one row.", "Client | API | 请求记录");
        var entries = rows.Select(row =>
        {
            var ctx = context with { Line = row.Line };
            if (row.Cells.Count == 0) throw Fail(ctx, "diagram-row", "Each diagram row needs text cells.", "Client | API | 请求记录");
            return new Entry([.. row.Cells.Select(Js.Trim)], ctx);
        }).ToList();
        var meta = new JsonObject
        {
            ["title"] = !string.IsNullOrEmpty(title) ? title : !string.IsNullOrEmpty(id) ? id : diagramType,
            ["output"] = $"{(!string.IsNullOrEmpty(id) && IsId(id) ? id : "diagram")}.html", ["quality_profile"] = quality,
        };
        var spec = new JsonObject { ["schema_version"] = diagramType == "workflow" ? 2 : 1, ["diagram_type"] = diagramType, ["meta"] = meta };
        void Expect(Entry entry, int min, int max, string example)
        {
            if (entry.Parts.Count < min || entry.Parts.Count > max || entry.Parts.Take(min).Any(part => part.Length == 0))
                throw Fail(entry.Context, "diagram-row", $"Expected {(min == max ? $"{min}" : $"{min}–{max}")} pipe-separated fields.", example);
        }
        var edgeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        string EdgeId(string from, string to)
        {
            var key = $"{from}-to-{to}";
            var count = edgeCounts.GetValueOrDefault(key) + 1;
            edgeCounts[key] = count;
            return $"{key}-{count}";
        }
        string? Part(Entry entry, int index) => index < entry.Parts.Count ? entry.Parts[index] : null;
        // collectRoles (:203-218): "role <type> | <label>" rows rename a node role in the legend and the lens.
        (HashSet<string> Roles, List<Entry> Body) CollectRoles(List<Entry> list, bool hasLegend)
        {
            var roles = new HashSet<string>(StringComparer.Ordinal);
            var body = new List<Entry>();
            foreach (var entry in list)
            {
                if (!entry.Parts[0].StartsWith("role ", StringComparison.Ordinal) || entry.Parts[0].Contains('>')) { body.Add(entry); continue; }
                Expect(entry, 2, 2, "role frontend | Draft state");
                var role = SafeId(Js.Trim(entry.Parts[0][5..]), entry.Context);
                var label = entry.Parts[1];
                if (!Roles.Contains(role)) throw Fail(entry.Context, "diagram-role", $"Unknown node role \"{role}\".", "role frontend | Draft state");
                if (label.Length > 80) throw Fail(entry.Context, "diagram-role", "Role label must be 80 characters or fewer.", "role frontend | Draft state");
                if (label.Contains('{') || label.Contains('}')) throw Fail(entry.Context, "diagram-role", "Role label cannot contain \"{\" or \"}\" interpolation braces.", "role frontend | State (id)");
                if (!roles.Add(role)) throw Fail(entry.Context, "diagram-role-duplicate", $"Duplicate role \"{role}\".", "role frontend | Draft state");
                if (meta["translations"] is not JsonObject translations) meta["translations"] = translations = [];
                translations[$"viewer.kind.{role}"] = label;
                if (!hasLegend) continue;
                if (meta["legend"] is not JsonObject legend) meta["legend"] = legend = [];
                if (legend["entries"] is not JsonObject legendEntries) legend["entries"] = legendEntries = [];
                legendEntries[role] = new JsonObject { ["label"] = label };
            }
            return (roles, body);
        }

        switch (diagramType)
        {
            case "sequence": Sequence(); break;
            case "architecture" or "workflow": Graph(); break;
            case "tree": Tree(); break;
            case "timeline": Timeline(); break;
            case "erd": Erd(); break;
            default:
                throw Fail(context, "diagram-shorthand-unsupported", $"The {diagramType} type uses native JSON instead of shorthand rows.",
                    $"Use spec with diagram_type: {diagramType}, or source: diagram.{diagramType}.json.");
        }
        try { SchemaValidator.Validate(DiagramTypes.Parse(diagramType), spec, new DiagnosticSink()); }
        catch (ArchifyDiagnosticException error) { throw RethrowNative(NativeError(error), context, "diagram-schema"); }
        Locations.AddOrUpdate(spec, new ShorthandLocation(rowMap, line, Js.Stringify(spec)));
        return spec;

        void Sequence()
        {
            var (_, body) = CollectRoles(entries, false);
            var participants = new JsonArray();
            var messages = new JsonArray();
            spec["participants"] = participants;
            spec["messages"] = messages;
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            var byId = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in body.Where(e => e.Parts[0].StartsWith("actor ", StringComparison.Ordinal)))
            {
                Expect(entry, 2, 3, "actor api | API | backend");
                var actor = new JsonObject
                {
                    ["id"] = SafeId(Js.Trim(entry.Parts[0][6..]), entry.Context), ["label"] = entry.Parts[1],
                    ["type"] = Part(entry, 2) is { Length: > 0 } type ? type : "backend",
                };
                rowMap[$"/participants/{participants.Count}"] = entry.Context.Line!.Value;
                participants.Add(actor);
                var actorId = actor["id"]!.GetValue<string>();
                byId.Add(actorId);
                aliases[entry.Parts[1]] = actorId;
                aliases[actorId] = actorId;
            }
            string ActorId(string label, Context ctx)
            {
                if (aliases.TryGetValue(label, out var known)) return known;
                var inferred = InferredId(label);
                if (byId.Contains(inferred)) throw Fail(ctx, "diagram-actor-collision", "Actor labels resolve to the same id; declare explicit actor identities.", "actor client | Client | frontend");
                participants.Add(new JsonObject { ["id"] = inferred, ["label"] = label, ["type"] = "external" });
                byId.Add(inferred);
                aliases[label] = inferred;
                return inferred;
            }
            // "phase | label" rows open a labelled band over the messages that follow, up to the next phase.
            var phases = new List<(string Label, int First, Context Context)>();
            foreach (var entry in body.Where(e => !e.Parts[0].StartsWith("actor ", StringComparison.Ordinal)))
            {
                if (entry.Parts[0] == "phase") { Expect(entry, 2, 2, "phase | TCP handshake"); phases.Add((entry.Parts[1], messages.Count, entry.Context)); continue; }
                Expect(entry, 3, 4, "Client | API | 请求记录 | return");
                var from = ActorId(entry.Parts[0], entry.Context);
                var to = ActorId(entry.Parts[1], entry.Context);
                rowMap[$"/messages/{messages.Count}"] = entry.Context.Line!.Value;
                var message = new JsonObject { ["id"] = EdgeId(from, to), ["from"] = from, ["to"] = to, ["label"] = entry.Parts[2], ["y"] = 160 + messages.Count * 48 };
                if (Part(entry, 3) is { Length: > 0 } variant) message["variant"] = variant;
                messages.Add(message);
            }
            for (var index = 0; index < phases.Count; index++)
            {
                var phase = phases[index];
                var last = (index + 1 < phases.Count ? phases[index + 1].First : messages.Count) - 1;
                if (last < phase.First) throw Fail(phase.Context, "diagram-row", "A phase needs at least one message after it.", "phase | TCP handshake\n| browser | server | SYN |");
                rowMap[$"/segments/{index}"] = phase.Context.Line!.Value;
                if (spec["segments"] is not JsonArray segments) spec["segments"] = segments = [];
                segments.Add(new JsonObject { ["from"] = messages[phase.First]!["y"]!.D() - 22, ["to"] = messages[last]!["y"]!.D() + 16, ["label"] = phase.Label });
            }
            DuplicateCheck(participants.Cast<JsonObject>(), context, "actor");
            if (messages.Count == 0) throw Fail(context, "diagram-rows", "Sequence shorthand needs a message.", "client | api | 请求记录");
        }

        void Graph()
        {
            var workflow = diagramType == "workflow";
            var (roles, body) = CollectRoles(entries, true);
            var nodes = new List<JsonObject>();
            var edges = new List<JsonObject>();
            var lanes = new JsMap<string, JsonObject>();
            var nodeLanes = new JsMap<string, (string Lane, Context Context)>();
            foreach (var entry in body)
            {
                var route = Route().Match(entry.Parts[0]);
                if (workflow && entry.Parts[0].StartsWith("lane ", StringComparison.Ordinal))
                {
                    Expect(entry, 2, 2, "lane locate | Locate the cause");
                    var laneId = SafeId(Js.Trim(entry.Parts[0][5..]), entry.Context);
                    if (lanes.Has(laneId)) throw Fail(entry.Context, "diagram-id-duplicate", "Workflow lane ids must be unique.", "lane locate | Locate the cause");
                    lanes.Set(laneId, new JsonObject { ["id"] = laneId, ["label"] = entry.Parts[1] });
                }
                else if (route.Success)
                {
                    if (entry.Parts.Count > 3) throw Fail(entry.Context, "diagram-row", "An edge supports a label and optional native variant.", "api > redis | 查询 | dashed");
                    rowMap[$"/{(workflow ? "edges" : "connections")}/{edges.Count}"] = entry.Context.Line!.Value;
                    var (from, to) = (route.Groups[1].Value, route.Groups[2].Value);
                    var edge = new JsonObject { ["id"] = EdgeId(from, to), ["from"] = from, ["to"] = to };
                    if (Part(entry, 1) is { Length: > 0 } label) edge["label"] = label;
                    if (Part(entry, 2) is { Length: > 0 } variant) edge["variant"] = variant;
                    edges.Add(edge);
                }
                else
                {
                    if (workflow) Expect(entry, 2, 4, "trace | Compare slow traces | backend | locate");
                    else Expect(entry, 2, 3, "api | API | backend");
                    rowMap[$"/{(workflow ? "nodes" : "components")}/{nodes.Count}"] = entry.Context.Line!.Value;
                    var label = entry.Parts[1];
                    var node = new JsonObject
                    {
                        ["id"] = SafeId(entry.Parts[0], entry.Context), ["label"] = label, ["type"] = Part(entry, 2) is { Length: > 0 } type ? type : "backend",
                    };
                    // Wide enough that the label stays centred between the corner icon and the opposite edge.
                    var labelWidth = Math.Ceiling(Math.Max(Utils.TextUnits(label) * 6.8 + 12,
                        TextFit.MinimumNodeTextWidth(label, 11) + 2 * (Utils.SemanticSigilFootprint + 2)));
                    if (workflow && labelWidth > 92) node["width"] = labelWidth;
                    // A question is a decision point: the native decision mark tells it apart from a step. A node of a declared
                    // role drops its corner icon.
                    if (workflow && label.Length > 0 && label[^1] is '?' or '？') node["icon"] = "decision";
                    else if (roles.Contains(node.Str("type")!)) node["icon"] = "none";
                    if (Part(entry, 3) is { Length: > 0 } lane) nodeLanes.Set(node["id"]!.GetValue<string>(), (SafeId(lane, entry.Context), entry.Context));
                    nodes.Add(node);
                }
            }
            DuplicateCheck(nodes, context, "node");
            if (nodes.Count == 0) throw Fail(context, "diagram-rows", "Shorthand diagram needs at least one node.", "api | API | backend");
            static int Of(JsonObject node, string key) => (int)node[key]!.D();
            static double FitWidth(JsonObject node) => Math.Ceiling(Utils.TextUnits(node.Str("label")) * 6.6 + 16);
            JsonArray Array(IEnumerable<JsonObject> items) => [.. items];
            var placements = RankedPlacements(nodes, edges, workflow ? int.MaxValue : 12);
            Func<List<JsonObject>, JsonObject> model = workflow ? WorkflowModel : ArchitectureModel;
            foreach (var (key, value) in model(placements.Legacy)) spec[key] = value?.DeepClone();
            var workflowLines = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var index = 0; index < nodes.Count; index++)
                if (rowMap.TryGetValue($"/nodes/{index}", out var nodeLine)) workflowLines[nodes[index].Str("id")!] = nodeLine;
            Dictionary<string, int> WorkflowRowMap(JsonArray modelNodes)
            {
                var map = new Dictionary<string, int>(rowMap, StringComparer.Ordinal);
                for (var index = 0; index < modelNodes.Count; index++)
                    if (workflowLines.TryGetValue(modelNodes[index].Str("id")!, out var nodeLine)) map[$"/nodes/{index}"] = nodeLine; else map.Remove($"/nodes/{index}");
                return map;
            }
            if (workflow) foreach (var (key, value) in WorkflowRowMap(spec["nodes"]!.AsArray())) rowMap[key] = value;
            if (placements.Proposed is { } proposed)
            {
                try
                {
                    var alternative = spec.DeepClone().AsObject();
                    foreach (var (key, value) in model(proposed)) alternative[key] = value?.DeepClone();
                    var alternativeRows = workflow ? WorkflowRowMap(alternative["nodes"]!.AsArray()) : new Dictionary<string, int>(rowMap, StringComparer.Ordinal);
                    Locations.AddOrUpdate(alternative, new ShorthandLocation(alternativeRows, line, Js.Stringify(alternative)));
                    AutomaticLayouts.AddOrUpdate(spec, Tuple.Create(Js.Stringify(spec), alternative));
                }
                catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0 && error.Diagnostics.All(d => d.Code == "explainer/diagram-shorthand-limit")) { }
            }

            JsonObject ArchitectureModel(List<JsonObject> placed)
            {
                var cols = Math.Max(1, placed.Max(n => Of(n, "col") + 1));
                if (cols > 12) throw Fail(context, "diagram-shorthand-limit", "This architecture needs more than twelve native grid columns.", "Use native JSON with explicit component positions.");
                // Order each column by where its upstream nodes sit, then centre it against the tallest column.
                var height = Enumerable.Range(0, cols).Max(col => placed.Count(n => Of(n, "col") == col));
                var rowOf = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var col = 0; col < cols; col++)
                {
                    var column = placed.Where(n => Of(n, "col") == col).ToList();
                    double Upstream(JsonObject node)
                    {
                        var upstream = edges.Where(e => e.Str("to") == node.Str("id") && rowOf.ContainsKey(e.Str("from")!)).Select(e => (double)rowOf[e.Str("from")!]).ToList();
                        return upstream.Count > 0 ? upstream.Aggregate(0.0, (sum, row) => sum + row) / upstream.Count : Of(node, "row");
                    }
                    Js.Sort(column, (a, b) => Upstream(a) - Upstream(b) is var d && d != 0 && !double.IsNaN(d) ? d : Of(a, "row") - Of(b, "row"));
                    for (var i = 0; i < column.Count; i++) rowOf[column[i].Str("id")!] = (height - column.Count) / 2 + i;
                }
                return new JsonObject
                {
                    ["layout"] = new JsonObject
                    {
                        ["mode"] = "grid", ["cols"] = cols, ["cellW"] = Js.MaxOf(nodes.Select(FitWidth), 176), ["cellH"] = 76, ["gapX"] = 100, ["gapY"] = 110,
                    },
                    ["components"] = Array(placed.Select(node =>
                    {
                        var component = With(node, ("row", rowOf[node.Str("id")!]));
                        if (FitWidth(node) > 120) component["size"] = new JsonArray(FitWidth(node), 60);
                        return component;
                    })),
                    ["connections"] = Array(edges.Select(edge => edge.DeepClone().AsObject())),
                };
            }

            JsonObject WorkflowModel(List<JsonObject> placed) => lanes.Count > 0 ? Lanes(placed) : Rows(placed);

            JsonObject Lanes(List<JsonObject> placed)
            {
                var result = new JsonObject();
                foreach (var (nodeId, (lane, ctx)) in nodeLanes.Entries)
                    if (!lanes.Has(lane)) throw Fail(ctx, "diagram-lane", $"Node {nodeId} names an undeclared lane.", "lane locate | Locate the cause");
                var order = lanes.Keys.ToList();
                var first = order[0];
                var sorted = placed.ToList();
                Js.Sort(sorted, (a, b) => Of(a, "col") - Of(b, "col") is var d and not 0 ? d : Of(a, "row") - Of(b, "row"));
                var ranked = sorted.Select(n => With(Without(n, "row", "col"), ("lane", nodeLanes.Has(n.Str("id")!) ? nodeLanes.Get(n.Str("id")!).Lane : first))).ToList();
                // Prefer, in order: one row with phase labels above it; phase rows that step down so each hand-off edge drops
                // straight; phase rows that each restart at the left. Take the first within the readable width.
                int Rank(JsonObject node) => order.IndexOf(node.Str("lane")!);
                var row = ranked.ToList();
                Js.Sort(row, (a, b) => Rank(a) - Rank(b));
                var used = lanes.Values.Where(lane => ranked.Any(n => n.Str("lane") == lane.Str("id"))).ToList();
                var sizes = used.Select(lane => ranked.Count(n => n.Str("lane") == lane.Str("id"))).ToList();
                List<JsonObject> Wrapped(bool stair)
                {
                    var nextCol = new Dictionary<string, int>(StringComparer.Ordinal);
                    for (var i = 0; i < used.Count; i++) nextCol[used[i].Str("id")!] = stair ? sizes.Take(i).Sum(size => size - 1) : 0;
                    return [.. ranked.Select(node => { var col = nextCol[node.Str("lane")!]; nextCol[node.Str("lane")!] = col + 1; return With(node, ("col", col)); })];
                }
                var single = row.Select((node, col) => With(Without(node, "lane"), ("lane", "flow"), ("col", col))).ToList();
                // Grouping by phase keeps the flow order only when each phase is one stretch of the flow.
                var inOrder = ranked.Select((node, i) => i == 0 || Rank(node) >= Rank(ranked[i - 1])).All(ok => ok);
                var candidates = new List<(List<JsonObject> Nodes, bool Single)>();
                if (inOrder && ranked.Count <= 6 && placed.All(n => Of(n, "row") == 0)) candidates.Add((single, true));
                if (inOrder && sizes.Sum() - (sizes.Count - 1) <= 6) candidates.Add((Wrapped(true), false));
                candidates.Add((Wrapped(false), false));
                var chosen = candidates.FirstOrDefault(c => WorkflowWidth(c.Nodes, edges) <= ReadableWorkflowWidth, candidates[^1]);
                result["nodes"] = Array(chosen.Nodes);
                if (chosen.Single)
                {
                    result["lanes"] = new JsonArray(new JsonObject { ["id"] = "flow", ["label"] = meta["title"]!.DeepClone() });
                    result["phases"] = Array(order.Select(laneId => (laneId, cols: row.Select((node, col) => (node, col)).Where(x => x.node.Str("lane") == laneId).Select(x => x.col).ToList()))
                        .Where(phase => phase.cols.Count > 0)
                        .Select(phase => new JsonObject { ["id"] = phase.laneId, ["label"] = lanes.Get(phase.laneId)!["label"]!.DeepClone(), ["fromCol"] = phase.cols[0], ["toCol"] = phase.cols[^1] }));
                }
                else result["lanes"] = Array(used.Select(lane => lane.DeepClone().AsObject()));
                if (chosen.Nodes.Any(n => Of(n, "col") > 5)) throw Fail(context, "diagram-shorthand-limit", "A workflow lane holds at most six nodes.", "Split the process into another lane.");
                result["edges"] = Array(edges.Select(edge => edge.DeepClone().AsObject()));
                return result;
            }

            JsonObject Rows(List<JsonObject> placed)
            {
                // A process too wide for one readable row wraps by columns into stacked bands, keeping each band's branch
                // rows, and steps each band down under the end of the previous one where six columns allow.
                bool Fits(List<JsonObject> laid) => laid.All(n => Of(n, "col") <= 5) && WorkflowWidth(laid, edges) <= ReadableWorkflowWidth;
                List<JsonObject>? wrapped = null;
                if (!Fits(placed))
                {
                    var branchRows = placed.Max(n => Of(n, "row")) + 1;
                    for (var size = 5; size >= 2 && wrapped is null; size--)
                        foreach (var stair in new[] { true, false })
                        {
                            var laid = placed.Select(node =>
                            {
                                var band = Of(node, "col") / size;
                                return With(node, ("row", band * branchRows + Of(node, "row")), ("col", (stair ? band * (size - 1) : 0) + Of(node, "col") - band * size));
                            }).ToList();
                            var usedRows = laid.Select(n => Of(n, "row")).Distinct().Order().ToList();
                            var compact = laid.Select(node => With(node, ("row", usedRows.IndexOf(Of(node, "row"))))).ToList();
                            if (Fits(compact)) { wrapped = compact; break; }
                        }
                }
                var laidOut = wrapped ?? placed;
                if (laidOut.Any(n => Of(n, "col") > 5)) throw Fail(context, "diagram-shorthand-limit", "Native workflow columns are limited to 0–5.", "Declare phase lanes with \"lane <id> | label\" rows and assign nodes to them.");
                var metaTitle = meta["title"]!.GetValue<string>();
                // Decision 2: upstream labels every branch lane "分支 N" unless the locale is explicit and not zh (diagrams.mjs:365).
                var zh = (locale ?? "en").StartsWith("zh", StringComparison.Ordinal);
                return new JsonObject
                {
                    ["lanes"] = Array(Enumerable.Range(0, Math.Max(1, laidOut.Max(n => Of(n, "row") + 1))).Select(row => new JsonObject
                    {
                        ["id"] = $"lane-{row}", ["label"] = wrapped is not null ? $"{metaTitle} · {row + 1}" : row > 0 ? (zh ? $"分支 {row}" : $"Branch {row}") : metaTitle,
                    })),
                    ["nodes"] = Array(laidOut.Select(node => With(Without(node, "row"), ("lane", $"lane-{Of(node, "row")}")))),
                    ["edges"] = Array(edges.Select(edge => edge.DeepClone().AsObject())),
                };
            }
        }

        void Tree()
        {
            var nodes = entries.Select((entry, index) =>
            {
                Expect(entry, 2, 3, "api | API 服务 | root");
                rowMap[$"/nodes/{index}"] = entry.Context.Line!.Value;
                var node = new JsonObject { ["id"] = SafeId(entry.Parts[0], entry.Context), ["label"] = entry.Parts[1] };
                if (Part(entry, 2) is { Length: > 0 } parent && parent != "-") node["parent"] = SafeId(parent, entry.Context);
                return node;
            }).ToList();
            spec["nodes"] = new JsonArray([.. nodes]);
            DuplicateCheck(nodes, context, "node");
        }

        void Timeline()
        {
            meta["evidence"] = "illustrative";
            var lanes = new JsMap<string, JsonObject>();
            var events = new JsonArray();
            spec["events"] = events;
            foreach (var entry in entries.Where(e => e.Parts[0].StartsWith("lane ", StringComparison.Ordinal)))
            {
                Expect(entry, 2, 2, "lane release | 发布");
                var laneId = SafeId(Js.Trim(entry.Parts[0][5..]), entry.Context);
                if (lanes.Has(laneId)) throw Fail(entry.Context, "diagram-id-duplicate", "Timeline lane ids must be unique.", "lane release | 发布");
                lanes.Set(laneId, new JsonObject { ["id"] = laneId, ["label"] = entry.Parts[1] });
            }
            foreach (var entry in entries.Where(e => !e.Parts[0].StartsWith("lane ", StringComparison.Ordinal)))
            {
                Expect(entry, 3, 5, "deploy | 2026-10-01T10:00:00+08:00 | 发布 v2 | release | change");
                var lane = Part(entry, 3) is { Length: > 0 } authored ? authored : "events";
                SafeId(lane, entry.Context);
                if (!lanes.Has(lane)) lanes.Set(lane, new JsonObject { ["id"] = lane, ["label"] = lane });
                rowMap[$"/events/{events.Count}"] = entry.Context.Line!.Value;
                var item = new JsonObject { ["id"] = SafeId(entry.Parts[0], entry.Context), ["at"] = entry.Parts[1], ["title"] = entry.Parts[2], ["lane"] = lane };
                if (Part(entry, 4) is { Length: > 0 } kind) item["kind"] = kind;
                events.Add(item);
            }
            spec["lanes"] = new JsonArray([.. lanes.Values]);
            DuplicateCheck(events.Cast<JsonObject>(), context, "event");
        }

        void Erd()
        {
            var entities = new JsMap<string, JsonObject>();
            var relationships = new JsonArray();
            spec["relationships"] = relationships;
            foreach (var entry in entries.Where(e => e.Parts[0].StartsWith("entity ", StringComparison.Ordinal)))
            {
                Expect(entry, 2, 2, "entity user | 用户");
                var entityId = SafeId(Js.Trim(entry.Parts[0][7..]), entry.Context);
                if (entities.Has(entityId)) throw Fail(entry.Context, "diagram-id-duplicate", "Entity ids must be unique.", "entity user | 用户");
                rowMap[$"/entities/{entities.Count}"] = entry.Context.Line!.Value;
                entities.Set(entityId, new JsonObject { ["id"] = entityId, ["label"] = entry.Parts[1], ["row"] = 0, ["col"] = entities.Count, ["attributes"] = new JsonArray() });
            }
            foreach (var entry in entries.Where(e => !e.Parts[0].StartsWith("entity ", StringComparison.Ordinal)))
            {
                var route = Route().Match(entry.Parts[0]);
                if (route.Success)
                {
                    Expect(entry, 2, 3, "order > user | many:one | 下单者");
                    var cardinality = Cardinality().Match(entry.Parts[1]);
                    if (!cardinality.Success) throw Fail(entry.Context, "diagram-cardinality", "Relationship cardinality must be explicit.", "order > user | many:one | 下单者");
                    var (from, to) = (route.Groups[1].Value, route.Groups[2].Value);
                    rowMap[$"/relationships/{relationships.Count}"] = entry.Context.Line!.Value;
                    var relationship = new JsonObject
                    {
                        ["id"] = EdgeId(from, to), ["from"] = from, ["to"] = to,
                        ["fromCardinality"] = cardinality.Groups[1].Value, ["toCardinality"] = cardinality.Groups[2].Value,
                    };
                    if (Part(entry, 2) is { Length: > 0 } label) relationship["label"] = label;
                    relationships.Add(relationship);
                }
                else
                {
                    Expect(entry, 2, 4, "order.user_id | bigint | fk | user.id");
                    var field = Field().Match(entry.Parts[0]);
                    if (!field.Success || !entities.Has(field.Groups[1].Value)) throw Fail(entry.Context, "diagram-field", "A field must name an explicitly declared entity.", "entity user | 用户\nuser.id | bigint | pk");
                    var attribute = new JsonObject { ["name"] = field.Groups[2].Value, ["type"] = entry.Parts[1] };
                    var roles = Part(entry, 2)?.Split(',').Select(Js.Trim).Where(role => role.Length > 0).ToList();
                    if (roles is { Count: > 0 }) attribute["key"] = roles.Count == 1 ? roles[0] : new JsonArray([.. roles.Select(role => (JsonNode?)role)]);
                    if (Part(entry, 3) is { Length: > 0 } references) attribute["references"] = references;
                    var entity = entities.Get(field.Groups[1].Value)!;
                    var attributes = entity["attributes"]!.AsArray();
                    rowMap[$"/entities/{Js.Num(entity["col"]!.D())}/attributes/{attributes.Count}"] = entry.Context.Line!.Value;
                    attributes.Add(attribute);
                }
            }
            spec["layout"] = new JsonObject { ["mode"] = "grid", ["gapX"] = 96, ["gapY"] = 64 };
            spec["entities"] = new JsonArray([.. entities.Values]);
        }
    }

    // The JS view of a thrown diagnostic error: {message, archifyDiagnostics}.
    internal static JsonObject NativeError(ArchifyDiagnosticException error) => new()
    {
        ["message"] = error.Message, ["archifyDiagnostics"] = new JsonArray([.. error.Diagnostics.Select(d => (JsonNode?)d.ToJson())]),
    };

    // --- authored diagnostics (diagrams.mjs:469-702) ---
    // Consume quoted values before looking for native edit clauses so label text cannot introduce another operand.
    [GeneratedRegex($@"""(?:[^""\\]|\\{Dot})*""|`[^`]*`|(\A|, | and | or | to )((?:[Ss]et |[Rr]emove |rename |Shorten |Grow )?)(/(?:components|connections|boundaries|nodes|edges|flows|stages|participants|messages|segments|activations|notes|states|transitions|entities|relationships|types|lanes|events|spans|phases|mainPath|layout|meta|cards)(?:/[^{WsBody},;)""']*)?)(?=\z|[{WsBody},;).])")]
    private static partial Regex EditTokens();
    [GeneratedRegex(@"\A[Ii]f ")] private static partial Regex Conditional();
    [GeneratedRegex(@"\A/(?:[^~]|~[01])*\z")] private static partial Regex RepairPointer();
    [GeneratedRegex($@"\ASee the complete replacement list on (/(?:[^~.{WsBody}]|~[01])+)\.\z")] private static partial Regex PrimaryList();
    [GeneratedRegex($@"\A(If showing ""(?:[^""\\]|\\{Dot})*"" on the (?:participant|state|node|component) with the full label )in a detail card( is acceptable, )")]
    private static partial Regex CardBackedLabel();
    [GeneratedRegex(@"\A(If readers may find the full (?:participant|node|state|component) detail )in cards below the diagram, ")]
    private static partial Regex CardBackedSublabel();

    // The authored diagnostic owns the actionable copy of these repairs (presentationRepairConditions, :515-543).
    static readonly Dictionary<string, Regex> PresentationRepairConditions = new(StringComparer.Ordinal)
    {
        ["optional-node-width"] = new(@"\AIf the authored node widths are flexible, "),
        ["optional-node-and-canvas-width"] = new(@"\AIf the authored node and canvas widths are flexible, "),
        ["optional-label-segment"] = new(@"\AIf the connection label segment is flexible, "),
        ["optional-route-preset"] = new(@"\AIf the authored route preset is flexible, "),
        ["optional-viewbox-width"] = new(@"\AIf the authored canvas width is flexible, "),
        ["optional-column-fit"] = new(@"\AIf the authored column fit is flexible, "),
        ["optional-card-backed-sublabel"] = CardBackedSublabel(),
        ["optional-viewbox-height"] = new(@"\AIf the authored canvas height is flexible, "),
        ["optional-y-offset-removal"] = new(@"\AIf the authored vertical offsets are flexible, "),
        ["optional-step-edge-dedup"] = new(@"\ATo keep each selected edge once in its original order, "),
        ["optional-endpoint-sides"] = new(@"\AIf the authored endpoint sides are flexible, "),
        ["optional-viewbox-size"] = new(@"\AIf the canvas can grow, "),
        ["optional-position-clamp"] = new(@"\AIf the negative positions are flexible, "),
        ["optional-viewbox-removal"] = new(@"\AIf the canvas dimensions can change, "),
        ["optional-release-conflicting-label-anchors"] = new(@"\Aif those connection label anchors are flexible, "),
        ["optional-component-position"] = new(@"\AIf the component positions are flexible, "),
        ["optional-component-size"] = new(@"\AIf the authored component sizes are flexible, "),
        ["optional-layout-width"] = new(@"\AIf the time axis can grow, "),
        ["optional-hidden-legend"] = new(@"\AIf a visible service key is optional, "),
        ["optional-domain-grid-layout"] = new(@"\AIf the authored domain grid placement is flexible, "),
        ["optional-entity-width"] = new(@"\AIf the authored entity widths are flexible, "),
        ["optional-type-width"] = new(@"\AIf the authored type widths are flexible, "),
        ["optional-type-grid-cell"] = new(@"\AIf the authored grid cell placement is flexible, "),
        ["source-confirmed-reference"] = new($@"\AIf (?:confirmed by the source schema|confirmed by the source model|""(?:[^""\\]|\\{Dot})*"" is the intended parent in the source hierarchy|span ""(?:[^""\\]|\\{Dot})*"" is the recorded parent in the trace|event ""(?:[^""\\]|\\{Dot})*"" belongs to lane ""(?:[^""\\]|\\{Dot})*"" in the source timeline), "),
        ["source-confirmed-supertype"] = new(@"\AIf the source confirms that (?:this type implements the target interface|these same endpoints express extension), "),
        ["source-confirmed-main-path"] = new(@"\AIf first-visit order is the intended happy path in the source, "),
        ["source-confirmed-duplicate-id-rename"] = new(@"\AIf the first declaration should keep the ID and its references, "),
    };

    // explainerCardCondition (:545-555)
    static string ExplainerCardCondition(string text) => CardBackedLabel().Replace(
        CardBackedSublabel().Replace(text, "${1}only in the Explore viewer's cards (omitted from the static page and print/image exports), ", 1),
        "${1}only in an Explore viewer detail card (omitted from the static page and print/image exports)${2}", 1);

    static string InlineSpecPointer(string blockPointer, string? nativePath) => $"{blockPointer}/spec{(!string.IsNullOrEmpty(nativePath) && nativePath != "/" ? nativePath : "")}";

    // targetsSyntheticField (:473-486): a pointer into metadata the render added (output, quality, an inherited locale or lens
    // translations) is not the author's to edit.
    static bool TargetsSyntheticField(string pointer, JsonNode? original, JsonNode? rendered)
    {
        var parts = pointer.Split('/');
        string? Part(int i) => i < parts.Length ? parts[i] : null;
        var (collection, field, encodedKey) = (Part(1), Part(2), Part(3));
        if (collection != "meta") return false;
        if (field is "output" or "quality_profile")
            return !ReferenceEquals(rendered, original) && !JsonNode.DeepEquals(rendered?["meta"]?[field], original?["meta"]?[field]);
        if (field == "locale") return !(original?["meta"] is JsonObject om && om.ContainsKey("locale")) && rendered?["meta"]?["locale"] is not null;
        if (field != "translations") return false;
        var authored = original?["meta"]?["translations"] as JsonObject ?? [];
        var inherited = rendered?["meta"]?["translations"] as JsonObject ?? [];
        if (encodedKey is null) return inherited.Any(kv => !authored.ContainsKey(kv.Key));
        var key = encodedKey.Replace("~1", "/").Replace("~0", "~");
        return inherited.ContainsKey(key) && !authored.ContainsKey(key);
    }

    // rebaseEditOperands (:492-509): native edit operands rewritten onto the explainer's spec; null when one is not editable.
    static string? RebaseEditOperands(string fix, Func<string, string> rebase, Func<string, bool> editable)
    {
        var conditional = Conditional().IsMatch(fix);
        var moveToCard = fix.StartsWith("If readers may find the complete detail in a card below the diagram, add ", StringComparison.Ordinal);
        var repository = fix.StartsWith("add the pinned repository metadata or remove ", StringComparison.Ordinal);
        var rewritten = new StringBuilder();
        var cursor = 0;
        foreach (Match match in EditTokens().Matches(fix))
        {
            if (!match.Groups[3].Success) continue;
            var (separator, action, operand) = (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
            var edit = action.Length > 0 && (separator == "" || (separator == ", " && conditional) || (separator == " or " && repository) || (separator == " and " && cursor > 0));
            if (!edit && !(moveToCard && separator == " to " && operand == "/cards")) continue;
            var pointer = operand.EndsWith('.') ? operand[..^1] : operand;
            if (!editable(pointer)) return null;
            var start = match.Index + separator.Length + action.Length;
            rewritten.Append(fix, cursor, start - cursor).Append(rebase(pointer));
            cursor = start + pointer.Length;
        }
        return rewritten.Append(fix, cursor, fix.Length - cursor).ToString();
    }

    [GeneratedRegex($@"\AIf (?:""(?:[^""\\]|\\{Dot})*"" is the intended [^,]+ in the source|the source confirms all of these references), ")]
    private static partial Regex ReferenceBundleCondition();
    [GeneratedRegex(@"\AIf the authored row offsets are flexible, ")] private static partial Regex NodePlacementCondition();
    [GeneratedRegex(@"\AIf (?:the authored rows|the listed positions, label anchors, and loop sides) are flexible, apply these edits together: ")]
    private static partial Regex EditsTogetherPrefix();
    [GeneratedRegex(@"\Aif message and region y coordinates are flexible, set ")] private static partial Regex MessageRegionPrefix();
    [GeneratedRegex(@"\Aif (?:these endpoint sides and route presets are optional, remove |those connection label anchors are flexible, apply evidence\.verifiedRepair together \(remove )")]
    private static partial Regex RemovePathsPrefix();

    static string ChangeValue(JsonNode? change) => change is JsonObject o && o.ContainsKey("value") ? Js.Stringify(o["value"]) : "undefined";
    static List<RepairChange> RepairChanges(JsonArray changes) =>
        [.. changes.Select(change => new RepairChange(change.Str("op") ?? "undefined", change.Str("path") ?? "undefined", change?["value"]))];

    static readonly (Func<Regex> Prefix, Func<JsonArray, string> Operands)[] RepairFormats =
    [
        (EditsTogetherPrefix, list => string.Join(", ", list.Select(change => change.Str("op") == "remove"
            ? $"remove {change.Str("path") ?? "undefined"}" : $"set {change.Str("path") ?? "undefined"} to {ChangeValue(change)}"))),
        (MessageRegionPrefix, list => string.Join(", ", list.Select(change => $"{change.Str("path") ?? "undefined"} to {ChangeValue(change)}"))),
        (RemovePathsPrefix, list => string.Join(", ", list.Select(change => change.Str("path") ?? "undefined"))),
    ];

    static readonly (string Condition, string Instruction)[] LongRepairs =
    [
        ("if message and region y coordinates are flexible, ", "run validate sequence <input> --json and apply all changes in evidence.verifiedRepair together"),
        ("If the listed positions, label anchors, and loop sides are flexible, ", "run `validate architecture <input> --quality showcase --json` and apply the edits in evidence.verifiedRepair together"),
        ("if node columns and row offsets are flexible, ", "apply the complete optional-node-placement changes in evidence.verifiedRepair together"),
    ];

    // repairInstruction (diagrams.mjs:557-597): a native fix spelling out the verified repair's whole edit list, rewritten onto the
    // rebased changes. Matched with a null text drops the fix (no editable rebased repair); not matched leaves it to the other rules.
    static (bool Matched, string? Text) RepairInstruction(string fix, string? kind, JsonArray changes, JsonArray? rebased)
    {
        // Match the entire generated operand list, including values and separators. This preserves the original condition and
        // prose after the list.
        var jointCondition = kind switch
        {
            null => null,
            _ when PresentationRepairConditions.TryGetValue(kind, out var presentation) => presentation,
            "optional-reference-bundle" => ReferenceBundleCondition(),
            "optional-card-backed-label" => CardBackedLabel(),
            "optional-node-placement" => NodePlacementCondition(),
            _ => null,
        };
        var condition = jointCondition?.Match(fix) is { Success: true, Length: > 0 } matched ? matched.Value : null;
        if (condition is not null)
        {
            var list = condition + ReferenceRepair.JointEditList(RepairChanges(changes));
            if (fix.StartsWith(list, StringComparison.Ordinal))
                return (true, rebased is null ? null : condition + ReferenceRepair.JointEditList(RepairChanges(rebased)) + fix[list.Length..]);
        }
        foreach (var (prefix, operands) in RepairFormats)
        {
            if (prefix().Match(fix) is not { Success: true, Length: > 0 } start) continue;
            var list = start.Value + operands(changes);
            if (fix.StartsWith(list, StringComparison.Ordinal))
                return (true, rebased is null ? null : start.Value + operands(rebased) + fix[list.Length..]);
        }
        var longRepairs = condition is null ? LongRepairs : [(condition, "apply all changes in evidence.verifiedRepair together."), .. LongRepairs];
        foreach (var (longCondition, instruction) in longRepairs)
        {
            if (!fix.StartsWith(longCondition + instruction, StringComparison.Ordinal)) continue;
            return (true, rebased is null ? null
                : longCondition + "apply all changes in evidence.verifiedRepair from this Explainer diagnostic receipt together, then rerun Explainer validation or delivery.");
        }
        return (false, null);
    }

    /// <summary>inlineDiagramDiagnostic (diagrams.mjs:599-635): a native diagnostic of an inline spec, its pointer and fixes rebased
    /// onto the explainer block.</summary>
    internal static (string Pointer, JsonObject? VerifiedRepair, string? VerifiedRepairAt, List<string> SupportedFixes) InlineDiagramDiagnostic(
        JsonObject entry, string blockPointer, JsonNode? original, JsonNode? rendered = null)
    {
        rendered ??= original;
        var nativePath = entry["subject"]?["path"] is JsonValue p && p.TryGetValue<string>(out var s) ? s : null;
        string Rebase(string pointer) => InlineSpecPointer(blockPointer, pointer);
        var evidence = entry["evidence"] as JsonObject;
        var repair = evidence?["verifiedRepair"] as JsonObject;
        var repairAt = evidence?["verifiedRepairAt"];
        bool Editable(string pointer) => !TargetsSyntheticField(pointer, original, rendered);
        var at = repairAt is JsonValue av && av.TryGetValue<string>(out var a) ? a : null;
        var verifiedRepairAt = at is not null && RepairPointer().IsMatch(at) && Editable(at) ? Rebase(at) : null;
        JsonObject? verifiedRepair = null;
        if (repair?["changes"] is JsonArray { Count: > 0 } changes
            && changes.All(change => change?["path"] is JsonValue cp && cp.TryGetValue<string>(out var path) && RepairPointer().IsMatch(path) && Editable(path)))
        {
            verifiedRepair = repair.DeepClone().AsObject();
            foreach (var change in verifiedRepair["changes"]!.AsArray()) change!["path"] = Rebase(change.Str("path")!);
        }
        var siblingSuffix = repairAt.Truthy() ? $", apply the verifiedRepair bundle on {Js.String(repairAt)} together." : null;
        var repairIndex = evidence?["verifiedRepairIndex"] is JsonValue iv && iv.GetValueKind() == System.Text.Json.JsonValueKind.Number && iv.D() == Math.Floor(iv.D());
        var fixes = new List<string>();
        foreach (var fix in (entry["supportedFixes"] as JsonArray ?? []).Select(Js.String))
        {
            if (repair?["changes"] is JsonArray { Count: > 0 } repairChanges
                && RepairInstruction(fix, repair.Str("kind"), repairChanges, verifiedRepair?["changes"] as JsonArray) is (true, var list))
            {
                if (list is not null) fixes.Add(ExplainerCardCondition(list));
                continue;
            }
            if (siblingSuffix is not null && fix.EndsWith(siblingSuffix, StringComparison.Ordinal))
            {
                if (verifiedRepairAt is not null) fixes.Add(ExplainerCardCondition(fix[..^siblingSuffix.Length] + $", apply the verifiedRepair bundle on {verifiedRepairAt} together."));
                continue;
            }
            if (PrimaryList().Match(fix) is { Success: true } primary)
            {
                if (Editable(primary.Groups[1].Value)) fixes.Add($"See the complete replacement list on {Rebase(primary.Groups[1].Value)}.");
                continue;
            }
            if (repairIndex && fix.StartsWith("If ", StringComparison.Ordinal)) { fixes.Add(ExplainerCardCondition(fix)); continue; }
            var code = entry.Str("code");
            if (!string.IsNullOrEmpty(nativePath) && ((code == "schema/type" && fix == $"use {(evidence?.ContainsKey("type") == true ? Js.Stringify(evidence["type"]) : "undefined")} at {nativePath}")
                || (code == "schema/false schema" && fix == $"remove unsupported value at {nativePath}")))
            {
                if (Editable(nativePath)) fixes.Add(fix[..^nativePath.Length] + Rebase(nativePath));
                continue;
            }
            if (RebaseEditOperands(fix, Rebase, Editable) is { } instruction) fixes.Add(ExplainerCardCondition(instruction));
        }
        return (Rebase(nativePath!), verifiedRepair, verifiedRepairAt, fixes);
    }

    /// <summary>authoredDiagnostic (diagrams.mjs:637-702): a native diagnostic pointed at the author's own shorthand row, inline
    /// spec path or source file, or the frozen panel of a patched page.</summary>
    internal static Diagnostic AuthoredDiagnostic(Context context, JsonObject entry, string reason)
    {
        var blockPointer = string.IsNullOrEmpty(context.Pointer) ? "/" : context.Pointer;
        var identity = new JsonObject { ["diagramType"] = context.DiagramType, ["diagram"] = context.Id };
        var nativePath = entry["subject"]?["path"] is JsonValue p && p.TryGetValue<string>(out var s) && s.Length > 0 ? s : "/";
        var evidence = new JsonObject
        {
            ["reason"] = reason, ["example"] = $"Use a valid native {(string.IsNullOrEmpty(context.DiagramType) ? "diagram" : context.DiagramType)} JSON specification.",
            ["native"] = entry.DeepClone(),
        };
        var nativeEvidence = entry["evidence"] as JsonObject;
        var repair = nativeEvidence?["verifiedRepair"] as JsonObject;
        var repairKind = repair?.Str("kind");
        var presentationCard = entry["subject"]?["diagramType"] is JsonValue dt && dt.TryGetValue<string>(out var type)
            && type is "dataflow" or "architecture" or "workflow" or "sequence" or "lifecycle";
        var fixes = (entry["supportedFixes"] as JsonArray ?? []).Select(Js.String).ToList();
        var presentationRepair = (repairKind is not null && PresentationRepairConditions.ContainsKey(repairKind))
            || (presentationCard && repairKind == "optional-card-backed-label")
            || ((nativeEvidence?["verifiedRepairAt"].Truthy() == true || nativeEvidence?["verifiedRepairIndex"] is JsonValue { } index && index.GetValueKind() == System.Text.Json.JsonValueKind.Number && index.D() == Math.Floor(index.D()))
                && fixes.Any(fix => (presentationCard && CardBackedLabel().IsMatch(fix)) || PresentationRepairConditions.Values.Any(condition => condition.IsMatch(fix))));
        if (presentationRepair || context.FrozenPanel is not null || context.External?.Editable == false)
        {
            var native = entry.DeepClone().AsObject();
            var stripped = nativeEvidence?.DeepClone().AsObject() ?? [];
            foreach (var key in new[] { "verifiedRepair", "verifiedRepairAt", "verifiedRepairIndex" }) stripped.Remove(key);
            native["evidence"] = stripped;
            native["supportedFixes"] = new JsonArray();
            evidence["native"] = native;
        }
        if (context.External is { Editable: false } retained) evidence["retainedSource"] = new JsonObject { ["path"] = retained.Path, ["editable"] = false };
        JsonObject target;
        List<string>? supportedFixes;
        if (context.FrozenPanel is { } frozenPanel)
        {
            target = SubjectOf(context, context.External is not null ? $"{blockPointer}/source" : InlineSpecPointer(blockPointer, nativePath));
            evidence["frozenPanel"] = new JsonObject { ["artifact"] = context.SourcePath, ["panelId"] = frozenPanel };
            supportedFixes = [$"Replace panel \"{frozenPanel}\" using archify patch explainer with the corrected block, or rebuild the Explainer from an updated full draft."];
        }
        else if (context.Shorthand is { } shorthand)
        {
            var rowLine = ShorthandRowLine(shorthand.RowMap, nativePath);
            target = rowLine is null ? SubjectOf(context with { Line = shorthand.DirectiveLine }, blockPointer, identity)
                : SubjectOf(context with { SourceMap = null, Line = rowLine + context.LineOffset }, blockPointer, identity);
            supportedFixes = [$"Edit the diagram shorthand on line {Js.String(target["line"])}, then render again.",
                "Use an explicit source= or spec= native diagram to control coordinates and layout."];
        }
        else if (context.External is { } external)
        {
            var origin = context.BlockContext ?? context;
            var originPointer = $"{origin.Pointer}/source";
            var parentLine = SourceLocation(origin.SourceMap, originPointer)?["line"] is { } l && l.Truthy() ? l.DeepClone() : origin.Line is > 0 ? JsonValue.Create(origin.Line.Value) : null;
            var originEvidence = new JsonObject();
            if (!string.IsNullOrEmpty(origin.SourcePath)) originEvidence["input"] = origin.SourcePath;
            originEvidence["path"] = originPointer;
            if (parentLine is not null) originEvidence["line"] = parentLine;
            evidence["origin"] = originEvidence;
            if (external.Editable)
            {
                target = new JsonObject();
                foreach (var (key, value) in identity) if (value is not null) target[key] = value.DeepClone();
                target["component"] = "diagram";
                if (!string.IsNullOrEmpty(context.PanelId)) target["panelId"] = context.PanelId;
                target["input"] = external.Path;
                target["path"] = nativePath;
                if (repair is not null) evidence["verifiedRepair"] = repair.DeepClone();
                if (nativeEvidence?["verifiedRepairAt"].Truthy() == true) evidence["verifiedRepairAt"] = nativeEvidence["verifiedRepairAt"]!.DeepClone();
                if (nativeEvidence?["verifiedRepairIndex"] is JsonValue ri && ri.GetValueKind() == System.Text.Json.JsonValueKind.Number && ri.D() == Math.Floor(ri.D())) evidence["verifiedRepairIndex"] = ri.DeepClone();
                supportedFixes = entry["supportedFixes"] is JsonArray ? [.. fixes.Select(ExplainerCardCondition)] : null;
            }
            else
            {
                target = SubjectOf(context, $"{blockPointer}/source", identity);
                supportedFixes = ["Update the diagram source in a replacement panel, or rebuild the Explainer from the corrected source file."];
            }
        }
        else
        {
            var inline = InlineDiagramDiagnostic(entry, blockPointer, context.Original ?? new JsonObject(), context.Rendered);
            target = SubjectOf(context, inline.Pointer, identity);
            if (inline.VerifiedRepair is not null) evidence["verifiedRepair"] = inline.VerifiedRepair;
            if (inline.VerifiedRepairAt is not null) evidence["verifiedRepairAt"] = inline.VerifiedRepairAt;
            if (nativeEvidence?["verifiedRepairIndex"] is JsonValue ri && ri.GetValueKind() == System.Text.Json.JsonValueKind.Number && ri.D() == Math.Floor(ri.D())) evidence["verifiedRepairIndex"] = ri.DeepClone();
            supportedFixes = inline.SupportedFixes;
        }
        // A rename onto an id the page's text or steps already reference would retarget them (:693-697).
        if (repairKind == "source-confirmed-duplicate-id-rename" && context.ReferencedTargetIds is { } referenced
            && repair!["changes"].AsArrayOrEmpty().Any(change => change?["value"] is JsonValue v && v.TryGetValue<string>(out var value) && referenced().Contains(value)))
        {
            evidence.Remove("verifiedRepair");
            supportedFixes = supportedFixes?.Where(fix => !PresentationRepairConditions[repairKind].IsMatch(fix)).ToList();
        }
        if ((context.BlockContext?.AssembledPointer ?? context.AssembledPointer) is { Length: > 0 } assembledPointer)
            evidence["assembledPath"] = assembledPointer + (evidence.ContainsKey("origin") ? "/source" : Js.String(target["path"]) is var targetPath && targetPath.Length > blockPointer.Length ? targetPath[blockPointer.Length..] : "");
        return new Diagnostic($"explainer/{reason}", entry.Str("severity") == "warning" ? Severity.Warning : Severity.Error, entry.Str("message") ?? "",
            target, evidence, supportedFixes is { Count: > 0 } ? supportedFixes : ["Repair the native diagnostic and render again."], null);
    }

    /// <summary>retainedDiagramShowcaseDiagnostics (diagrams.mjs:704-720): a retained diagram's frozen spec under showcase, its
    /// schema errors first, then its malformed text.</summary>
    internal static List<Diagnostic> RetainedDiagramShowcaseDiagnostics(JsonObject block, JsonNode? spec, Context context)
    {
        var (diagramType, id) = (block.Str("diagramType"), block.Str("id"));
        var nativeContext = context with { DiagramType = diagramType, Id = id, Original = spec };
        var text = EngineeringProfiles.MalformedTextDiagnostics(spec, "source/malformed-text", path => new JsonObject { ["diagramType"] = diagramType, ["path"] = path })
            .Select(entry => AuthoredDiagnostic(nativeContext, entry.ToJson(), "diagram-render")).ToList();
        // ponytail: a retained block always has its frozen spec object; a missing one reports its text diagnostics only.
        if (spec is not JsonObject frozen || diagramType is null) return text;
        try { SchemaValidator.Validate(DiagramTypes.Parse(diagramType), frozen, new DiagnosticSink()); }
        catch (ArchifyDiagnosticException error)
        {
            return [.. error.Diagnostics.Select(entry => AuthoredDiagnostic(nativeContext, entry.ToJson(), "diagram-schema")), .. text];
        }
        return text;
    }

    // rethrowNative (:722-737). `error` is the JS view of what failed: a thrown error ({message, archifyDiagnostics}), a native
    // process's JSON output ({diagnostics}) or a checker receipt ({checks, composition}).
    internal static Exception RethrowNative(JsonObject error, Context context, string reason)
    {
        var details = (error["archifyDiagnostics"] as JsonArray ?? error["diagnostics"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        if (details.Count == 0 && error["checks"] is JsonArray checks)
        {
            details = [.. checks.OfType<JsonObject>().Where(check => !check["ok"].Truthy()).SelectMany(check =>
                (check["details"] is JsonArray { Count: > 0 } d ? d.Select(Js.String) : [$"Native check {Js.String(check["name"])} failed."])
                .Select(message => new JsonObject
                {
                    ["code"] = $"check/{Js.String(check["name"])}", ["severity"] = "error", ["message"] = message, ["evidence"] = check.DeepClone(),
                }))];
            if (details.Count == 0)
            {
                details = [.. (error["composition"]?["issues"] as JsonArray ?? []).OfType<JsonObject>().Where(issue => issue.Str("severity") == "error").Select(issue =>
                {
                    var copy = issue.DeepClone().AsObject();
                    copy["message"] = issue.Str("code") == "composition/desktop-readability" && issue["projectedFontPx"].Truthy()
                        ? $"Text \"{Js.String(issue["text"])}\" on {(issue["owner"]?["kind"].Truthy() == true ? Js.String(issue["owner"]!["kind"]) : "element")} {(issue["owner"]?["id"].Truthy() == true ? Js.String(issue["owner"]!["id"]) : "")} would show at {Js.ToFixed(issue["projectedFontPx"]!.D(), 1)}px, below {Js.String(issue["minimumProjectedFontPx"])}px: the diagram is {Js.Num(Js.Round(issue["viewBoxWidth"]?.D() ?? double.NaN))}px wide and shrinks to {Js.Num(Js.Round((issue["scale"]?.D() ?? double.NaN) * 100))}% on the page. Make it narrower: at most four or five nodes per row, shorter node labels, or phases."
                        : issue["detail"].Truthy() ? Js.String(issue["detail"]) : $"Native quality check {Js.String(issue["code"])} failed.";
                    return copy;
                })];
            }
        }
        if (details.Count > 0) return Throw("Native diagram validation failed.", details.Select(entry => AuthoredDiagnostic(context, entry, reason)));
        const string message = "The native diagram toolchain could not complete this diagram.";
        var diagnostic = AuthoredDiagnostic(context, new JsonObject { ["message"] = message }, reason);
        var text = error["message"].Truthy() ? Js.String(error["message"]) : "[object Object]";
        diagnostic.Evidence["native"] = new JsonObject { ["message"] = text.Length > 1000 ? text[..1000] : text };
        return Throw(message, [diagnostic]);
    }
}
