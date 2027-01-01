using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// One JSON-Pointer edit of a verified repair: `{ op, path, value }` (no `value` for remove).
public sealed record RepairChange(string Op, string Path, JsonNode? Value = null)
{
    public static RepairChange Remove(string path) => new("remove", path);
    public static RepairChange Replace(string path, JsonNode? value) => new("replace", path, value);
    public static RepairChange Add(string path, JsonNode? value) => new("add", path, value);

    public JsonObject ToJson()
    {
        var json = new JsonObject { ["op"] = Op, ["path"] = Path };
        if (Op != "remove") json["value"] = Value?.DeepClone();
        return json;
    }

    public static JsonArray ToJson(IEnumerable<RepairChange> changes) => [.. changes.Select(change => (JsonNode)change.ToJson())];
}

// What a renderer's compile hands back to a probe (the compiled objects of upstream's renderers): `renderSvg()`, the
// legend flag, and for the label-preserving probes `referenceLabelGeometry()` / `endpointRoute(index)`.
public interface IRepairCompiled
{
    string RenderSvg();
    bool HasVisibleLegend { get; }
    ReferenceLabelGeometry? ReferenceLabelGeometry() => null;
    EndpointRoute EndpointRoute(int index) => throw new NotSupportedException("this compile has no endpointRoute");
}

public sealed record EndpointRoute(IReadOnlyList<Pt> Points, string? FromSide, string? ToSide);

// `{ paths, labels, arrowheadMasks, halfStroke(index), coversOwnBend?(index, rect, halfStroke) }`, keyed by relationship index.
public sealed class ReferenceLabelGeometry
{
    public required JsMap<int, CrossingPath> Paths { get; init; }
    public required JsMap<int, LabelRect> Labels { get; init; }
    public IReadOnlySet<string>? ArrowheadMasks { get; init; }
    public required Func<int, double> HalfStroke { get; init; }
    public Func<int, Rect, double, bool>? CoversOwnBend { get; init; }
    // Dataflow: the routed flows, `width` the marker scale; built on demand.
    public Func<List<RoutedRelation>>? RoutedRelations { get; init; }
}

// referenceProbe's options. `Ctx` stands in for `template` and `sourceEvidence` (the port always has the template).
public sealed record ProbeOptions(RenderContext Ctx, string? QualityProfile)
{
    public bool DiscoverFixes { get; init; } = true;
    public bool? HasVisibleLegend { get; init; }
    public Func<IRepairCompiled, bool>? VerifyCompiled { get; init; }
    public Func<ReferenceLabelGeometry?>? BaselineLabelGeometry { get; init; }
    public bool PreserveOwnBends { get; init; }
    public bool IncludeExactResult { get; init; }
    public int MaxProbes { get; init; } = ReferenceRepair.ProbeLimit;
}

public readonly record struct ProbeResult(bool Exact, bool Verified);

// `(candidates, indexOrMutate, field) => …` of referenceProbe: the two call shapes as two methods.
public sealed class ReferenceProbe
{
    readonly JsonObject diagram;
    readonly string collection;
    readonly Func<RenderContext, IRepairCompiled?> compile;
    readonly ProbeOptions options;
    readonly bool eligible;
    readonly List<(int Index, JsonArray? LabelAt)> authoredLabels;
    ReferenceLabelGeometry? baselineLabels;
    bool baselineRead;
    int probes;

    // `compile(candidate, { ...options, discoverFixes: false })`: the callback receives the candidate's context and must compile
    // it with discoverFixes off; null is upstream's falsy compile result.
    internal ReferenceProbe(JsonObject diagram, string collection, Func<RenderContext, IRepairCompiled?> compile, ProbeOptions options)
    {
        this.diagram = diagram;
        this.collection = collection;
        this.compile = compile;
        this.options = options;
        eligible = ReferenceRepair.CanProbeSceneRepairs(diagram, options.DiscoverFixes);
        authoredLabels = [];
        if (eligible && options.BaselineLabelGeometry is not null && diagram[collection] is JsonArray edges)
        {
            for (var index = 0; index < edges.Count; index++)
            {
                if (edges[index] is JsonObject edge && edge["label"].Truthy() && Geometry.HasAuthoredLabelPlacement(edge))
                    authoredLabels.Add((index, edge["labelAt"] as JsonArray));
            }
        }
    }

    // `probe(candidates, index, field)`: exactly one candidate value, set on `diagram[collection][index][field]`.
    public bool Verify(IReadOnlyList<string> candidates, int index, string field) => Run(candidates, index, field).Verified;

    public ProbeResult Run(IReadOnlyList<string> candidates, int index, string field)
    {
        if (!eligible || probes >= options.MaxProbes || candidates.Count != 1) return default;
        var value = candidates[0];
        return Probe(candidate => { candidate[collection]![index]![field] = value; return true; });
    }

    // `probe(value, mutate)`: a custom edit; `mutate` returning false rejects the candidate (upstream's `=== false`).
    public bool Verify<T>(T value, Func<JsonObject, T, bool> mutate) => Run(value, mutate).Verified;

    public ProbeResult Run<T>(T value, Func<JsonObject, T, bool> mutate)
    {
        if (!eligible || probes >= options.MaxProbes) return default;
        return Probe(candidate => mutate(candidate, value));
    }

