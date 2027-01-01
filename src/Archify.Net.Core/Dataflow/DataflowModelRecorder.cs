using System.Text.Json.Nodes;

namespace Archify.Net;

// The PORT-025 test seam (plan decision 4): records what tools/capture-fixtures.mjs's `?c7model` compiler instance reports to
// globalThis.__dfModel, in the same JSON shape (see the comment block there), so DataflowModelTests can replay
// tests/fixtures/js/dataflow-model.json row by row. Unset (null) in every render; only the test sets Current.
internal sealed class DataflowModelRecorder(string input)
{
    internal static readonly AsyncLocal<DataflowModelRecorder?> Current = new();

    public JsonArray StageRows { get; } = [];
    public JsonArray Compiles { get; } = [];

    JsonObject? rowsCall;
    List<JsonObject> flows = [];
    JsonObject? current;   // the bypass candidate being built; a probe outside the bypass loop is not recorded

    // dfModelJson: a non-finite number is written as its String().
    static JsonNode? Num(double value) => double.IsFinite(value) ? JsonValue.Create(value)
        : JsonValue.Create(double.IsNaN(value) ? "NaN" : value > 0 ? "Infinity" : "-Infinity");
    static JsonNode? Raw(JsonObject node, string key) => node[key]?.DeepClone();
    static JsonArray Points(IEnumerable<Pt> points) => [.. points.Select(p => (JsonNode?)new JsonArray(Num(p.X), Num(p.Y)))];
    static JsonArray Codes(ArchifyDiagnosticException error) => [.. error.Diagnostics.Select(d => (JsonNode?)d.Code)];
    int FlowIndex(JsonObject flow) => flows.FindIndex(other => ReferenceEquals(other, flow));

    // ---- stageRows (dataflow-layout.mjs wrapped) ----

    public void StageRowsCall(IReadOnlyList<JsonObject> nodes, IReadOnlyList<JsonObject> flowList, bool canReorder, double areaTop, double areaBottom,
        Func<JsonObject, double?, Box> measureNode)
    {
        JsonObject Box(JsonObject node, double? row, JsonNode? rowValue)
        {
            var b = measureNode(node, row);
            return new JsonObject { ["row"] = rowValue, ["x"] = Num(b.X), ["y"] = Num(b.Y), ["width"] = Num(b.Width), ["height"] = Num(b.Height) };
        }
        rowsCall = new JsonObject
        {
            ["input"] = input,
            ["nodes"] = new JsonArray([.. nodes.Select(node =>
            {
                var json = new JsonObject();
                if (node.ContainsKey("id")) json["id"] = Raw(node, "id");
                if (node.ContainsKey("stage")) json["stage"] = Raw(node, "stage");
                if (node.ContainsKey("row")) json["row"] = Raw(node, "row");
                return (JsonNode?)json;
            })]),
            ["flows"] = new JsonArray([.. flowList.Select(flow =>
            {
                var json = new JsonObject();
                if (flow.ContainsKey("from")) json["from"] = Raw(flow, "from");
                if (flow.ContainsKey("to")) json["to"] = Raw(flow, "to");
                return (JsonNode?)json;
            })]),
            ["options"] = new JsonObject { ["canReorder"] = canReorder, ["areaTop"] = Num(areaTop), ["areaBottom"] = Num(areaBottom) },
            ["boxes"] = new JsonArray([.. nodes.Select(node => (JsonNode?)(node.ContainsKey("row")
                ? new JsonArray(Box(node, node.Num("row"), Raw(node, "row")))
                : new JsonArray([.. DataflowCompilation.Layout.RowTops.Select((_, row) => (JsonNode?)Box(node, row, row))])))]),
            ["result"] = null, ["states"] = null, ["limited"] = null,
        };
        StageRows.Add(rowsCall);
    }

    public void StageRowsResult(List<JsonObject> baseline, List<JsonObject>? ordered) => rowsCall!["result"] = new JsonObject
    {
        ["baseline"] = new JsonArray([.. baseline.Select(node => Raw(node, "row"))]),
        ["ordered"] = ordered is null ? null : new JsonArray([.. ordered.Select(node => Raw(node, "row"))]),
    };

    public void StageRowsError(ArchifyDiagnosticException error)
    {
        var first = error.Diagnostics[0];
        var json = new JsonObject { ["code"] = first.Code };
        if (first.Evidence.ContainsKey("searchStates")) json["searchStates"] = first.Evidence["searchStates"]?.DeepClone();
        rowsCall!["result"] = new JsonObject { ["error"] = json };
    }

    public void Searched(int states, bool limited)
    {
        rowsCall!["states"] = states;
        rowsCall["limited"] = limited;
    }

    // ---- compileAtRows ----

    public CompileRecord Compile(List<JsonObject> rows, List<JsonObject> flowList, bool compareRows)
    {
        flows = flowList;
        var entry = new JsonObject
        {
            ["rows"] = new JsonArray([.. rows.Select(node => Raw(node, "row"))]), ["compareRows"] = compareRows, ["builds"] = new JsonArray(), ["result"] = null,
        };
        Compiles.Add(entry);
        return new(this, entry, compareRows);
    }

