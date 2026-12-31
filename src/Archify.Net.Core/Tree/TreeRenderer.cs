using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net;

// render-tree.mjs. The module-level flow (line 28 to the final writeDiagram call) becomes one Scene built per render;
// `--layout-json` becomes the LayoutReport on the result and writeDiagram's HTML is returned by the facade.
public sealed class TreeRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var scene = Scene.Compile(ctx, ctx.Diagram["layout"] as JsonObject);
        var svg = scene.RenderSvg();
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(scene.BuildLayoutReport()));
    }

    // layoutJsonMode (render-tree.mjs:861-864): the report from the compiled scene, without renderSvg.
    internal static JsonObject LayoutJson(RenderContext ctx) => Scene.Compile(ctx, ctx.Diagram["layout"] as JsonObject).BuildLayoutReport();

    static class Layout
    {
        public const double Margin = 32;
        public const double Top = 64;
        public const double PadX = 14;
        public const double PadY = 12;
        public const double LabelFont = 13;
        public const double LabelLine = 17;
        public const double SublabelFont = 11;
        public const double SublabelLine = 14;
        public const double RootLabelFont = 14.5;
        public const double ToggleR = 7.5;
    }

    const double ADVANCE = NodeTextFit.WidthFactor;
    const double STACK_GAP = 10;
    const double CENTER_SNAP = 24;
    const double READER_MIN_TEXT = 10;
    const int MAX_COMPARISON_NODES = 48;
    static readonly string[] SUBTREE_HUES = ["backend", "database", "cloud", "frontend", "messagebus", "external"];

    // compileTree's `stackLeafPairs` option: false, true or 'mixed'.
    enum StackLeafPairs { None, Pure, Mixed }

    // `{ stack: [...] }` or `{ single: id }`; width/rowH/spine/offset are written later, as upstream does.
    sealed class Group
    {
        public List<string>? Stack;
        public string? Single;
        public double SpineOffset, Indent, Width, RowH, Spine, Offset;
    }

    // What placeTree returns.
    sealed record Placement(double DepthGap, double[] BandStart, JsMap<string, TreeNode> Placed, List<TreeNode> All, double ContentBottom, double[] ViewBox);

    // The `{ ...node, isRoot, labelFont, ... }` record. Measurement mutates it in place where upstream spreads a copy (no
    // stale copy is read there); placeTree runs more than once, so `placed` holds a Clone per placement as upstream does.
    sealed class TreeNode
    {
        public TreeNode Clone() => (TreeNode)MemberwiseClone();
        public required JsonObject Source;
        public required string Id;
        public string? Parent;
        public required string Label;
        public bool IsRoot, Stacked;
        public double LabelFont, Width, Height, ContentHeight, EvidenceHeader, X, Y;
        public int Depth;
        public List<string> LabelLines = [], SublabelLines = [];
        public double? ToggleAt;
    }

    sealed record Edge(string From, string To, int Index, List<Pt> Points);

    sealed class Scene : IRepairCompiled
    {
        readonly RenderContext ctx;
        readonly bool discoverFixes;
        readonly JsonObject tree;
        readonly JsonObject meta;
        readonly string? locale;
        readonly string direction;
        readonly bool down;
        readonly double gapX, gapY, nodeW, nodeMaxW;
        readonly List<JsonObject> nodes;
        readonly string rootId;
        readonly JsMap<string, List<string>> childrenOf = new();
        readonly JsMap<string, int> depthOf = new();
        readonly JsMap<string, Group> stackOf = new();
        readonly JsMap<string, List<Group>> groupsOf = new();
        readonly JsMap<string, TreeNode> measured = new();
        readonly double[] bandSize;
        readonly double[] bandStart;
        readonly double breadthGap, depthGap;
        readonly JsMap<string, double> span = new();
        readonly JsMap<string, double> rowCenter = new();
        readonly JsMap<string, TreeNode> placed;
        readonly List<TreeNode> all;
        readonly double[] viewBox;
        readonly double contentBottom;
        readonly List<Edge> edges;
        // The `{ from, to, index, change? }` edges of :387-392 as the change marks read them; Edge.Index indexes this list.
        readonly List<JsonObject> reviewEdges;
        readonly ChangeReview changeReview;
        readonly List<LegendEntry> legendEntries;
        readonly JsMap<string, string> hueOf = new();
        readonly JsonObject? layout;
        readonly StackLeafPairs stackLeafPairs;
        readonly string? splitLeafRun;   // the first leaf of the run that balancedLeafStacks cuts in two
        readonly double minimumFont;
        readonly bool readable;
        readonly JsMap<string, double> stemX = new();
        readonly string? qualityProfile;
        readonly JsonArray? authoredBox;
        readonly int maxDepth;
        bool hasPureLeafPair, hasMixedLeafPair;

        static string N(double v) => Js.Num(v);

        // compileTree. `layout` stands for `tree.layout`: the Showcase outline fallback compiles `{ ...tree, layout: { direction: 'right' } }`.
        // `measureText` is not ported: only upstream's Chrome retry passes one (chain decision 8).
        public static Scene Compile(RenderContext ctx, JsonObject? layout, StackLeafPairs stackLeafPairs = StackLeafPairs.None, bool discoverFixes = true, string? splitLeafRun = null)
        {
            var scene = new Scene(ctx, layout, stackLeafPairs, discoverFixes, splitLeafRun);
            return scene.ShowcaseFallback() ?? scene;
        }

        // compileTree's return `hasVisibleLegend` (:846).
        public bool HasVisibleLegend => legendEntries.Count > 0 && meta.Obj("legend").Str("mode") != "hidden";

        // `referenceProbe(tree, 'nodes', compileTree, { template, sourceEvidence, qualityProfile, discoverFixes, ... })`
        // (:30, :646): the candidate compiles with its own layout and discoverFixes off.
        ReferenceProbe Probe(bool? hasVisibleLegend = null) => ReferenceRepair.ReferenceProbe(tree, "nodes",
            candidate => Compile(candidate, candidate.Diagram["layout"] as JsonObject, discoverFixes: false),
            new ProbeOptions(ctx, qualityProfile) { DiscoverFixes = discoverFixes, HasVisibleLegend = hasVisibleLegend });

        // The block between chooseTreePlacement and the edges. It runs here, after the constructor, because the only step
        // in between that can fail is the canvas check, which needs an authored viewBox, and this block needs none.
        Scene? ShowcaseFallback()
        {
            if (!(qualityProfile == "showcase" && stackLeafPairs == StackLeafPairs.None && splitLeafRun is null && down && authoredBox is null
                && !(layout?.Any(entry => entry.Key != "direction") ?? false))) return null;
            if (readable) return BalancedLeafStacks();
            var legend = Legend.LegendFootprint(legendEntries, double.PositiveInfinity, 11);
            bool FitsNarrower(Scene candidate)
            {
                var frame = candidate.viewBox;
                return frame[0] < viewBox[0]
                    && DesktopReadability.MeetsDesktopReadabilityFloor(frame[0], frame[1], minimumFont, READER_MIN_TEXT)
                    && legend.MinWidth <= frame[0] - 2 * Layout.Margin;
            }

            // Compact leaf-only pairs first so trees that already fit keep their wide-layout aspect ratio; stack mixed
            // pairs only if still unreadable.
            if (hasPureLeafPair)
            {
                var candidate = Compile(ctx, layout, StackLeafPairs.Pure, discoverFixes);
                if (FitsNarrower(candidate)) return candidate;
            }
            if (hasMixedLeafPair)
            {
                var candidate = Compile(ctx, layout, StackLeafPairs.Mixed, discoverFixes);
                if (FitsNarrower(candidate)) return candidate;
            }

            // A fan of wide subtrees may have no more leaf lists to compact. An automatic tree can use the same hierarchy
            // as a scrollable outline.
            if (layout?["direction"] is null)
            {
                try
                {
                    var candidate = Compile(ctx, new JsonObject { ["direction"] = "right" }, StackLeafPairs.None, discoverFixes);
                    if (FitsNarrower(candidate)) return candidate;
                }
                catch (ArchifyDiagnosticException)
                {
                    // A failed optional placement leaves the original layout in place.
                }
            }
            return null;
        }

        // balancedLeafStacks. Only the stack reaching the bottom can shorten this drawing. Try it once, preserving two contiguous lists
        // of at least three siblings each.
        Scene? BalancedLeafStacks()
        {
            var chrome = DesktopReadability.DESKTOP_FIXED_VERTICAL_CHROME_PX;
            if (all.Count > MAX_COMPARISON_NODES
                || viewBox[1] * READER_MIN_TEXT / minimumFont <= DesktopReadability.DESKTOP_READABILITY_VIEWPORT.Height - (chrome.Body + chrome.Header + chrome.Diagram)) return null;
            var last = all.Aggregate((a, b) => a.Y + a.Height >= b.Y + b.Height ? a : b);
            if (stackOf.Get(last.Id) is not { Stack: { Count: >= 6 } stack } group) return null;
            try
            {
                return ctx.Diagnostics.WithIsolatedRecording(() =>
                {
                    var candidate = Compile(ctx, layout, discoverFixes: false, splitLeafRun: stack[0]);
                    var (width, height) = (candidate.viewBox[0], candidate.viewBox[1]);
                    if (!candidate.readable || height + group.RowH > viewBox[1]
                        || DesktopReadability.ProjectedNodeTextPx(minimumFont, width) < DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX || !candidate.ClearBranches()) return null;
                    var report = ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(ctx, candidate.RenderSvg(), Utils.RenderCards(tree.Arr("cards"))));
                    return !report["ok"].Truthy() || report.Obj("composition")!["issues"].AsArrayOrEmpty().Any() ? null : candidate;
                });
            }
            catch (ArchifyDiagnosticException) { return null; }
        }

        bool ClearBranches()
        {
            var boxes = all.Select(node => new Rect(node.X, node.Y, node.Width, node.Height)).ToList();
            return !boxes.Where((box, i) => boxes.Skip(i + 1).Any(other => Geometry.RectsOverlap(box, other))).Any()
                && edges.All(edge => Geometry.PolylineSegments(edge.Points).All(segment =>
                    all.Select((node, i) => node.Id == edge.From || node.Id == edge.To || !Geometry.SegmentIntersectsRect(segment, boxes[i])).All(clear => clear)));
        }

        Scene(RenderContext ctx, JsonObject? layout, StackLeafPairs stackLeafPairs, bool discoverFixes, string? splitLeafRun)
        {
            this.splitLeafRun = splitLeafRun;
            this.ctx = ctx;
            this.layout = layout;
            this.stackLeafPairs = stackLeafPairs;
            this.discoverFixes = discoverFixes;
            tree = ctx.Diagram;
            meta = ctx.Meta!;
            locale = meta.Str("locale");
            // `process.env.ARCHIFY_QUALITY_PROFILE || tree.meta?.quality_profile` of the CLI entry: RenderOptions.Quality
            // replaces the environment variable.
            qualityProfile = ctx.Options.Quality?.Name() ?? meta.Str("quality_profile");
            authoredBox = meta["viewBox"] as JsonArray;
            direction = layout.Str("direction") == "right" ? "right" : "down";
            down = direction == "down";
            gapX = layout.Num("gapX") ?? (direction == "down" ? 28 : 48);
            gapY = layout.Num("gapY") ?? (direction == "down" ? 56 : 18);
            nodeW = layout.Num("nodeW") ?? 140;
            nodeMaxW = layout.Num("nodeMaxW") ?? (direction == "down" ? 220 : 200);

            nodes = Geometry.AsArray(tree["nodes"]).Select(node => (JsonObject)node!).ToList();
            rootId = ValidateStructure();

            foreach (var node in nodes) childrenOf.Set(Id(node), []);
            foreach (var node in nodes) if (node.Str("parent") is { } parent) childrenOf.Get(parent)!.Add(Id(node));

            AssignDepth(rootId, 0);

            // Compact leaf runs (going down only).
            // Keep the rightward outline available to automatic trees with mixed children.
            var allowMixedLeafPairs = qualityProfile == "showcase" && layout.Str("direction") == "down";
            foreach (var (id, children) in childrenOf.Entries)
            {
                var groups = new List<Group>();
                var purePair = children.Count == 2;
                var allowLeafPair = purePair
                    ? stackLeafPairs != StackLeafPairs.None
                    : stackLeafPairs == StackLeafPairs.Mixed && allowMixedLeafPairs;
                var stackMinimum = allowLeafPair ? 2 : 3;
                var run = new List<string>();
                void Flush()
                {
                    if (run.Count == 2)
                    {
                        if (purePair) hasPureLeafPair = true;
                        else if (allowMixedLeafPairs) hasMixedLeafPair = true;
                    }
                    if (down && splitLeafRun is not null && run.Count > 0 && run[0] == splitLeafRun)
                    {
                        var middle = (run.Count + 1) / 2;
                        groups.Add(new Group { Stack = run[..middle] });
                        groups.Add(new Group { Stack = run[middle..] });
                    }
                    else if (down && run.Count >= stackMinimum) groups.Add(new Group { Stack = run });
                    else foreach (var child in run) groups.Add(new Group { Single = child });
                    run = [];
                }
                foreach (var child in children)
                {
                    if (childrenOf.Get(child)!.Count > 0)
                    {
                        Flush();
                        groups.Add(new Group { Single = child });
                    }
                    else run.Add(child);
                }
                Flush();
                foreach (var group in groups)
                {
                    if (group.Stack is null) continue;
                    group.SpineOffset = groups.Count == 1 ? 22 : 12;
                    group.Indent = group.SpineOffset + 16;
                }
                groupsOf.Set(id, groups);
                foreach (var group in groups) if (group.Stack is not null) foreach (var child in group.Stack) stackOf.Set(child, group);
            }

            foreach (var node in nodes) measured.Set(Id(node), Measure(node));

            // A stacked run reads as one list: one width, one row height (:230). Each group touches only its own
            // members, so walking groupsOf visits them in the same first-seen order as `new Set(stackOf.values())`.
            foreach (var groups in groupsOf.Values)
            {
                foreach (var group in groups)
                {
                    if (group.Stack is null) continue;
                    var members = group.Stack.Select(id => measured.Get(id)!).ToList();
                    group.Width = Js.MaxOf(members.Select(node => node.Width));
                    group.RowH = Js.MaxOf(members.Select(node => node.Height));
                    foreach (var node in members) { node.Width = group.Width; node.Height = group.RowH; }
                }
            }

            // ---- Layout ----
            breadthGap = down ? gapX : gapY;
            maxDepth = (int)Js.MaxOf(measured.Values.Select(node => (double)node.Depth));
            bandSize = new double[maxDepth + 1];
            foreach (var node in measured.Values) if (!node.Stacked) bandSize[node.Depth] = Math.Max(bandSize[node.Depth], DepthSize(node));
            foreach (var node in measured.Values)
            {
                if (node.Stacked) continue;
                if (down) node.Height = bandSize[node.Depth];
                else node.Width = bandSize[node.Depth];
            }

            // Shared columns and stacks may now have room to keep a token together.
            foreach (var node in measured.Values)
            {
                var available = node.Width - Layout.PadX * 2;
                node.LabelLines = BalanceLines(node.Label, node.LabelLines, LineLimit(node.LabelFont * 1.06, available));
                node.SublabelLines = BalanceLines(node.Source.Str("sublabel"), node.SublabelLines, LineLimit(Layout.SublabelFont, available));
            }
            minimumFont = Js.MinOf(measured.Values.Select(node => node.SublabelLines.Count > 0 ? Layout.SublabelFont : node.LabelFont));

            // :387-394. Only an added or removed child marks its link.
            // The same filter as `edges` below (ValidateStructure leaves only string parents), so the indexes agree.
            reviewEdges = nodes.Where(node => node.Str("parent") is not null).Select((node, index) =>
            {
                var edge = new JsonObject { ["from"] = node.Str("parent"), ["to"] = Id(node), ["index"] = index };
                if (node.Str("change") is "added" or "removed") edge["change"] = node.Str("change");
                return edge;
            }).ToList();
            changeReview = ChangeMarks.ChangeReviewFor(nodes, reviewEdges);
            legendEntries = ChangeMarks.ChangeLegendEntries(changeReview, meta.Obj("legend"), ctx.Locale, locale);

            (depthGap, bandStart, placed, all, contentBottom, viewBox) =
                ChooseTreePlacement(authoredBox is null ? null : [Elem(authoredBox, 0), Elem(authoredBox, 1)]);

            readable = DesktopReadability.MeetsDesktopReadabilityFloor(viewBox[0], viewBox[1], minimumFont, READER_MIN_TEXT);

            // Round-off can put the centre of the child just off the parent's. Align the entire stem (including the toggle) with that
            // child's centre.
            if (down) foreach (var child in all)
            {
                if (child.Parent is null || child.Stacked) continue;
                var parent = placed.Get(child.Parent)!;
                var x = child.X + child.Width / 2;
                if (Math.Abs(parent.X + parent.Width / 2 - x) < 2) stemX.Set(parent.Id, x);
            }
            edges = all.Where(node => node.Parent is not null)
                .Select((node, index) => new Edge(node.Parent!, node.Id, index, EdgePoints(placed.Get(node.Parent!)!, node))).ToList();

            // ---- Canvas checks ----
            if (authoredBox is not null)
            {
                var (width, height) = (viewBox[0], viewBox[1]);
                const double inset = Layout.Margin / 2;
                bool FitsWidth(TreeNode node, double w) => node.X >= 0 && node.X + node.Width + inset <= w;
                bool FitsCanvas(TreeNode node, double w, double h) => FitsWidth(node, w) && node.Y >= 0 && node.Y + node.Height <= h - inset;
                var outside = all.Where(node => !FitsCanvas(node, width, height)).ToList();
                if (outside.Count > 0)
                {
                    var legend = Legend.LegendFootprint(legendEntries, double.PositiveInfinity, 11);
                    var minLegendWidth = legend.MinWidth + Layout.Margin * 2;
                    var requiredNodeWidth = Math.Ceiling(Js.MaxOf(all.Select(node => node.X + node.Width + inset), 0));
                    var newWidth = width >= minLegendWidth && all.All(node => FitsWidth(node, width))
                        ? width : Math.Max(Math.Max(width, requiredNodeWidth), minLegendWidth);
                    var newHeight = all.All(node => FitsCanvas(node, newWidth, height))
                        ? height : Math.Max(height, Math.Ceiling(contentBottom + inset));
                    if (legendEntries.Count > 0)
                    {
                        var extraHeight = Legend.LegendFootprint(legendEntries, newWidth - Layout.Margin * 2, 11).ExtraHeight;
                        // The legend's top is 46px plus its extra rows above the canvas bottom. Leave another 8px between the
                        // content and the legend.
                        newHeight = Math.Max(newHeight, Math.Ceiling(contentBottom + 54 + extraHeight));
                    }
                    var fitsResize = double.IsFinite(newWidth) && double.IsFinite(newHeight)
                        && all.All(node => FitsCanvas(node, newWidth, newHeight))
                        && Legend.MeasureLegend(ctx.Diagnostics, legendEntries, LegendLayoutFor([newWidth, newHeight]) with { Unfit = "hide" }) is not null;
                    var showcase = qualityProfile == "showcase";
                    var fixes = new List<string>();
                    if (fitsResize && (!showcase || (DesktopReadability.ProjectedNodeTextPx(minimumFont, newWidth) >= DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX
                        && DesktopReadability.PredictedFixedWidthOverflow(newWidth, newHeight) is null)))
                    {
                        fixes.Add($"Set /meta/viewBox to [{N(newWidth)},{N(newHeight)}] if the canvas can grow. This keeps the authored layout and fits every node.");
                    }
                    var autoPlacement = ChooseTreePlacement(null);
                    var auto = autoPlacement.ViewBox;
                    var fitsAuto = auto.All(double.IsFinite) && autoPlacement.All.All(node => FitsCanvas(node, auto[0], auto[1]));
                    if (fitsAuto
                        && (!showcase || DesktopReadability.MeetsDesktopReadabilityFloor(auto[0], auto[1], minimumFont, READER_MIN_TEXT))
                        && auto[0] - Layout.Margin * 2 >= legend.MinWidth)
                    {
                        fixes.Add("Remove /meta/viewBox to let the renderer fit the tree if the canvas dimensions may change.");
                    }
                    var message = $"Tree nodes {string.Join(", ", outside.Select(node => $"\"{node.Id}\""))} lie outside the authored meta.viewBox {string.Join("x", authoredBox.Select(JoinPart))}."
                        + (fixes.Count > 0 ? "" : " Review layout.gapX and layout.gapY alongside /meta/viewBox to fit the tree at a readable size.");
                    var evidence = new JsonObject
                    {
                        ["nodes"] = new JsonArray([.. outside.Select(node => (JsonNode?)node.Id)]),
                        ["viewBox"] = authoredBox.DeepClone(),
                    };
                    if (fitsResize) evidence["containingViewBox"] = new JsonArray(newWidth, newHeight);
                    List<Diagnostic> diagnostics = [new Diagnostic("tree/canvas-overflow", Severity.Error, message,
                        new JsonObject { ["diagramType"] = "tree", ["path"] = "/meta/viewBox" }, evidence, fixes, null)];
                    // :645-656, the verified /meta/viewBox repair.
                    if (discoverFixes)
                    {
                        var probe = Probe(legendEntries.Count > 0);
                        IReadOnlyList<RepairChange> resize = [RepairChange.Replace("/meta/viewBox", new JsonArray(newWidth, newHeight))];
                        IReadOnlyList<RepairChange> remove = [RepairChange.Remove("/meta/viewBox")];
                        if (fitsResize && probe.Verify(resize))
                            ReferenceRepair.AddVerifiedSceneRepair(tree, diagnostics, "optional-viewbox-size", resize, "If the canvas can grow, ");
                        else if (fitsAuto && probe.Verify(remove))
                            ReferenceRepair.AddVerifiedSceneRepair(tree, diagnostics, "optional-viewbox-removal", remove, "If the canvas dimensions can change, ");
                    }
                    throw ctx.Diagnostics.ThrowDiagnosticError(message, diagnostics);
                }
            }

            var rootChildren = childrenOf.Get(rootId)!;
            for (var index = 0; index < rootChildren.Count; index++) Paint(rootChildren[index], SUBTREE_HUES[index % SUBTREE_HUES.Length]);
        }

        static string Id(JsonObject node) => node.Str("id")!;
        static double Elem(JsonArray a, int i) => i < a.Count && a[i] is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.D() : double.NaN;
        // Array.prototype.join: null/undefined become "", numbers print as JS numbers.
        static string JoinPart(JsonNode? v) => v is null ? "" : v is JsonValue jv && jv.GetValueKind() == JsonValueKind.Number ? Js.Num(jv.D()) : v.Str0() ?? Js.Stringify(v);

        // ---- Structure (:55-111) -----------------------------------------------------------
        string ValidateStructure()
        {
            var problems = new List<string>();
            var details = new List<Diagnostic>();
            void Fail(string code, string message, JsonObject subject, JsonObject evidence, string[] supportedFixes)
            {
                problems.Add(message);
                var full = new JsonObject { ["diagramType"] = "tree" };
                foreach (var (key, value) in subject) full[key] = value?.DeepClone();
                details.Add(new Diagnostic(code, Severity.Error, message, full, evidence, [.. supportedFixes], null));
            }
            var byId = new JsMap<string, JsonObject>();
            var duplicateIds = new HashSet<string>(StringComparer.Ordinal);   // lookup only
            var nodeIndex = new Dictionary<JsonObject, int>(ReferenceEqualityComparer.Instance);   // lookup only
            for (var index = 0; index < nodes.Count; index++)
            {
                var node = nodes[index];
                nodeIndex[node] = index;
                var id = Id(node);
                if (byId.Has(id))
                {
                    duplicateIds.Add(id);
                    Fail("tree/duplicate-id", $"Node id \"{id}\" is declared twice.", new JsonObject { ["path"] = $"/nodes/{N(index)}/id" },
                        new JsonObject { ["id"] = id }, ["Give every node a unique id."]);
                }
                byId.Set(id, node);
            }
            var parentById = new JsMap<string, string?>();
            foreach (var (id, node) in byId.Entries) parentById.Set(id, node.Str("parent"));
            var findParentCandidates = ReferenceCandidates.ForParents(parentById, duplicateIds, ReferenceCandidates.ReferenceSceneSize(tree));
            for (var index = 0; index < nodes.Count; index++)
            {
                var node = nodes[index];
                if (node.Str("parent") is { } parent && !byId.Has(parent))
                {
                    var candidates = findParentCandidates(Id(node), parent);
                    Fail("tree/missing-parent", $"Node \"{Id(node)}\" names parent \"{parent}\", which is not declared.",
                        new JsonObject { ["path"] = $"/nodes/{N(index)}/parent", ["nodeId"] = Id(node) },
                        new JsonObject { ["parent"] = parent, ["candidates"] = new JsonArray([.. candidates.Select(id => (JsonNode?)id)]) },
                        ["Check the source hierarchy and name its declared parent."]);
                }
            }
            var roots = nodes.Where(node => node.Str("parent") is null).ToList();
            if (roots.Count != 1)
            {
                Fail("tree/root-count", roots.Count > 0
                        ? $"A tree has one root, but {Js.Num(roots.Count)} nodes have no parent: {string.Join(", ", roots.Select(node => $"\"{Id(node)}\""))}."
                        : "A tree has one root, but every node names a parent.",
                    new JsonObject { ["path"] = "/nodes" }, new JsonObject { ["roots"] = new JsonArray([.. roots.Select(node => (JsonNode?)Id(node))]) },
                    roots.Count > 0 ? ["Give all but one of these nodes a parent.", "Add a single root that the top-level nodes name as parent."] : ["Remove parent from the root node."]);
            }
            // Walk each parent chain until it ends, repeats or reaches an ambiguous ID. Keyed by declaration, as upstream's
            // Map and Set of node objects are.
            var reported = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);   // lookup only
            var settled = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);    // lookup only
            foreach (var node in nodes)
            {
                var chain = new List<JsonObject>();
                var chainIndex = new Dictionary<JsonObject, int>(ReferenceEqualityComparer.Instance);   // lookup only
                JsonObject? current = node;
                while (current is not null && current.Str("parent") is { } parent && !settled.Contains(current) && !chainIndex.ContainsKey(current)
                    && !duplicateIds.Contains(Id(current)) && !duplicateIds.Contains(parent))
                {
                    chainIndex[current] = chain.Count;
                    chain.Add(current);
                    current = byId.Get(parent);
                }
                foreach (var entry in chain) settled.Add(entry);
                if (current is null || !chainIndex.TryGetValue(current, out var at)) continue;
                var declarations = chain.Skip(at).ToList();
                if (!reported.Add(declarations[0])) continue;
                var cycle = declarations.Select(Id).ToList();
                var parentPaths = declarations.Select(entry => $"/nodes/{N(nodeIndex[entry])}/parent").ToList();
                Fail("tree/cycle", $"Parent links form a cycle: {string.Join(" -> ", cycle.Append(cycle[0]).Select(id => $"\"{id}\""))}.",
                    new JsonObject { ["path"] = parentPaths[0], ["nodeId"] = cycle[0] },
                    new JsonObject
                    {
                        ["cycle"] = new JsonArray([.. cycle.Select(id => (JsonNode?)id)]),
                        ["parentPaths"] = new JsonArray([.. parentPaths.Select(path => (JsonNode?)path)]),
                    },
                    ["Check the source hierarchy and correct the parent of the affected cycle member."]);
            }
            if (problems.Count > 0)
            {
                // :123-143, one probe budget (verifyReference, :30) for the bundles and the single-parent repairs.
                if (discoverFixes)
                {
                    var verifyReference = Probe();
                    var missingParents = details.Where(detail => detail.Code == "tree/missing-parent").ToList();
                    var repeated = ReferenceRepair.AddReferenceBundles(tree, "nodes", missingParents,
                        detail => new ReferenceRepair.ReferenceSite(detail.Evidence.Str("parent")), "parent", "verifiedParentId",
                        (changes, mutate) => verifyReference.Verify(changes, mutate));
                    foreach (var diagnostic in missingParents)
                    {
                        if (repeated.Contains(diagnostic)) continue;
                        var path = diagnostic.Path!;
                        var index = (int)Js.ToNumber(path.Split('/')[2]);
                        List<string> candidates = [.. diagnostic.Evidence["candidates"].AsArrayOrEmpty().Select(id => id.Str0()!)];
                        if (!verifyReference.Verify(candidates, index, "parent")) continue;
                        var id = candidates[0];
                        diagnostic.Evidence["verifiedParentId"] = id;
                        ReferenceRepair.AddVerifiedSceneRepair(tree, [diagnostic], "source-confirmed-reference",
                            [new RepairChange(nodes[index].ContainsKey("parent") ? "replace" : "add", path, id)],
                            $"If {Js.Stringify(id)} is the intended parent in the source hierarchy, ");
                    }
                }
                throw ctx.Diagnostics.ThrowDiagnosticProblems("Tree structure validation failed", problems, "tree/structure",
                    new JsonObject { ["diagramType"] = "tree" }, details);
            }
            return Id(roots[0]);
        }

        void AssignDepth(string id, int depth)
        {
            depthOf.Set(id, depth);
            foreach (var child in childrenOf.Get(id)!) AssignDepth(child, depth + 1);
        }

        // ---- Measurement ------------------------------------------------------------------
        static double LineLimit(double font, double maxWidth) => Math.Max(4, maxWidth / (font * ADVANCE));

        static List<string>? Balanced(string text, double limit)
        {
            // Tree breaks long paths after the slash. Charging it to the next component can split a filename that would otherwise
            // fit exactly.
            if (text.Contains('/') && Js.SplitOnSpaces(text).Any(word => word.Contains('/') && Utils.TextUnits(word) > limit)) return null;
            var lines = WrappedLines.IdentifierLines(text, Math.Min(limit, Utils.TextUnits(text) - 1), int.MaxValue).Select(Js.Trim).Where(line => line.Length > 0).ToList();
            return lines.All(line => Utils.TextUnits(line) <= limit) ? lines : null;
        }

        static List<string> WrapText(string text, double font, double maxWidth)
        {
            var limit = LineLimit(font, maxWidth);
            if (Utils.TextUnits(text) <= limit) return [text];
            // Size mixed labels with whole identifiers before committing to a row count.
            if (Js.HasCjk(text) && Balanced(text, limit) is { } balanced) return balanced;

            // Measure whole words without charging trailing spaces. Fall back to graphemes only for parts too wide even so.
            var parts = Js.SpacedWords(text).SelectMany(word => Utils.TextUnits(Js.TrimEnd(word)) <= limit ? [word] : Js.SplitAfterSeparators(word));
            var lines = new List<string>();
            var current = "";
            void Append(string part)
            {
                if (current.Length > 0 && Utils.TextUnits(Js.TrimEnd(current + part)) > limit)
                {
                    lines.Add(Js.TrimEnd(current));
                    current = "";
                }
                current += part;
            }
            foreach (var part in parts)
            {
                if (Utils.TextUnits(Js.TrimEnd(part)) <= limit) Append(part);
                else foreach (var segment in Js.Graphemes(part)) Append(segment);
            }
            if (Js.Trim(current).Length > 0) lines.Add(Js.TrimEnd(current));
            return lines;
        }

        static List<string> BalanceLines(string? text, List<string> lines, double limit)
        {
            if (lines.Count < 2) return lines;
            // A wider column can improve breaks, but the row count is already fixed.
            if (Balanced(text!, limit) is not { } candidate || candidate.Count != lines.Count) return lines;
            if (Js.HasCjk(text!) || (string.Join(' ', candidate) == text && string.Join(' ', lines) != text)) return candidate;
            static int Longest(List<string> parts) => parts.Max(part => (int)Utils.TextUnits(part));
            return Longest(candidate) < Longest(lines) ? candidate : lines;
        }

        TreeNode Measure(JsonObject node)
        {
            var id = Id(node);
            var label = node.Str("label")!;
            var sublabel = node.Str("sublabel");
            var hasSublabel = !string.IsNullOrEmpty(sublabel);
            var isRoot = id == rootId;
            var labelFont = isRoot ? Layout.RootLabelFont : Layout.LabelFont;
            var labelAdvance = labelFont * ADVANCE * 1.06;
            // Text wraps between words, never inside one: the longest single word may widen a node past nodeMaxW.
            var longestWord = Js.MaxOf(Js.SplitOnSpaces(label).Select(word => Utils.TextUnits(word) * labelAdvance));
            var stacked = stackOf.Has(id);
            // Verified source badges occupy the top-right 18px of a card.
            var evidenceHeader = (ctx.SourceEvidence.Obj("nodes").Arr(id)?.Count ?? 0) > 0 ? 18 : 0;
            var changeMinW = ChangeMarks.IsChangeMarked(node) && down && node.ContainsKey("parent") && !stacked
                ? (evidenceHeader > 0 ? 136 : 112)
                : 0;
            var floor = Math.Max(Math.Max(nodeW, changeMinW), Math.Ceiling(longestWord + Layout.PadX * 2 + 2));
            var cap = Math.Ceiling(Math.Min(nodeMaxW * 1.5, Math.Max(floor, nodeMaxW)));
            (List<string> Label, List<string> Sublabel) LinesAt(double width) => (
                WrapText(label, labelFont * 1.06, width - Layout.PadX * 2),
                hasSublabel ? WrapText(sublabel!, Layout.SublabelFont, width - Layout.PadX * 2) : []);
            var natural = Math.Ceiling(Math.Max(Utils.TextUnits(label) * labelAdvance, hasSublabel ? Utils.TextUnits(sublabel) * Layout.SublabelFont * ADVANCE : 0) + Layout.PadX * 2 + 2);
            // A stacked list shares one width anyway, so its entries are not balanced.
            var width = Math.Min(cap, Math.Max(floor, natural));
            var target = LinesAt(width);
            for (var candidate = floor; !stacked && candidate < width; candidate += 4)
            {
                var lines = LinesAt(candidate);
                if (lines.Label.Count <= target.Label.Count && lines.Sublabel.Count <= target.Sublabel.Count)
                {
                    width = candidate;
                    target = lines;
                    break;
                }
            }
            var (labelLines, sublabelLines) = target;
            var contentHeight = labelLines.Count * Layout.LabelLine + (sublabelLines.Count > 0 ? 4 + sublabelLines.Count * Layout.SublabelLine : 0);
            return new TreeNode
            {
                Source = node, Id = id, Parent = node.Str("parent"), Label = label, IsRoot = isRoot, LabelFont = labelFont,
                LabelLines = labelLines, SublabelLines = sublabelLines, Width = width,
                Height = Math.Ceiling(Layout.PadY * 2 + evidenceHeader + contentHeight), ContentHeight = contentHeight,
                EvidenceHeader = evidenceHeader, Depth = depthOf.Get(id), Stacked = stacked,
            };
        }

        // ---- Layout ----------------------------------------------------------------------
        double BreadthSize(TreeNode node) => down ? node.Width : node.Height;
        double DepthSize(TreeNode node) => down ? node.Height : node.Width;

        double GroupSpan(Group group) => group.Stack is not null ? group.Indent + group.Width : span.Get(group.Single!);
        double GroupsSpan(List<Group> groups)
        {
            double sum = 0;
            for (var index = 0; index < groups.Count; index++) sum = sum + GroupSpan(groups[index]) + (index > 0 ? breadthGap : 0);
            return sum;
        }

        void MeasureSpan(string id)
        {
            foreach (var child in childrenOf.Get(id)!) MeasureSpan(child);
            span.Set(id, Math.Max(BreadthSize(measured.Get(id)!), GroupsSpan(groupsOf.Get(id)!)));
        }

        // For a downward tree without stacked lists, adjacent subtrees can share horizontal space at different depths.
        // Preserve declaration order in every shared row and reserve each row's full span between its outer nodes.
        (double Center, List<(double Start, double End)> Rows) MeasureRows(string id)
        {
            var children = groupsOf.Get(id)!;
            var rows = new List<(double Start, double End)>();
            var childCenters = new List<double>();
            foreach (var group in children)
            {
                var child = MeasureRows(group.Single!);
                var offset = rows.Count > 0 ? rows[0].End + breadthGap - child.Rows[0].Start : 0;
                for (var row = 1; row < Math.Min(rows.Count, child.Rows.Count); row++)
                {
                    offset = Math.Max(offset, rows[row].End + breadthGap - child.Rows[row].Start);
                }
                group.Offset = offset;
                childCenters.Add(offset + child.Center);
                for (var row = 0; row < child.Rows.Count; row++)
                {
                    var (left, right) = child.Rows[row];
                    if (row < rows.Count) rows[row] = (rows[row].Start, right + offset);
                    else rows.Add((left + offset, right + offset));
                }
            }
            var half = BreadthSize(measured.Get(id)!) / 2;
            var midpoint = childCenters.Count > 0 ? (childCenters[0] + childCenters[^1]) / 2 : half;
            // Align with a near-centred child to keep its stem straight.
            var center = midpoint;
            for (var index = 1; index < childCenters.Count - 1; index++)
            {
                if (Math.Abs(childCenters[index] - midpoint) < CENTER_SNAP) { center = childCenters[index]; break; }
            }
            rows.Insert(0, (center - half, center + half));
            var leftmost = Js.MinOf(rows.Select(row => row.Start));
            foreach (var group in children) group.Offset -= leftmost;
            var result = (Center: center - leftmost, Rows: rows.Select(row => (row.Start - leftmost, row.End - leftmost)).ToList());
            rowCenter.Set(id, result.Center);
            return result;
        }

        double AutomaticCanvasHeight(double contentBottom, double width)
        {
            var legendHeight = legendEntries.Count > 0
                ? 34 + Legend.LegendFootprint(legendEntries, Math.Max(1, width - Layout.Margin * 2), 11).ExtraHeight
                : 0;
            return Math.Max(240, Math.Ceiling(contentBottom + Layout.Margin + legendHeight));
        }

        // legendLayout (:539-544)
        LegendLayout LegendLayoutFor(double[] box) =>
            new(Layout.Margin, box[1] - 16, box[0] - Layout.Margin * 2, FontSize: 11, MinTitleY: contentBottom + 8, DiagramType: "tree");

        Placement PlaceTree(double depthGap, double[]? fixedViewBox, bool compactRows)
        {
            var bandStart = new double[bandSize.Length];
            var offset = down ? Layout.Top : Layout.Margin;
            for (var depth = 0; depth < bandSize.Length; depth++)
            {
                bandStart[depth] = offset;
                offset = offset + bandSize[depth] + depthGap;
            }

            var placed = new JsMap<string, TreeNode>();
            double CenterOf(string id)
            {
                var node = placed.Get(id)!;
                return down ? node.X + node.Width / 2 : node.Y + node.Height / 2;
            }

            // A tall rightward tree reads as an outline. Starting each branch at its first child keeps the root and first
            // path near the start of page scroll.
            var rightWidth = bandStart[^1] + bandSize[^1] + Layout.Margin + Layout.ToggleR + 4;
            var topAligned = !down && fixedViewBox is null && Layout.Top + span.Get(rootId) + Layout.Margin > rightWidth;

            // Where a group meets its parent's crossbar: a single child at its centre, a stacked run at its spine.
            double AttachOf(Group group) => group.Stack is not null ? group.Spine : CenterOf(group.Single!);
            void Place(string id, double start)
            {
                var node = measured.Get(id)!.Clone();
                var groups = groupsOf.Get(id)!;
                if (compactRows)
                {
                    foreach (var group in groups) Place(group.Single!, start + group.Offset);
                    node.X = Js.Round(start + rowCenter.Get(id) - node.Width / 2);
                    node.Y = Js.Round(bandStart[node.Depth]);
                    node.ToggleAt = null;
                    placed.Set(id, node);
                    return;
                }
                // A parent whose only children are one stacked run sits at the run's left edge, with the spine dropping
                // straight out of it.
                var onlyStack = groups.Count == 1 && groups[0].Stack is not null;
                var cursor = onlyStack ? start : start + (span.Get(id) - GroupsSpan(groups)) / 2;
                foreach (var group in groups)
                {
                    if (group.Stack is not null)
                    {
                        group.Spine = cursor + group.SpineOffset;
                        var y = bandStart[node.Depth + 1];
                        foreach (var child in group.Stack)
                        {
                            var leaf = measured.Get(child)!.Clone();
                            leaf.X = Js.Round(cursor + group.Indent);
                            leaf.Y = Js.Round(y);
                            placed.Set(child, leaf);
                            y += leaf.Height + STACK_GAP;
                        }
                    }
                    else Place(group.Single!, cursor);
                    cursor += GroupSpan(group) + breadthGap;
                }
                var center = groups.Count > 0 ? (AttachOf(groups[0]) + AttachOf(groups[^1])) / 2 : start + span.Get(id) / 2;
                // A middle child a few px off the midpoint would put a small jog in the stem; the parent sits exactly over
                // it instead.
                var half = BreadthSize(node) / 2;
                foreach (var group in groups.Skip(1).Take(Math.Max(0, groups.Count - 2)))
                {
                    var attach = AttachOf(group);
                    if (Math.Abs(attach - center) < CENTER_SNAP && attach - half >= start && attach + half <= start + span.Get(id))
                    {
                        center = attach;
                        break;
                    }
                }
                if (topAligned && groups.Count > 0) center = AttachOf(groups[0]);
                // A mixed leaf stack attaches at its spine, to the left of the cards. Its midpoint can pull a wide parent
                // into the preceding sibling's span.
                if (topAligned || (down && fixedViewBox is null))
                {
                    center = Math.Max(start + half, Math.Min(start + span.Get(id) - half, center));
                }
                var breadth = onlyStack ? start : center - BreadthSize(node) / 2;
                // A row going down centres each node in its band; a column going right left-aligns them so every link into
                // the column has the same stub.
                var depth = bandStart[node.Depth] + (down ? (bandSize[node.Depth] - DepthSize(node)) / 2 : 0);
                var (x, yy) = down ? (breadth, depth) : (depth, breadth);
                node.X = Js.Round(x);
                node.Y = Js.Round(yy);
                node.ToggleAt = onlyStack ? Js.Round(groups[0].Spine) : null;
                placed.Set(id, node);
            }
            Place(rootId, down ? Layout.Margin : Layout.Top);

            var all = nodes.Select(node => placed.Get(Id(node))!).ToList();
            const double toggleSpace = Layout.ToggleR + 4;
            var contentBottom = Math.Ceiling(Js.MaxOf(all.Select(node => node.Y + node.Height)) + (down ? toggleSpace : 0));
            var width = Math.Max(320, Math.Ceiling(Js.MaxOf(all.Select(node => node.X + node.Width)) + Layout.Margin + (down ? 0 : toggleSpace)));
            var height = AutomaticCanvasHeight(contentBottom, width);
            return new(depthGap, bandStart, placed, all, contentBottom, fixedViewBox ?? [width, height]);
        }

        Placement ChooseTreePlacement(double[]? fixedViewBox)
        {
            // Stacked lists extend across depths and need the full subtree span.
            var compactRows = down && stackOf.Count == 0 && fixedViewBox is null;
            if (compactRows) MeasureRows(rootId);
            else MeasureSpan(rootId);

            var initial = PlaceTree(down ? gapY : gapX, fixedViewBox, compactRows);
            if (down || fixedViewBox is not null || layout?.ContainsKey("gapX") == true || maxDepth == 0) return initial;

            if (DesktopReadability.MeetsDesktopReadabilityFloor(initial.ViewBox[0], initial.ViewBox[1], minimumFont, READER_MIN_TEXT)) return initial;
            // Leave enough room for the toggle and elbow. Recheck the aspect ratio at each gap because narrowing can switch
            // the canvas to the legacy budget.
            for (var gap = gapX - 1; gap >= 24; gap -= 1)
            {
                var candidate = PlaceTree(gap, fixedViewBox, compactRows);
                if (DesktopReadability.MeetsDesktopReadabilityFloor(candidate.ViewBox[0], candidate.ViewBox[1], minimumFont, READER_MIN_TEXT)) return candidate;
            }
            return initial;
        }

        // ---- Edges (:329-367) ---------------------------------------------------------------
        Pt EdgeStart(TreeNode parent)
        {
            if (!down) return new Pt(parent.X + parent.Width, parent.Y + parent.Height / 2);
            return new Pt(parent.ToggleAt ?? (stemX.Has(parent.Id) ? stemX.Get(parent.Id) : parent.X + parent.Width / 2), parent.Y + parent.Height);
        }

        List<Pt> EdgePoints(TreeNode parent, TreeNode child)
        {
            var start = EdgeStart(parent);
            if (down && child.Stacked)
            {
                var spine = stackOf.Get(child.Id)!.Spine;
                var stackEnd = new Pt(child.X, child.Y + child.Height / 2);
                if (parent.ToggleAt is not null) return [start, new(start.X, stackEnd.Y), stackEnd];
                var stackMidY = bandStart[child.Depth] - depthGap / 2;
                return [start, new(start.X, stackMidY), new(spine, stackMidY), new(spine, stackEnd.Y), stackEnd];
            }
            if (down)
            {
                var downEnd = new Pt(child.X + child.Width / 2, child.Y);
                var midY = bandStart[child.Depth] - depthGap / 2;
                if (start.X == downEnd.X) return [start, downEnd];
                return [start, new(start.X, midY), new(downEnd.X, midY), downEnd];
            }
            var end = new Pt(child.X, child.Y + child.Height / 2);
            var midX = bandStart[child.Depth] - depthGap / 2;
            // Rounding just the straight branch would cut across the crossbar.
            if (Math.Abs(start.Y - end.Y) < 2) return [start, new(end.X, start.Y)];
            return [start, new(midX, start.Y), new(midX, end.Y), end];
        }

        List<string> AncestorsOf(string id)
        {
            var chain = new List<string>();
            for (var current = placed.Get(id); current?.Parent is not null; current = placed.Get(current.Parent)) chain.Add(current.Parent);
            return chain;
        }

        int DescendantCount(string id) => childrenOf.Get(id)!.Aggregate(0, (sum, child) => sum + 1 + DescendantCount(child));

        public JsonObject BuildLayoutReport() => new()
        {
            ["ok"] = true,
            ["diagram_type"] = "tree",
            ["direction"] = direction,
            ["viewBox"] = meta["viewBox"] is JsonArray authored ? authored.DeepClone() : new JsonArray(viewBox[0], viewBox[1]),
            ["nodes"] = new JsonArray([.. all.Select(node => (JsonNode?)new JsonObject
            {
                ["id"] = node.Id,
                ["parent"] = node.Parent,
                ["depth"] = node.Depth,
                ["x"] = node.X,
                ["y"] = node.Y,
                ["width"] = node.Width,
                ["height"] = node.Height,
                ["lines"] = node.LabelLines.Count,
                ["stacked"] = node.Stacked,
            })]),
            ["edges"] = new JsonArray([.. edges.Select(edge => (JsonNode?)new JsonObject
            {
                ["from"] = edge.From,
                ["to"] = edge.To,
                ["points"] = new JsonArray([.. edge.Points.Select(p => (JsonNode?)new JsonArray(p.X, p.Y))]),
            })]),
        };

        // ---- Rendering (:403-559) --------------------------------------------------------------
        string TreeAttrs(string id)
        {
            var ancestors = AncestorsOf(id);
            return ancestors.Count > 0 ? $" data-tree-ancestors=\"{Utils.Esc(string.Join(" ", ancestors))}\"" : "";
        }

        void Paint(string current, string hue)
        {
            hueOf.Set(current, hue);
            foreach (var child in childrenOf.Get(current)!) Paint(child, hue);
        }

        string HueClass(string id) => hueOf.Has(id) ? $"tree-hue-{hueOf.Get(id)}" : "tree-hue-root";

        static string StripTrailing(string s) => Utils.TrailingBlanks.Replace(s, "");

        string RenderNode(TreeNode node)
        {
            var leaf = childrenOf.Get(node.Id)!.Count == 0;
            var tone = node.IsRoot ? "frontend" : leaf ? "external" : "backend";
            var role = node.IsRoot ? "tree-root" : leaf ? "tree-leaf" : "tree-branch";
            var context = ctx.Locale.Translate(locale, node.IsRoot ? "node.context.tree.root" : childrenOf.Get(node.Id)!.Count > 0 ? "node.context.tree.branch" : "node.context.tree.leaf");
            var passport = new JsonObject { ["kind"] = tone };
            if (node.Source["sublabel"] is { } sublabelNode) passport["sublabel"] = sublabelNode.DeepClone();
            passport["context"] = context;
            // A stacked list reads left-aligned, like a directory listing; a node in a row is centred under its link.
            var cx = node.Stacked ? node.X + Layout.PadX + 2 : node.X + node.Width / 2;
            var anchor = node.Stacked ? "start" : "middle";
            var y = node.Y + node.EvidenceHeader + (node.Height - node.EvidenceHeader - node.ContentHeight) / 2;
            var label = new StringBuilder();
            foreach (var line in node.LabelLines)
            {
                y += Layout.LabelLine;
                label.Append($"<tspan x=\"{N(cx)}\" y=\"{N(y - 4.5)}\">{Utils.Esc(line)}</tspan>");
            }
            y += node.SublabelLines.Count > 0 ? 4 : 0;
            var sublabel = new StringBuilder();
            foreach (var line in node.SublabelLines)
            {
                y += Layout.SublabelLine;
                sublabel.Append($"<tspan x=\"{N(cx)}\" y=\"{N(y - 3.5)}\">{Utils.Esc(line)}</tspan>");
            }
            // A collapsed branch shows a stacked card behind it.
            var stack = childrenOf.Get(node.Id)!.Count > 0
                ? $"<rect data-tree-stack=\"\" x=\"{N(node.X + 5)}\" y=\"{N(node.Y + 5)}\" width=\"{N(node.Width)}\" height=\"{N(node.Height)}\" rx=\"10\" class=\"tree-stack-{tone}\" stroke-width=\"1.2\"/>"
                : "";
            var accent = leaf && node.Stacked
                ? $"<path class=\"tree-accent\" d=\"M {N(node.X + 4.5)} {N(node.Y + 9)} V {N(node.Y + node.Height - 9)}\" stroke-width=\"3\" stroke-linecap=\"round\" fill=\"none\"/>"
                : "";
            var (sx, sy) = node.Stacked || !down ? (node.X, node.Y + node.Height / 2) : (node.X + node.Width / 2, node.Y);
            var socket = node.IsRoot ? "" : $"<circle cx=\"{N(sx)}\" cy=\"{N(sy)}\" r=\"2.6\" class=\"tree-socket\" stroke-width=\"1.4\"/>";
            var sublabelText = sublabel.Length > 0
                ? $"<text data-detail=\"context\" x=\"{N(cx)}\" class=\"t-muted tree-sublabel\" font-size=\"{N(Layout.SublabelFont)}\" text-anchor=\"{anchor}\">{sublabel}</text>"
                : "";
            var badgeAt = ChangeMarks.NodeChangeBadgePos(new Rect(node.X, node.Y, node.Width, node.Height), rx: 10, rightInset: node.EvidenceHeader > 0 ? 30 : 0);
            var changeBadge = ChangeMarks.RenderChangeBadge(node.Source, badgeAt.X, badgeAt.Y);
            return StripTrailing(
                $"        <g {SvgAttrs.FocusNodeAttrs(node.Id, node.Label, passport, locale, ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, node.Source)} data-tree-depth=\"{N(node.Depth)}\"{TreeAttrs(node.Id)} class=\"{HueClass(node.Id)}\">\n"
                + $"          {SvgAttrs.FocusNodeTitle(node.Label, passport)}\n"
                + $"          {stack}\n"
                + $"          <rect x=\"{N(node.X)}\" y=\"{N(node.Y)}\" width=\"{N(node.Width)}\" height=\"{N(node.Height)}\" rx=\"10\" class=\"c-mask\"/>\n"
                + $"          <rect x=\"{N(node.X)}\" y=\"{N(node.Y)}\" width=\"{N(node.Width)}\" height=\"{N(node.Height)}\" rx=\"10\" class=\"c-{tone} {role}\"{SvgAttrs.AnimateAttr(meta, "node", node.Depth)} stroke-width=\"{N(node.IsRoot ? 0 : leaf ? 1 : 1.2)}\"/>\n"
                + $"          {accent}\n"
                + $"          {socket}\n"
                + $"          <text data-node-label=\"\" x=\"{N(cx)}\" class=\"t-primary tree-label\" font-size=\"{N(node.LabelFont)}\" font-weight=\"{N(node.IsRoot ? 750 : leaf ? 560 : 700)}\" text-anchor=\"{anchor}\">{label}</text>\n"
                + $"          {sublabelText}{(changeBadge.Length > 0 ? $"\n          {changeBadge}" : "")}\n"
                + "        </g>");
        }

        // The toggle is a separate control after its node, not nested inside it.
        string RenderToggle(TreeNode node)
        {
            var children = childrenOf.Get(node.Id)!;
            if (children.Count == 0) return "";
            var (cx, cy) = EdgeStart(node);
            var hidden = DescendantCount(node.Id);
            var values = new Dictionary<string, string> { ["label"] = node.Label, ["count"] = Js.Num(hidden) };   // lookup only
            var collapse = ctx.Locale.Translate(locale, "tree.toggle.collapse", values);
            var expand = ctx.Locale.Translate(locale, "tree.toggle.expand", values);
            const double r = Layout.ToggleR;
            const double arm = r * 0.42;
            var digits = Js.Num(hidden).Length;
            return StripTrailing(
                $"        <g data-tree-toggle=\"{Utils.Esc(node.Id)}\" data-tree-count=\"{N(hidden)}\"{TreeAttrs(node.Id)}{(node.Source["collapsed"].Truthy() ? " data-tree-initially-collapsed=\"\"" : "")} data-tree-label-collapse=\"{Utils.Esc(collapse)}\" data-tree-label-expand=\"{Utils.Esc(expand)}\" role=\"button\" tabindex=\"0\" aria-expanded=\"true\" aria-label=\"{Utils.Esc(collapse)}\" class=\"{HueClass(node.Id)}\">\n"
                + $"          <circle cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"{N(r + 7)}\" class=\"tree-toggle-hit\"/>\n"
                + $"          <circle cx=\"{N(cx)}\" cy=\"{N(cy)}\" r=\"{N(r)}\" class=\"tree-toggle-disc\" stroke-width=\"1.2\"/>\n"
                + $"          <path class=\"tree-toggle-glyph\" d=\"M {N(cx - arm)} {N(cy)} H {N(cx + arm)}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>\n"
                + $"          <path class=\"tree-toggle-glyph tree-toggle-plus\" d=\"M {N(cx)} {N(cy - arm)} V {N(cy + arm)}\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>\n"
                + "          <g class=\"tree-toggle-count\">\n"
                + $"            <rect x=\"{N(cx + r + 3)}\" y=\"{N(cy - 7.5)}\" width=\"{N(digits * 6.2 + 11)}\" height=\"15\" rx=\"7.5\" class=\"tree-count-pill\"/>\n"
                + $"            <text x=\"{N(cx + r + 3 + (digits * 6.2 + 11) / 2)}\" y=\"{N(cy + 3.6)}\" class=\"t-primary\" font-size=\"10\" font-weight=\"700\" text-anchor=\"middle\">{N(hidden)}</text>\n"
                + "          </g>\n"
                + "        </g>");
        }

        // The paint of a branch: links out of the root share one trunk, so they stay neutral.
        string BranchPaint(string kind, Edge edge) => edge.From == rootId ? $"tree-{kind}-trunk" : $"tree-{kind}-hued {HueClass(edge.To)}";

        string RenderJunctions()
        {
            bool IsStackedLeafJunction(IEnumerable<Edge> members) => members.All(edge => placed.Get(edge.To)!.Stacked);
            // A parent whose children are one stacked leaf list draws no branch dots, so skip junction discovery for it. Mixed groups keep
            // their stacked edges for junctions they share.
            var siblings = edges.ToLookup(edge => edge.From, StringComparer.Ordinal);   // lookup only
            var painted = new List<ConnectorJunction>();
            foreach (var junction in ConnectorStyle.ConnectorJunctions(edges.Where(edge => !IsStackedLeafJunction(siblings[edge.From]))
                .Select(edge => new ConnectorRoute(edge.Points, "default", N(edge.Index), Approach: 0))))
            {
                var members = junction.Keys.Select(key => edges[int.Parse(key, System.Globalization.CultureInfo.InvariantCulture)]).ToList();
                if (IsStackedLeafJunction(members)) continue;
                var names = members.Select(edge => BranchPaint("junction", edge)).Distinct().ToList();
                var chains = members.Select(edge => AncestorsOf(edge.To)).ToList();
                var shared = chains[0].Where(id => chains.All(chain => chain.Contains(id))).ToList();
                painted.Add(junction with
                {
                    ClassName = names.Count == 1 ? names[0] : "tree-junction-trunk",
                    Attrs = shared.Count > 0 ? $"data-tree-ancestors=\"{Utils.Esc(string.Join(" ", shared))}\"" : null,
                });
            }
            return ConnectorStyle.RenderConnectorJunctions(painted);
        }

        string RenderEdge(Edge edge)
        {
            var d = ConnectorStyle.ConnectorPath(edge.Points, approach: 0);
            return $"        <path {SvgAttrs.FocusEdgeAttrs(edge.From, edge.To, null, N(edge.Index), null)}{ChangeMarks.ChangeEdgeAttrs(changeReview, reviewEdges[edge.Index])}{TreeAttrs(edge.To)} data-composition-points=\"{Geometry.RoutePointsValue(edge.Points)}\" d=\"{d}\" class=\"a-default tree-edge {BranchPaint("edge", edge)}\"{SvgAttrs.AnimateAttr(meta, "edge", placed.Get(edge.To)!.Depth)} stroke-width=\"{N(edge.From != rootId ? 1.5 : 1.8)}\"/>";
        }

        public string RenderSvg()
        {
            var readerFit = authoredBox is not null ? "" : $" data-reader-fit=\"intrinsic-height\" data-reader-min-text=\"{N(READER_MIN_TEXT)}\"";
            var expandAll = Utils.Esc(ctx.Locale.Translate(locale, "tree.expandAll"));
            var sb = new StringBuilder();
            sb.Append($"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\" {SvgAttrs.SvgRootAttrs(ctx)} data-tree-ui=\"\" data-tree-direction=\"{direction}\"{readerFit}>\n");
            sb.Append(SvgAttrs.SvgAccessibleText(ctx, "tree")).Append('\n');
            sb.Append(Utils.RenderDefinitions()).Append('\n');
            sb.Append("        <style>\n");
            sb.Append(string.Join("\n", new[] { "root" }.Concat(SUBTREE_HUES).Select(hue => hue == "root"
                ? "          svg[data-tree-ui] .tree-hue-root { --tree-hue: var(--text-muted); --tree-wash: transparent; }"
                : $"          svg[data-tree-ui] .tree-hue-{hue} {{ --tree-hue: var(--{hue}-stroke); --tree-wash: var(--{hue}-fill); }}"))).Append('\n');
            sb.Append("          svg[data-tree-ui] .tree-edge { stroke-linejoin: round; stroke-linecap: round; }\n");
            sb.Append("          svg[data-tree-ui] .tree-edge-trunk { stroke: color-mix(in srgb, var(--text) 18%, var(--arrow)); }\n");
            sb.Append("          svg[data-tree-ui] .tree-edge-hued { stroke: color-mix(in srgb, var(--tree-hue) 42%, var(--arrow)); }\n");
            sb.Append("          svg[data-tree-ui] [data-connector-junction].tree-junction-trunk { fill: color-mix(in srgb, var(--text) 18%, var(--arrow)); }\n");
            sb.Append("          svg[data-tree-ui] [data-connector-junction].tree-junction-hued { fill: color-mix(in srgb, var(--tree-hue) 42%, var(--arrow)); }\n");
            sb.Append("          svg[data-tree-ui] .tree-root { fill: var(--text); stroke: none; }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-depth=\"0\"] .tree-label { fill: var(--mask); }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-depth=\"0\"] .tree-sublabel { fill: var(--mask); opacity: 0.68; }\n");
            sb.Append("          svg[data-tree-ui] .tree-branch { fill: var(--tree-wash); stroke: color-mix(in srgb, var(--tree-hue) 48%, var(--lane-stroke)); }\n");
            sb.Append("          svg[data-tree-ui] .tree-leaf { fill: var(--mask); stroke: color-mix(in srgb, var(--tree-hue) 22%, var(--lane-stroke)); }\n");
            sb.Append("          svg[data-tree-ui] .tree-socket { fill: var(--mask); stroke: var(--tree-hue); pointer-events: none; }\n");
            sb.Append("          svg[data-tree-ui] .tree-accent { stroke: var(--tree-hue); pointer-events: none; }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-stack] { display: none; fill: var(--mask); stroke: color-mix(in srgb, var(--tree-hue) 70%, var(--lane-stroke)); }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-collapsed] [data-tree-stack] { display: inline; }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-hidden] { display: none; }\n");
            sb.Append("          svg[data-tree-ui] .tree-toggle-hit { fill: transparent; }\n");
            sb.Append("          svg[data-tree-ui] .tree-toggle-disc { fill: var(--mask); stroke: color-mix(in srgb, var(--tree-hue) 55%, var(--lane-stroke)); transition: stroke 0.15s ease, fill 0.15s ease; }\n");
            sb.Append("          svg[data-tree-ui] .tree-toggle-glyph { stroke: var(--text-muted); fill: none; transition: stroke 0.15s ease; }\n");
            sb.Append("          svg[data-tree-ui] .tree-toggle-count { display: none; }\n");
            sb.Append("          svg[data-tree-ui] .tree-count-pill { fill: var(--tree-hue); stroke: none; }\n");
            sb.Append("          svg[data-tree-ui] .tree-toggle-count text { fill: var(--mask); }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle] { cursor: pointer; outline: none; }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle][aria-expanded=\"true\"] .tree-toggle-plus { display: none; }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle][aria-expanded=\"false\"] .tree-toggle-count { display: inline; }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle][aria-expanded=\"false\"] .tree-toggle-disc { fill: var(--tree-hue); stroke: var(--tree-hue); }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle][aria-expanded=\"false\"] .tree-toggle-glyph { stroke: var(--mask); }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle]:hover .tree-toggle-disc,\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle]:focus-visible .tree-toggle-disc { stroke: var(--tree-hue); stroke-width: 2; }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle]:hover .tree-toggle-glyph,\n");
            sb.Append("          svg[data-tree-ui] [data-tree-toggle]:focus-visible .tree-toggle-glyph { stroke: var(--text); }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-expand-all] { cursor: pointer; outline: none; }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-expand-all] rect { fill: var(--mask); stroke: var(--lane-stroke); }\n");
            sb.Append("          svg[data-tree-ui] [data-tree-expand-all]:is(:hover, :focus-visible) rect { stroke: var(--arrow-emphasis); stroke-width: 2; }\n");
            sb.Append("          svg[data-tree-ui]:not([data-tree-any-collapsed]) [data-tree-expand-all] { display: none; }\n");
            if (changeReview.Active)
            {
                sb.Append("          svg[data-tree-ui] [class*=\"tree-hue-\"] { --tree-hue: var(--text-dim); --tree-wash: color-mix(in srgb, var(--text-dim) 6%, transparent); }\n");
                sb.Append("          svg[data-tree-ui] [data-node-id][data-change=\"added\"] { --tree-hue: var(--backend-stroke); --tree-wash: color-mix(in srgb, var(--backend-stroke) 11%, var(--mask)); }\n");
                sb.Append("          svg[data-tree-ui] [data-node-id][data-change=\"modified\"] { --tree-hue: var(--cloud-stroke); --tree-wash: color-mix(in srgb, var(--cloud-stroke) 12%, var(--mask)); }\n");
                sb.Append("          svg[data-tree-ui] [data-node-id][data-change=\"removed\"] { --tree-hue: var(--security-stroke); --tree-wash: color-mix(in srgb, var(--security-stroke) 7%, var(--mask)); }\n");
                sb.Append("          svg[data-tree-ui] [data-node-id][data-change] > :is(.tree-root, .tree-branch, .tree-leaf) { fill: var(--tree-wash); }\n");
                sb.Append("          svg[data-tree-ui] [data-tree-depth=\"0\"][data-change] .tree-label { fill: var(--text); }\n");
                sb.Append("          svg[data-tree-ui] [data-tree-depth=\"0\"][data-change] .tree-sublabel { fill: var(--text-muted); opacity: 1; }\n");
                sb.Append("          svg[data-tree-ui] [data-node-id][data-change=\"added\"] > :is(.tree-root, .tree-branch, .tree-leaf) { stroke: var(--backend-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-tree-ui] [data-node-id][data-change=\"modified\"] > :is(.tree-root, .tree-branch, .tree-leaf) { stroke: var(--cloud-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-tree-ui] [data-node-id][data-change=\"removed\"] > :is(.tree-root, .tree-branch, .tree-leaf) { stroke: var(--security-stroke); stroke-width: 1.6; stroke-dasharray: 0.1,3.4; stroke-linecap: round; }\n");
                sb.Append("          svg[data-tree-ui] path.tree-edge[data-edge-from][data-change=\"added\"] { stroke: var(--backend-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-tree-ui] path.tree-edge[data-edge-from][data-change=\"modified\"] { stroke: var(--cloud-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-tree-ui] path.tree-edge[data-edge-from][data-change=\"removed\"] { stroke: var(--security-stroke); stroke-width: 1.6; stroke-dasharray: 0.1,3.4; stroke-linecap: round; }\n");
            }
            sb.Append("          svg[data-tree-ui] [data-node-id][data-emphasis] > :is(.tree-root, .tree-branch, .tree-leaf) { stroke-width: 2.4; }\n");
            sb.Append("        </style>\n");
            sb.Append("\n");
            sb.Append("        <!-- Background Grid -->\n");
            sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
            sb.Append("\n");
            sb.Append("        <!-- Containment links -->\n");
            sb.Append(string.Join("\n", edges.Select(RenderEdge))).Append('\n');
            if (RenderJunctions() is { Length: > 0 } junctions) sb.Append(junctions).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Nodes -->\n");
            sb.Append(string.Join("\n", all.Select(RenderNode))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Branch toggles -->\n");
            sb.Append(string.Join("\n", all.Select(RenderToggle).Where(s => s.Length > 0))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Expand all (shown only while a branch is collapsed) -->\n");
            sb.Append($"        <g data-tree-expand-all=\"\" role=\"button\" tabindex=\"0\" aria-label=\"{expandAll}\">\n");
            sb.Append($"          <rect x=\"{N(Layout.Margin)}\" y=\"18\" width=\"{N(Math.Ceiling(Utils.TextUnits(expandAll) * 10.5 * ADVANCE + 24))}\" height=\"24\" rx=\"12\" stroke-width=\"1.2\"/>\n");
            sb.Append($"          <text x=\"{N(Layout.Margin + 12)}\" y=\"34\" class=\"t-primary\" font-size=\"10.5\" font-weight=\"650\">{expandAll}</text>\n");
            sb.Append("        </g>");
            if (legendEntries.Count > 0)
                sb.Append("\n\n        <!-- Legend -->\n").Append(Legend.RenderLegend(ctx, legendEntries, LegendLayoutFor(viewBox), entry => ChangeMarks.RenderChangeLegendSwatch(entry)!, locale));
            sb.Append('\n');
            sb.Append("      </svg>");
            return sb.ToString();
        }
    }
}