    // `probe(changes, applyRepairChanges)`.
    public bool Verify(IReadOnlyList<RepairChange> changes) =>
        Verify(changes, (candidate, edits) => { ReferenceRepair.ApplyRepairChanges(candidate, edits); return true; });

    ProbeResult Probe(Func<JsonObject, bool> edit)
    {
        probes++;
        var ctx = options.Ctx;
        return ctx.Diagnostics.WithIsolatedRecording(() =>
        {
            var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, diagram);
            if (!edit(candidate)) return default;
            try
            {
                var valid = true;
                try
                {
                    SchemaValidator.Validate(ctx.Type, candidate, ctx.Diagnostics);
                    DiagramLoader.ValidateCrossCollectionContracts(ctx.Type, candidate, ctx.Diagnostics);
                    EngineeringProfiles.Validate(ctx.Type, candidate, ctx.Diagnostics);
                }
                catch (ArchifyDiagnosticException error) when (options.IncludeExactResult && error.Diagnostics.Count > 0)
                {
                    // Existing exact advice can still use the compiled scene verdict.
                    valid = false;
                }
                var candidateCtx = ctx.ForCandidate(candidate);
                var compiled = compile(candidateCtx);
                if (compiled is null || (options.VerifyCompiled is not null && !options.VerifyCompiled(compiled))) return default;
                if (options.BaselineLabelGeometry is not null)
                {
                    if (!baselineRead) { baselineLabels = options.BaselineLabelGeometry(); baselineRead = baselineLabels is not null; }
                    var candidateLabels = compiled.ReferenceLabelGeometry();
                    if (baselineLabels is null || candidateLabels is null
                        || !ReferenceRepair.ReferenceLabelsPreserved(authoredLabels, baselineLabels, candidateLabels, options.PreserveOwnBends)) return default;
                }
                var svg = compiled.RenderSvg();
                if ((options.HasVisibleLegend ?? compiled.HasVisibleLegend) && !svg.Contains(" data-legend=\"\"", StringComparison.Ordinal)) return default;
                var checkedReport = ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(candidateCtx, svg, Utils.RenderCards(candidate["cards"] as JsonArray)));
                var verified = valid && ReferenceRepair.CleanRepairCheck(checkedReport, options.QualityProfile);
                return new ProbeResult(options.IncludeExactResult && ReferenceRepair.ExactSceneCheck(checkedReport, options.QualityProfile), verified);
            }
            catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
            {
                return default;
            }
        });
    }
}

// reference-repair.mjs at v3.3.5 (with repair-text.mjs jointEditList). The pure candidate search (:17-72) is ReferenceCandidates.
public static class ReferenceRepair
{
    public const int RepairLimit = 200;
    public const int ProbeLimit = 4;
    const double LabelAttachmentDistance = 20;
    const int MaxAvailableIds = 24;

    // `template && discoverFixes !== false && referenceSceneSize(diagram) <= REPAIR_LIMIT`; the port always has the template.
    public static bool CanProbeSceneRepairs(JsonObject diagram, bool discoverFixes) =>
        discoverFixes && ReferenceCandidates.ReferenceSceneSize(diagram) <= RepairLimit;

    // The ids declared exactly once, in declaration order.
    public static (List<string> Ids, string? RepairSearchSkipped) EndpointReferenceSearch(JsonObject diagram, string collection)
    {
        var counts = new JsMap<string, int>();
        foreach (var node in diagram[collection].AsArrayOrEmpty())
        {
            if (node.Str("id") is { } id) counts.Set(id, counts.Get(id) + 1);
        }
        return ([.. counts.Keys.Where(id => counts.Get(id) == 1)],
            ReferenceCandidates.ReferenceSceneSize(diagram) > RepairLimit ? "scene-size-limit" : null);
    }

    public static bool RepairOutputIsClean(string html, string? qualityProfile) => CleanRepairCheck(ArtifactChecker.Check(html), qualityProfile);

    public static bool CleanRepairCheck(JsonObject report, string? qualityProfile)
    {
        var composition = report.Obj("composition");
        var issues = composition.Arr("issues").AsArrayOrEmpty().ToList();
        var metrics = composition.Obj("metrics");
        return report["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var passed) && passed && (qualityProfile == "showcase"
            ? issues.Count == 0 && metrics.Num("desktopReadabilityIssues") == 0 && metrics.Num("viewportHeightIssues") == 0
            : issues.All(issue => issue.Str("severity") != "error"));
    }

    public static bool ExactSceneCheck(JsonObject report, string? qualityProfile)
    {
        var metrics = report.Obj("composition").Obj("metrics");
        return report["ok"].Truthy() && (qualityProfile != "showcase"
            || (metrics.Num("desktopReadabilityIssues") == 0 && metrics.Num("viewportHeightIssues") == 0));
    }