    public void Label(string kind) { if (current is not null) current["label"] = kind; }
    public void Ink(bool clear) { if (current is not null) current["ink"] = clear; }

    internal sealed class CompileRecord(DataflowModelRecorder recorder, JsonObject entry, bool compareRows)
    {
        public void Done(DataflowCompilation.Result result) => entry["result"] = compareRows ? new JsonObject
        {
            ["crossings"] = result.Crossings, ["bends"] = result.Bends, ["distance"] = Num(result.Distance),
            ["maxBends"] = result.Budget!.MaxBends, ["routesOverSuggestedBends"] = result.Budget.RoutesOverSuggestedBends,
            ["maxStretch"] = result.Budget.MaxStretch is { } stretch ? Num(stretch) : null,
        } : new JsonObject();

        public void Failed(ArchifyDiagnosticException error) => entry["result"] = new JsonObject { ["failed"] = Codes(error) };

        public BuildRecord Build(PortPlan plan)
        {
            var build = new JsonObject { ["plan"] = recorder.Plan(plan), ["baseline"] = null, ["phases"] = new JsonArray() };
            entry["builds"]!.AsArray().Add(build);
            return new(recorder, build);
        }
    }

    // ---- buildWithBypass ----

    internal sealed class BuildRecord(DataflowModelRecorder recorder, JsonObject build)
    {
        JsonObject? phase;
        JsonNode? judged;

        public void Failed(ArchifyDiagnosticException error) => build["baseline"] = new JsonObject { ["failed"] = Codes(error) };

        public void Baseline(DataflowCompilation.BypassCapture capture, bool returnedNull) =>
            build["baseline"] = returnedNull ? new JsonObject { ["null"] = true } : recorder.Metrics(capture, true) ?? new JsonObject();

        public void Phase(string name, List<DataflowCompilation.Proposal>? options)
        {
            phase = new JsonObject { ["phase"] = name, ["options"] = new JsonArray([.. (options ?? []).Select(p => (JsonNode?)recorder.Key(p))]), ["candidates"] = new JsonArray() };
            build["phases"]!.AsArray().Add(phase);
        }

        public void Candidate(DataflowCompilation.Proposal proposal)
        {
            recorder.current = new JsonObject { ["proposal"] = recorder.Key(proposal), ["label"] = null, ["ink"] = null, ["metrics"] = null, ["verdict"] = null };
            phase!["candidates"]!.AsArray().Add(recorder.current);
            judged = null;
        }

        public void Measured(DataflowCompilation.BypassCapture capture) => recorder.current!["metrics"] = recorder.Metrics(capture, false);
        void Verdict(JsonNode verdict) { recorder.current!["verdict"] = verdict; recorder.current = null; }
        public void ReturnedNull() => Verdict("null");
        public void LayoutFailure(ArchifyDiagnosticException error) => Verdict(new JsonObject { ["failed"] = Codes(error) });

        // `fits` and the thresholds beside it in their order, stopping at the first failing one.
        public void Judge(DataflowCompilation.BypassCapture baseline, DataflowCompilation.BypassCapture candidate,
            DataflowCompilation.RouteMetrics before, DataflowCompilation.RouteMetrics after, Func<DataflowCompilation.BypassCapture, bool> withinCrossingBudget)
        {
            JsonObject? rejected = !(candidate.Width <= baseline.Width) ? new() { ["rejected"] = "width" }
                : !(candidate.Height <= baseline.Height + 36) ? new() { ["rejected"] = "height" } : null;
            if (rejected is null)
            {
                foreach (var (flow, route) in candidate.Routes!.Entries)
                {
                    var b = baseline.Routes!.Get(flow)!;
                    if (!(route.Bends <= b.Bends)) { rejected = new() { ["rejected"] = "bends", ["flow"] = recorder.FlowIndex(flow) }; break; }
                    if (!(route.Stretch <= Math.Max(1.35, b.Stretch) + 0.0001)) { rejected = new() { ["rejected"] = "stretch", ["flow"] = recorder.FlowIndex(flow) }; break; }
                }
            }
            rejected ??= !(after.Bends <= 2) ? new() { ["rejected"] = "afterBends" } : !(after.Length <= before.Length * 1.38) ? new() { ["rejected"] = "length" }
                : !withinCrossingBudget(candidate) ? new() { ["rejected"] = "budget" } : null;
            judged = rejected ?? (JsonNode)"accepted";
        }

        public void Adopt(bool accepted)
        {
            if ((judged is JsonValue) != accepted) throw new InvalidOperationException($"dataflow-model: verdict {Js.Stringify(judged)}, port {(accepted ? "adopted" : "rejected")}");
            Verdict(judged!);
        }
    }

    // The port plan: a flow as `{ flow: index }`, a Map as its entries, no undefined members. Keys are in ordinal order: the
    // test sorts the fixture's, whose order only tells which object literal the plan was spread from.
    JsonNode? Plan(object? value) => value switch
    {
        null => null,
        JsonObject flow => new JsonObject { ["flow"] = FlowIndex(flow) },
        string text => text,
        bool flag => flag,
        double number => Num(number),
        JsMap<JsonObject, (string FromSide, string ToSide)> map => new JsonArray([.. map.Entries.Select(e => (JsonNode?)new JsonArray(Plan(e.Key), Sides(e.Value)))]),
        JsMap<JsonObject, JsonObject> map => new JsonArray([.. map.Entries.Select(e => (JsonNode?)new JsonArray(Plan(e.Key), Plan(e.Value)))]),
        JsMap<JsonObject, LaneTrack> map => new JsonArray([.. map.Entries.Select(e => (JsonNode?)new JsonArray(Plan(e.Key), Plan(e.Value)))]),
        List<(JsonObject First, JsonObject Second)> pairs => new JsonArray([.. pairs.Select(pair => (JsonNode?)new JsonArray(Plan(pair.First), Plan(pair.Second)))]),
        LaneTrack t => Record(("approach", t.Approach ? true : null), ("flank", t.Flank), ("fromSide", t.FromSide), ("reach", t.Reach), ("source", t.Source),
            ("target", t.Target), ("toSide", t.ToSide), ("wrap", t.Wrap), ("y", t.Y)),
        DiagonalTurn t => Record(("back", t.Back), ("hubSide", t.HubSide), ("out", t.Out), ("parallel", t.Parallel ? true : null), ("peerSide", t.PeerSide), ("reverse", t.Reverse ? true : null)),
        Bypass b => Record(("flow", b.Flow), ("inner", b.Inner), ("internal", b.Internal ? true : null), ("onward", b.Onward), ("over", b.Over),
            ("pairedEnd", b.PairedEnd), ("side", b.Side), ("sides", b.Sides is { } sides ? Sides(sides) : null)),
        PortPlan p => Record(("channels", p.Channels), ("exchanges", p.Exchanges), ("lanes", p.Lanes), ("mode", p.Mode), ("outside", p.Outside), ("returns", p.Returns),
            ("splitCorners", p.SplitCorners ? true : null), ("turn", p.Turn), ("verticalPairs", p.VerticalPairs)),

        _ => throw new InvalidOperationException(value.GetType().Name),
    };

    static JsonNode Sides((string FromSide, string ToSide) sides) => new JsonObject { ["fromSide"] = sides.FromSide, ["toSide"] = sides.ToSide };
    JsonObject Record(params (string Key, object? Value)[] members)
    {
        var json = new JsonObject();
        foreach (var (key, value) in members) if (value is not null) json[key] = value is JsonObject sides && key == "sides" ? sides : Plan(value);
        return json;
    }

    // An undefined lx/ly drops out of JSON.stringify.
    static JsonObject Rect(LabelRect rect)
    {
        var json = new JsonObject { ["x"] = Num(rect.X), ["y"] = Num(rect.Y), ["width"] = Num(rect.Width), ["height"] = Num(rect.Height) };
        if (rect.Lx is { } lx) json["lx"] = Num(lx);
        if (rect.Ly is { } ly) json["ly"] = Num(ly);
        return json;
    }

    JsonObject Key(DataflowCompilation.Proposal p)
    {
        var json = new JsonObject { ["flow"] = FlowIndex(p.Flow), ["side"] = p.Side, ["rail"] = Num(p.Rail), ["points"] = Points(p.Points) };
        if (p.SavedLength is { } savedLength)
        {
            json["savedLength"] = Num(savedLength);
            json["savedCrossings"] = Num(p.SavedCrossings!.Value);
        }
        return json;
    }

    JsonObject? Metrics(DataflowCompilation.BypassCapture capture, bool full)
    {
        if (capture.Routes is null) return null;
        var json = new JsonObject
        {
            ["width"] = Num(capture.Width), ["height"] = Num(capture.Height), ["crossings"] = capture.Crossings, ["bends"] = capture.Bends,
            ["crossedPairs"] = new JsonArray([.. capture.CrossedPairs!.Entries.Select(e => (JsonNode?)new JsonArray(e.Key, e.Value))]),
            ["routes"] = new JsonArray([.. capture.Routes.Entries.Select(e =>
            {
                var (flow, r) = (e.Key, e.Value);
                var route = new JsonObject
                {
                    ["flow"] = FlowIndex(flow), ["bends"] = r.Bends, ["length"] = Num(r.Length), ["stretch"] = Num(r.Stretch), ["stroke"] = Num(r.Stroke),
                    ["markerScale"] = Num(r.MarkerScale), ["sides"] = new JsonObject { ["fromSide"] = r.Sides.FromSide, ["toSide"] = r.Sides.ToSide },
                    ["rect"] = r.Rect is { } rect ? Rect(rect) : null,
                };
                if (full) route["points"] = Points(r.Points);
                return (JsonNode?)route;
            })]),
        };
        if (full)
        {
            json["options"] = new JsonArray([.. capture.Options!.Select(p => (JsonNode?)Key(p))]);
            json["compactOptions"] = new JsonArray([.. capture.CompactOptions!.Select(p => (JsonNode?)Key(p))]);
        }
        return json;
    }
}