    internal static bool ReferenceLabelsPreserved(IReadOnlyList<(int Index, JsonArray? LabelAt)> authoredLabels,
        ReferenceLabelGeometry before, ReferenceLabelGeometry after, bool preserveOwnBends)
    {
        foreach (var pair in after.ArrowheadMasks ?? new HashSet<string>())
        {
            if (before.ArrowheadMasks?.Contains(pair) != true) return false;
        }
        foreach (var (index, labelAt) in authoredLabels)
        {
            var rect = after.Labels.Get(index);
            var path = after.Paths.Get(index);
            if (rect is null || path is null
                || (labelAt is not null && (!SameNumber(rect.Lx, labelAt[0]) || !SameNumber(rect.Ly, labelAt[1])))) return false;
            var distance = RouteCrossings.DrawnPathRectClearance(path, rect);
            var halfStroke = after.HalfStroke(index);
            var next = new PinnedLabelScene<int>(rect, distance, after.Paths);
            var previousRect = before.Labels.Get(index);
            if (previousRect is null)
            {
                if (after.CoversOwnBend?.Invoke(index, rect, halfStroke) == true
                    || !RouteCrossings.PinnedLabelFitsNewRoute(index, next, 0, LabelAttachmentDistance)) return false;
                continue;
            }
            var previousDistance = RouteCrossings.DrawnPathRectClearance(before.Paths.Get(index)!, previousRect);
            if (distance < Math.Min(previousDistance, halfStroke)
                || distance > Math.Max(LabelAttachmentDistance, previousDistance + 0.5)
                || (preserveOwnBends && after.CoversOwnBend?.Invoke(index, rect, halfStroke) == true
                    && before.CoversOwnBend?.Invoke(index, previousRect, before.HalfStroke(index)) != true)
                || RouteCrossings.HasNewPinnedLabelCompetitor(index, new PinnedLabelScene<int>(previousRect, previousDistance, before.Paths), next))
            {
                return false;
            }
        }
        return true;
    }

    // `rect.lx !== labelAt[0]`: a missing anchor or a non-number entry never equals.
    static bool SameNumber(double? value, JsonNode? authored) =>
        value is { } number && authored is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number && v.D() == number;

    public static ReferenceProbe ReferenceProbe(JsonObject diagram, string collection, Func<RenderContext, IRepairCompiled?> compile, ProbeOptions options) =>
        new(diagram, collection, compile, options);

    public static void ApplyRepairChanges(JsonObject candidate, IEnumerable<RepairChange> changes)
    {
        foreach (var (op, path, value) in changes)
        {
            var parts = path[1..].Split('/').Select(key => key.Replace("~1", "/").Replace("~0", "~")).ToList();
            var field = parts[^1];
            parts.RemoveAt(parts.Count - 1);
            JsonNode target = candidate;
            foreach (var key in parts) target = Step(target, key)!;
            if (target is JsonArray list)
            {
                if (op == "remove") list.RemoveAt(ArrayIndex(field));
                else if (op == "add") list.Insert(field == "-" ? list.Count : ArrayIndex(field), value?.DeepClone());
                else list[ArrayIndex(field)] = value?.DeepClone();
            }
            else if (op == "remove") target.AsObject().Remove(field);
            else target.AsObject()[field] = value?.DeepClone();
        }
    }

    static JsonNode? Step(JsonNode node, string key) => node is JsonArray list ? list[ArrayIndex(key)] : node[key];

    static int ArrayIndex(string key) => int.Parse(key, NumberStyles.None, CultureInfo.InvariantCulture);

    // repair-text.mjs jointEditList.
    public static string JointEditList(IEnumerable<RepairChange> changes)
    {
        var edits = changes.Select(change => change.Op == "add" ? $"add {Js.Stringify(change.Value)} at {change.Path}"
            : change.Op == "remove" ? $"remove {change.Path}" : $"set {change.Path} to {Js.Stringify(change.Value)}");
        return $"apply these edits together: {string.Join(", ", edits)}";
    }

    public static string RepairInstruction(string condition, IReadOnlyList<RepairChange> changes) =>
        changes.Count > 8 ? $"{condition}apply all changes in evidence.verifiedRepair together." : $"{condition}{JointEditList(changes)}.";

    // The order of two JSON Pointers by the authored document: array positions, then object key order.
    public static double CompareAuthoredPointers(JsonObject diagram, string? left, string? right)
    {
        var leftParts = (left ?? "undefined")[1..].Split('/');
        var rightParts = (right ?? "undefined")[1..].Split('/');
        JsonNode? owner = diagram;
        for (var index = 0; index < leftParts.Length; index++)
        {
            var key = leftParts[index];
            var other = index < rightParts.Length ? rightParts[index] : null;
            if (key != other)
            {
                if (owner is JsonArray) return Js.ToNumber(key) - (other is null ? double.NaN : Js.ToNumber(other));
                var keys = (owner ?? throw new InvalidOperationException("Cannot convert undefined or null to object")).AsObject()
                    .Select(entry => entry.Key).ToList();
                return keys.IndexOf(key) - (other is null ? -1 : keys.IndexOf(other));
            }
            owner = owner is JsonArray list ? (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var at) && at < list.Count ? list[at] : null)
                : owner?[key];
        }
        return 0;
    }

    public static void AddVerifiedSceneRepair(JsonObject diagram, IReadOnlyList<Diagnostic> diagnostics, string kind,
        IReadOnlyList<RepairChange> changes, string condition, IReadOnlyList<Diagnostic>? affected = null, Diagnostic? primary = null)
    {
        var ordered = (affected ?? diagnostics).ToList();
        Js.Sort(ordered, (a, b) => CompareAuthoredPointers(diagram, a.Path, b.Path));
        primary ??= ordered[0];
        var primaryPointer = primary.Path;
        var primaryIndex = IndexOf(diagnostics, primary);
        var sharedPrimaryPointer = diagnostics.Where((_, index) => index != primaryIndex).Any(entry => entry.Path == primaryPointer);
        foreach (var diagnostic in ordered)
        {
            diagnostic.DefaultFixes();
            if (ReferenceEquals(diagnostic, primary))
            {
                diagnostic.Evidence["verifiedRepair"] = new JsonObject
                {
                    ["kind"] = kind, ["scope"] = $"complete-{diagram.Str("diagram_type") ?? "undefined"}-compile", ["changes"] = RepairChange.ToJson(changes),
                };
                diagnostic.SupportedFixes.Insert(0, RepairInstruction(condition, changes));
            }
            else if (sharedPrimaryPointer)
            {
                diagnostic.Evidence["verifiedRepairIndex"] = (double)primaryIndex;
                diagnostic.SupportedFixes.Insert(0, $"{condition}apply the verifiedRepair bundle in diagnostics[{primaryIndex}] together.");
            }
            else
            {
                if (primaryPointer is not null) diagnostic.Evidence["verifiedRepairAt"] = primaryPointer;
                diagnostic.SupportedFixes.Insert(0, $"{condition}apply the verifiedRepair bundle on {primaryPointer ?? "undefined"} together.");
            }
        }
    }

    public static int IndexOf(IReadOnlyList<Diagnostic> diagnostics, Diagnostic diagnostic)
    {
        for (var index = 0; index < diagnostics.Count; index++) if (ReferenceEquals(diagnostics[index], diagnostic)) return index;
        return -1;
    }

    public static void AddFixedLegendRepair(JsonObject diagram, Diagnostic diagnostic, double height, Func<IReadOnlyList<RepairChange>, bool> verifyChanges)
    {
        var viewBox = diagram.Obj("meta").Arr("viewBox");
        var width = viewBox?.Count > 0 ? viewBox[0] : null;
        var oldHeight = viewBox?.Count > 1 && viewBox[1] is JsonValue h ? h.D() : double.NaN;
        IReadOnlyList<RepairChange> resize = [RepairChange.Replace("/meta/viewBox", new JsonArray(width?.DeepClone(), height))];
        if (double.IsFinite(height) && height > oldHeight && verifyChanges(resize))
        {
            AddVerifiedSceneRepair(diagram, [diagnostic], "optional-viewbox-size", resize, "If the canvas can grow, ");
            return;
        }
        IReadOnlyList<RepairChange> remove = [RepairChange.Remove("/meta/viewBox")];
        if (verifyChanges(remove)) AddVerifiedSceneRepair(diagram, [diagnostic], "optional-viewbox-removal", remove, "If the canvas dimensions can change, ");
    }

    static readonly HashSet<string> EndpointSides = new(StringComparer.Ordinal) { "top", "bottom", "left", "right" };

    static string? ReplacementSide(JsonObject evidence)
    {
        var from = evidence.Arr("from");
        var to = evidence.Arr("to");
        var sign = evidence.Str("authoredField") == "fromSide" ? 1 : -1;
        var dx = (to![0]!.D() - from![0]!.D()) * sign;
        var dy = (to[1]!.D() - from[1]!.D()) * sign;
        if (Math.Abs(dy) <= 0.0001 && Math.Abs(dx) > 0.0001) return dx > 0 ? "right" : "left";
        if (Math.Abs(dx) <= 0.0001 && Math.Abs(dy) > 0.0001) return dy > 0 ? "bottom" : "top";
        return null;
    }

    static bool RouteKeepsSides(EndpointRoute route) =>
        EndpointSides.Contains(route.FromSide ?? "") && EndpointSides.Contains(route.ToSide ?? "")
        && Geometry.NormalizeRoutePoints(route.Points).Count >= 2 && Geometry.RouteHonorsEndpointSides(route.Points, route.FromSide, route.ToSide);

    public static void AddEndpointSideRepair(JsonObject diagram, string collection, IReadOnlyList<Diagnostic> diagnostics,
        Func<RenderContext, IRepairCompiled?> compile, ProbeOptions options)
    {
        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
        if (errors.Count == 0 || options.BaselineLabelGeometry is null || !CanProbeSceneRepairs(diagram, options.DiscoverFixes)) return;
        var loop = errors.FirstOrDefault(diagnostic => diagnostic.Code == "layout/self-loop-ports");
        if (loop is not null && diagram.Str("diagram_type") == "architecture")
        {
            var index = loop.Subject.Num("index");
            var edge = index is { } i && i >= 0 && i == Math.Floor(i) && (int)i < (diagram[collection] as JsonArray)?.Count
                ? diagram[collection]![(int)i] as JsonObject : null;
            if (edge is null || edge.Str("from") != edge.Str("to")
                ||!errors.All(diagnostic => ReferenceEquals(diagnostic, loop)
                    || (diagnostic.Code == "composition/short-interior-segment"
                        && diagnostic.Subject.Str("collection") == collection && diagnostic.Subject.Num("index") == index))) return;
            var edgeIndex = (int)index!.Value;
            var pins = new[] { "fromSide", "toSide" }.Where(field => edge.ContainsKey(field) && EndpointSides.Contains(edge.Str(field) ?? "")).ToList();
            if (pins.Count == 0) return;
            var edgePath = $"/{collection}/{edgeIndex}";
            var minimumPx = loop.Evidence.Num("minimumPx") ?? double.NaN;
            var probe = new ReferenceProbe(diagram, collection, compile, options with
            {
                PreserveOwnBends = true,
                VerifyCompiled = compiled =>
                {
                    var route = compiled.EndpointRoute(edgeIndex);
                    if (Geometry.NormalizeRoutePoints(route.Points).Count < 2 || !EndpointSides.Contains(route.FromSide ?? "")
                        || !EndpointSides.Contains(route.ToSide ?? "")) return false;
                    var (start, end) = (route.Points[0], route.Points[^1]);
                    return Js.Hypot(end.X - start.X, end.Y - start.Y) >= minimumPx
                        && Geometry.RouteHonorsEndpointSides(route.Points, route.FromSide, route.ToSide);
                },
            });
            List<List<string>> fieldSets = [.. pins.Select(field => new List<string> { field })];
            if (pins.Count == 2) fieldSets.Add(pins);
            foreach (var fields in fieldSets)
            {
                List<RepairChange> changes = [.. fields.Select(field => RepairChange.Remove($"{edgePath}/{field}"))];
                if (!probe.Verify(changes)) continue;
                loop.Subject["path"] = changes[0].Path;
                foreach (var diagnostic in errors)
                {
                    if (!ReferenceEquals(diagnostic, loop) && diagnostic.Subject["path"] is null) diagnostic.Subject["path"] = edgePath;
                }
                AddVerifiedSceneRepair(diagram, diagnostics, "optional-endpoint-sides", changes, "If the authored endpoint sides are flexible, ",
                    errors, loop);
                break;
            }
            return;
        }
        if (!errors.All(diagnostic => diagnostic.Code == "clean-flow/endpoint-side-direction" && diagnostic.Evidence.Str("sideOrigin") == "authored")) return;
        var indices = new JsSet<double>();
        foreach (var diagnostic in errors) indices.Add(diagnostic.Subject.Num("index") ?? double.NaN);
        if (indices.Count > 4) return;
        string PathFor(Diagnostic diagnostic) =>
            $"/{collection}/{Js.Num(diagnostic.Subject.Num("index") ?? double.NaN)}/{diagnostic.Evidence.Str("authoredField") ?? "undefined"}";
        var sites = new JsMap<string, Diagnostic>();
        foreach (var diagnostic in errors) sites.Set(PathFor(diagnostic), diagnostic);
        if (sites.Count > 8) return;
        var paths = sites.Keys.ToList();
        Js.Sort(paths, (a, b) => CompareAuthoredPointers(diagram, a, b));
        var sideProbe = new ReferenceProbe(diagram, collection, compile, options with
        {
            PreserveOwnBends = true,
            // Named routes and via can bypass inferred-side validation after removal.
            // The candidate must still leave and enter the resolved ports correctly.
            VerifyCompiled = compiled => indices.All(index => RouteKeepsSides(compiled.EndpointRoute((int)index))),
        });
        List<RepairChange> edits = [.. paths.Select(RepairChange.Remove)];
        if (!sideProbe.Verify(edits))
        {
            var sides = paths.Select(path => ReplacementSide(sites.Get(path)!.Evidence)).ToList();
            if (sides.Any(side => side is null)) return;
            edits = [.. paths.Select((path, at) => RepairChange.Replace(path, sides[at]))];
            if (!sideProbe.Verify(edits)) return;
        }
        foreach (var diagnostic in errors) diagnostic.Subject["path"] = PathFor(diagnostic);
        AddVerifiedSceneRepair(diagram, errors, "optional-endpoint-sides", edits, "If the authored endpoint sides are flexible, ");
    }

    // A reference site: the missing id, an optional suffix kept after a replaced id, and extra evidence once verified.
    public sealed record ReferenceSite(string? Id, string? Suffix = null, Func<string, JsonObject>? VerifiedEvidence = null);

    public static HashSet<Diagnostic> GroupedReferenceDiagnostics(IEnumerable<Diagnostic> diagnostics, Func<Diagnostic, ReferenceSite?> reference)
    {
        var byMissingId = new JsMap<string, JsMap<string, Diagnostic>>();
        foreach (var diagnostic in diagnostics)
        {
            var id = reference(diagnostic)?.Id;
            if (string.IsNullOrEmpty(id)) continue;
            if (!byMissingId.Has(id)) byMissingId.Set(id, new JsMap<string, Diagnostic>());
            byMissingId.Get(id)!.Set(PathKey(diagnostic.Path), diagnostic);
        }
        var grouped = new HashSet<Diagnostic>(ReferenceEqualityComparer.Instance);
        // Joint repairs handle these references. Editing one site would leave
        // another unresolved in the complete scene.
        foreach (var sites in byMissingId.Values)
        {
            if (byMissingId.Count > 1 || sites.Count >= 2)
            {
                foreach (var diagnostic in sites.Values) grouped.Add(diagnostic);
            }
        }
        return grouped;
    }

    // A Map key for `subject.path`, which may be undefined.
    static string PathKey(string? path) => path is null ? "\0undefined" : "s" + path;
    static string? PathOf(string key) => key == "\0undefined" ? null : key[1..];

    // `verifyReference(changes, mutate)`: the probe's custom-edit form.
    public delegate bool VerifyChanges(IReadOnlyList<RepairChange> changes, Func<JsonObject, IReadOnlyList<RepairChange>, bool> mutate);

    public static HashSet<Diagnostic> AddReferenceBundles(JsonObject diagram, string collection, IReadOnlyList<Diagnostic> diagnostics,
        Func<Diagnostic, ReferenceSite?> reference, string role, string? verifiedField, VerifyChanges verifyReference,
        Func<JsonObject, IReadOnlyList<RepairChange>, bool>? valid = null, bool bundleDistinctIds = true)
    {
        var repeated = new HashSet<Diagnostic>(ReferenceEqualityComparer.Instance);
        var declared = diagram[collection] as JsonArray ?? [];
        if (diagnostics.Count == 0 || declared.Count == 0 || ReferenceCandidates.ReferenceSceneSize(diagram) > RepairLimit) return repeated;
        var ids = new JsSet<string>();
        foreach (var node in declared) ids.Add(node.Str("id") ?? "\0undefined");
        if (declared.Count != ids.Count) return repeated;
        var declaredIds = ids.Where(id => id != "\0undefined").ToList();

        var byMissingId = new JsMap<string, JsMap<string, (Diagnostic Diagnostic, ReferenceSite Site)>>();
        foreach (var diagnostic in diagnostics)
        {
            var site = reference(diagnostic);
            if (site is null || string.IsNullOrEmpty(site.Id) || ids.Has(site.Id)) continue;
            if (!byMissingId.Has(site.Id)) byMissingId.Set(site.Id, new());
            byMissingId.Get(site.Id)!.Set(PathKey(diagnostic.Path), (diagnostic, site));
        }
        bool Mutate(JsonObject candidate, IReadOnlyList<RepairChange> edits)
        {
            ApplyRepairChanges(candidate, edits);
            return valid?.Invoke(candidate, edits) ?? true;
        }
        // Independent misspellings can leave each other unresolved in single-ID
        // probes. Try one complete patch when every ID has unique spelling evidence.
        if (bundleDistinctIds && byMissingId.Count > 1)
        {
            var groups = byMissingId.Entries.Select(entry =>
                (Sites: entry.Value, Candidates: declaredIds.Where(id => ReferenceCandidates.OneEditAway(entry.Key, id)).ToList())).ToList();
            if (groups.All(group => group.Candidates.Count == 1))
            {
                var byPath = new JsMap<string, (Diagnostic Diagnostic, ReferenceSite Site, string Id)>();
                foreach (var (sites, candidates) in groups)
                {
                    foreach (var (path, (diagnostic, site)) in sites.Entries) byPath.Set(path, (diagnostic, site, candidates[0]));
                }
                var paths = byPath.Keys.ToList();
                Js.Sort(paths, (a, b) => CompareAuthoredPointers(diagram, PathOf(a), PathOf(b)));
                List<RepairChange> changes = [.. paths.Select(path =>
                {
                    var (_, site, id) = byPath.Get(path);
                    return RepairChange.Replace(PathOf(path) ?? "undefined", id + (site.Suffix ?? ""));
                })];
                if (verifyReference(changes, Mutate))
                {
                    List<Diagnostic> affected = [.. paths.Select(path =>
                    {
                        var (diagnostic, site, id) = byPath.Get(path);
                        if (!string.IsNullOrEmpty(verifiedField)) diagnostic.Evidence[verifiedField] = id;
                        if (site.VerifiedEvidence is not null) Assign(diagnostic.Evidence, site.VerifiedEvidence(id));
                        return diagnostic;
                    })];
                    AddVerifiedSceneRepair(diagram, diagnostics, "optional-reference-bundle", changes,
                        "If the source confirms all of these references, ", affected);
                    return new HashSet<Diagnostic>(affected, ReferenceEqualityComparer.Instance);
                }
            }
        }
        foreach (var (missingId, sites) in byMissingId.Entries)
        {
            if (sites.Count < 2) continue;
            foreach (var (diagnostic, _) in sites.Values)
            {
                repeated.Add(diagnostic);
                diagnostic.DefaultFixes($"Check the source for the intended {role} before replacing this reference.");
            }
            // An individual group cannot repair a scene with other unknown IDs.
            if (byMissingId.Count > 1) continue;
            var spellingCandidates = declaredIds.Where(id => ReferenceCandidates.OneEditAway(missingId, id)).ToList();
            if (spellingCandidates.Count != 1) continue;
            var id = spellingCandidates[0];
            var paths = sites.Keys.ToList();
            Js.Sort(paths, (a, b) => CompareAuthoredPointers(diagram, PathOf(a), PathOf(b)));
            List<RepairChange> changes = [.. paths.Select(path => RepairChange.Replace(PathOf(path) ?? "undefined", id + (sites.Get(path).Site.Suffix ?? "")))];
            if (!verifyReference(changes, Mutate)) continue;
            List<Diagnostic> affected = [.. paths.Select(path =>
            {
                var (diagnostic, site) = sites.Get(path);
                diagnostic.Evidence[verifiedField ?? "undefined"] = id;
                if (site.VerifiedEvidence is not null) Assign(diagnostic.Evidence, site.VerifiedEvidence(id));
                return diagnostic;
            })];
            AddVerifiedSceneRepair(diagram, diagnostics, "optional-reference-bundle", changes,
                $"If {Js.Stringify(id)} is the intended {role} in the source, ", affected);
        }
        return repeated;
    }

    // Object.assign(target, source).
    static void Assign(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source) target[key] = value?.DeepClone();
    }

    static IEnumerable<RepairChange> AppendCardChanges(JsonObject diagram, List<JsonObject> cards) =>
        diagram["cards"] is not JsonArray existing
            ? [RepairChange.Add("/cards", new JsonArray([.. cards]))]
            : cards.Select((card, offset) => RepairChange.Add($"/cards/{existing.Count + offset}", card));

    // `text.normalize('NFC').trim().replace(/\s+/gu, ' ')`.
    static string NormalizedCardTitle(string? text)
    {
        var trimmed = Js.Trim((text ?? "undefined").Normalize(NormalizationForm.FormC));
        var builder = new StringBuilder(trimmed.Length);
        var space = false;
        foreach (var ch in trimmed)
        {
            if (Js.IsSpace(ch)) { space = true; continue; }
            if (space) { builder.Append(' '); space = false; }
            builder.Append(ch);
        }
        return builder.ToString();
    }

    public static bool AddCardBackedSublabelRepair(JsonObject diagram, string collection, IReadOnlyList<Diagnostic> diagnostics,
        string role, Func<IReadOnlyList<RepairChange>, bool> verifyReference, IReadOnlyList<Diagnostic>? affected = null)
    {
        affected ??= diagnostics;
        if (affected.Count == 0 || ReferenceCandidates.ReferenceSceneSize(diagram) > RepairLimit) return false;
        if (diagram.ContainsKey("cards") && diagram["cards"] is not JsonArray) return false;
        var declarations = diagram[collection] as JsonArray ?? [];
        var counts = new JsMap<string, int>();
        foreach (var declaration in declarations)
        {
            var title = NormalizedCardTitle(declaration.Str("label"));
            counts.Set(title, counts.Get(title) + 1);
        }
        var titles = new JsSet<string>();
        foreach (var card in diagram["cards"].AsArrayOrEmpty()) titles.Add(NormalizedCardTitle(card.Str("title")));
        var changes = new List<RepairChange>();
        var cards = new List<JsonObject>();
        foreach (var diagnostic in affected)
        {
            var path = diagnostic.Path ?? "undefined";
            var declaration = declarations[int.Parse(path.Split('/')[2], CultureInfo.InvariantCulture)]!;
            var label = declaration.Str("label");
            var title = NormalizedCardTitle(label);
            if (title.Length == 0 || counts.Get(title) != 1 || titles.Has(title)) return false;
            titles.Add(title);
            changes.Add(RepairChange.Remove(path));
            cards.Add(new JsonObject { ["dot"] = "slate", ["title"] = label, ["items"] = new JsonArray(declaration["sublabel"]?.DeepClone()) });
        }
        changes.AddRange(AppendCardChanges(diagram, cards));
        if (!verifyReference(changes)) return false;
        AddVerifiedSceneRepair(diagram, diagnostics, "optional-card-backed-sublabel", changes,
            $"If readers may find the full {role} detail in cards below the diagram, ", affected);
        return true;
    }

    public static void AddCardBackedLabelRepair(JsonObject diagram, string collection, IReadOnlyList<Diagnostic> diagnostics,
        string role, Func<JsonObject, Diagnostic, bool> fits, Func<IReadOnlyList<RepairChange>, bool> verifyReference)
    {
        if (diagnostics.Count == 0 || ReferenceCandidates.ReferenceSceneSize(diagram) > RepairLimit) return;
        if (diagram.ContainsKey("cards") && diagram["cards"] is not JsonArray) return;
        var declarations = (diagram[collection] as JsonArray ?? []).Select(node => node!.AsObject()).ToList();
        var overflow = new JsMap<string, Diagnostic>();
        foreach (var diagnostic in diagnostics) overflow.Set(PathKey(diagnostic.Path), diagnostic);
        var labelCounts = new JsMap<string, int>();
        for (var index = 0; index < declarations.Count; index++)
        {
            var declaration = declarations[index];
            var finalLabel = NormalizedCardTitle(overflow.Has(PathKey($"/{collection}/{index}/label")) ? declaration.Str("id") : declaration.Str("label"));
            labelCounts.Set(finalLabel, labelCounts.Get(finalLabel) + 1);
        }
        var cardTitles = new JsSet<string>();
        foreach (var card in diagram["cards"].AsArrayOrEmpty()) cardTitles.Add(NormalizedCardTitle(card.Str("title")));
        var changes = new List<RepairChange>();
        var cards = new List<JsonObject>();
        var repaired = new List<(Diagnostic Diagnostic, string Path, string? Id)>();
        for (var index = 0; index < declarations.Count; index++)
        {
            var declaration = declarations[index];
            var id = declaration.Str("id");
            var label = declaration.Str("label");
            var path = $"/{collection}/{index}/label";
            var diagnostic = overflow.Get(PathKey(path));
            if (diagnostic is null) continue;
            var compact = NormalizedCardTitle(id);
            if (id == label || !fits(declaration, diagnostic) || labelCounts.Get(compact) != 1 || cardTitles.Has(compact)) return;
            changes.Add(RepairChange.Replace(path, id));
            cards.Add(new JsonObject { ["dot"] = "slate", ["title"] = id, ["items"] = new JsonArray(label) });
            repaired.Add((diagnostic, path, id));
        }
        if (repaired.Count != overflow.Count) return;
        changes.AddRange(AppendCardChanges(diagram, cards));
        if (!verifyReference(changes)) return;
        var primaryPath = repaired[0].Path;
        for (var index = 0; index < repaired.Count; index++)
        {
            var (diagnostic, _, id) = repaired[index];
            var condition = $"If showing {Js.Stringify(id)} on the {role} with the full label in a detail card is acceptable, ";
            if (index == 0)
            {
                diagnostic.Evidence["verifiedRepair"] = new JsonObject
                {
                    ["kind"] = "optional-card-backed-label", ["scope"] = $"complete-{diagram.Str("diagram_type") ?? "undefined"}-compile",
                    ["changes"] = RepairChange.ToJson(changes),
                };
                diagnostic.SupportedFixes.Insert(0, RepairInstruction(condition, changes));
            }
            else
            {
                diagnostic.Evidence["verifiedRepairAt"] = primaryPath;
                diagnostic.SupportedFixes.Insert(0, $"{condition}apply the verifiedRepair bundle on {primaryPath} together.");
            }
        }
    }

    static void AssignAvailableIds(JsonObject evidence, IReadOnlyList<string> list)
    {
        evidence["availableNodeIds"] = new JsonArray([.. list.Take(MaxAvailableIds).Select(id => (JsonNode?)id)]);
        if (list.Count > MaxAvailableIds) evidence["availableNodeCount"] = (double)list.Count;
    }

    // `rank(eligible, { index, field, otherId })`: the caller's ordering of non-spelling candidates.
    public delegate IEnumerable<string> RankCandidates(IReadOnlyList<string> eligible, int index, string field, string? otherId);

    public static void AddEndpointReferenceRepairs(IReadOnlyList<Diagnostic> diagnostics, string diagramType, IReadOnlyList<string> ids,
        string? repairSearchSkipped, Func<IReadOnlyList<string>, int, string, bool> verifyReference, RankCandidates rank,
        bool allowSelfEdges = false, IReadOnlySet<Diagnostic>? skipVerify = null)
    {
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Code != $"{diagramType}/unknown-endpoint") continue;
            var (subject, evidence) = (diagnostic.Subject, diagnostic.Evidence);
            var path = subject.Str("path") ?? "undefined";
            var endpoint = evidence["endpoint"] is { } e ? Js.PrimitiveString(e) : "undefined";
            var unknownNodeId = evidence.Str("unknownNodeId");
            var sourceCheck = $"Check the source for the intended {endpoint} and validate the diagram after correcting the reference.";
            if (repairSearchSkipped is not null)
            {
                AssignAvailableIds(evidence, ids);
                evidence["repairSearchSkipped"] = repairSearchSkipped;
                evidence.Remove("candidates");
                SetFixes(diagnostic, [sourceCheck]);
                continue;
            }
            var parts = path.Split('/');
            var index = parts.Length > 2 ? Js.ToNumber(parts[2]) : double.NaN;
            var field = parts.Length > 3 ? parts[3] : "undefined";
            var otherId = field == "from" ? subject.Str("to") : subject.Str("from");
            var eligible = allowSelfEdges ? ids.ToList() : ids.Where(id => id != otherId).ToList();
            AssignAvailableIds(evidence, eligible);
            var spellingCandidates = unknownNodeId is null ? [] : eligible.Where(id => ReferenceCandidates.OneEditAway(unknownNodeId, id)).ToList();
            if (spellingCandidates.Count > 1)
            {
                evidence["candidates"] = new JsonArray([.. spellingCandidates.Select(id => (JsonNode?)id)]);
                SetFixes(diagnostic, [$"Check the source to distinguish the declared ids {string.Join(", ", spellingCandidates.Select(id => Js.Stringify(id)))}."]);
                continue;
            }
            var candidates = spellingCandidates.Count > 0 ? spellingCandidates
                : rank(eligible.Where(id => id != otherId).ToList(), (int)index, field, otherId).Take(3).ToList();
            evidence["candidates"] = new JsonArray([.. candidates.Select(id => (JsonNode?)id)]);
            var verified = skipVerify?.Contains(diagnostic) == true ? [] : candidates.Where(id => verifyReference([id], (int)index, field)).ToList();
            if (spellingCandidates.Count > 0 && verified.Count > 0) evidence["verifiedNodeId"] = verified[0];
            SetFixes(diagnostic, verified.Count > 0
                ? [.. verified.Select(id => $"if {Js.Stringify(id)} is the intended {endpoint} in the source, set {path} to verified node id {Js.Stringify(id)}")]
                : [sourceCheck]);
        }
    }

    // `diagnostic.supportedFixes = fixes`.
    static void SetFixes(Diagnostic diagnostic, List<string> fixes)
    {
        diagnostic.FixesOmitted = false;
        diagnostic.SupportedFixes.Clear();
        diagnostic.SupportedFixes.AddRange(fixes);
    }
}
