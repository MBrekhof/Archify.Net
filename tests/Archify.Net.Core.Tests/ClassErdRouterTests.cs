using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Archify.Net;
using Xunit;

namespace Archify.Net.Tests;

// PORT-023 Task 2: replays tests/fixtures/js/class-erd-router.json (tools/capture-fixtures.mjs, the `c5router` capture). Each
// row is one class or erd input; each router it built is made again from the logged boxes, connections and scalar options.
// sideFor, portOrderFor and preferredCandidates are answered from the logged table by their arguments (a miss fails the row);
// the log is replayed in order: every top-level call must give the logged result, every write to `ports` is made again, and
// every simplifyFinishedRoutes callback (accept, shouldConsider) is answered from the log after checking the hash of what it
// was asked.
public class ClassErdRouterTests
{
    static readonly JsonArray Rows = (JsonArray)JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture("js/class-erd-router.json")))!["rows"]!;

    public static IEnumerable<object[]> Inputs() => Rows.Select(row => new object[] { row!["input"]!.GetValue<string>() });

    static readonly string[] ScalarOptions = ["componentGapPx", "compositionFloors", "crossingFreeGridFirst", "distinctAutomaticPorts",
        "maxPortSpacing", "minimumPortSpacing", "minimumTerminalSegmentPx", "portOrderFor", "preferReadableRoutes", "reservedSides"];
    static readonly string[] Callbacks = ["portOrderFor", "preferredCandidates", "sideFor"];

    [Theory, MemberData(nameof(Inputs))]
    public void Router_replays_upstream_calls(string input)
    {
        var row = Rows.Single(r => r!["input"]!.GetValue<string>() == input)!;
        foreach (var (node, index) in row["routers"]!.AsArray().Select((node, index) => (node!, index)))
            Replay($"{input} router {index}", (JsonObject)node);
    }

    static void Replay(string name, JsonObject record)
    {
        var connections = record["connections"]!.AsArray().Select(node => (JsonObject)node!.DeepClone()).ToList();
        var options = (JsonObject)record["options"]!;
        Assert.All(options.Select(pair => pair.Key), key => Assert.Contains(key, ScalarOptions));
        var callbacks = record["callbacks"]!.AsArray().Select(node => node!.GetValue<string>()).ToList();
        Assert.All(callbacks, key => Assert.Contains(key, Callbacks));
        var components = new JsMap<string, Box>();
        foreach (var node in record["components"]!.AsArray())
        {
            var component = (JsonObject)node!;
            components.Set(component.Str("id")!, new Box
            {
                Id = component.Str("id")!, X = component.Num("x") ?? double.NaN, Y = component.Num("y") ?? double.NaN,
                Width = component.Num("width")!.Value, Height = component.Num("height")!.Value,
                Cx = component.Num("cx") ?? double.NaN, Cy = component.Num("cy") ?? double.NaN, Source = component,
            });
        }
        var table = new Dictionary<string, JsonNode?>();
        foreach (var node in record["table"]!.AsArray())
            table[Js.Stringify(new JsonArray(node!["kind"]!.GetValue<string>(), node["key"]!.DeepClone()))] = node["value"];
        var log = record["log"]!.AsArray().Select(node => (JsonObject)node!).ToList();
        var at = 0;

        // The ERD renderer gives the router only the relationships between placed tables, but asks it for the sides of the others
        // too. The capture writes such a relationship out in full.
        JsonNode Conn(JsonObject conn) => connections.FindIndex(c => ReferenceEquals(c, conn)) is >= 0 and var index
            ? new JsonObject { ["conn"] = index } : conn.DeepClone();
        // The capture writes a non-finite number as `{ number: String(value) }` (an unplaced entity's NaN centre).
        static JsonNode Number(double value) => double.IsFinite(value) ? JsonValue.Create(value)
            : new JsonObject { ["number"] = double.IsNaN(value) ? "NaN" : value > 0 ? "Infinity" : "-Infinity" };
        JsonNode PtNode(Pt point) => new JsonArray(Number(point.X), Number(point.Y));
        JsonNode Points(IEnumerable<Pt> points) => new JsonArray([.. points.Select(point => (JsonNode?)PtNode(point))]);
        JsonNode SidesNode(Sides sides)
        {
            var node = new JsonObject { ["fromSide"] = sides.FromSide, ["toSide"] = sides.ToSide };
            if (sides.DeviationCount is { } count) node["deviationCount"] = count;
            return node;
        }
        JsonNode? Lookup(string kind, JsonArray key)
        {
            var id = Js.Stringify(new JsonArray(kind, key));
            Assert.True(table.TryGetValue(id, out var value), $"{name}: the router asked {id}, which upstream never asked");
            return value;
        }
        JsonObject Connection(JsonNode node) => node["conn"] is { } index ? connections[(int)index.D()] : (JsonObject)node.DeepClone();
        JsMap<JsonObject, Sides>? reservedSides = null;
        if (options["reservedSides"] is { } reserved)
        {
            reservedSides = new();
            foreach (var entry in reserved["map"]!.AsArray())
                reservedSides.Set(Connection(entry![0]!), new(entry[1].Str("fromSide")!, entry[1].Str("toSide")!));
        }

        var router = Routing.CreateRouter(components, connections, new RouterOptions(
            DistinctAutomaticPorts: options["distinctAutomaticPorts"]?.GetValue<bool>() ?? false,
            PreferReadableRoutes: options["preferReadableRoutes"]?.GetValue<bool>() ?? false,
            MaxPortSpacing: options["maxPortSpacing"]?.D(),
            MinimumPortSpacing: options["minimumPortSpacing"]?.D() ?? 0,
            CompositionFloors: options["compositionFloors"]?.GetValue<bool>() ?? true,
            CrossingFreeGridFirst: options["crossingFreeGridFirst"]?.GetValue<bool>() ?? false,
            ComponentGapPx: options["componentGapPx"]?.D() ?? 0,
            MinimumTerminalSegmentPx: options["minimumTerminalSegmentPx"]?.D() ?? 0,
            ReservedSides: reservedSides,
            SideFor: callbacks.Contains("sideFor")
                ? (conn, endpoint) => Lookup("sideFor", new JsonArray(Conn(conn), endpoint)) is JsonValue side && side.TryGetValue<string>(out var text) ? text : null
                : null,
            PortOrderFor: callbacks.Contains("portOrderFor")
                ? (conn, endpoint, side) => Lookup("portOrderFor", new JsonArray(Conn(conn), endpoint, side))?.D()
                : null,
            PreferredCandidates: callbacks.Contains("preferredCandidates")
                ? context => Lookup("preferredCandidates", new JsonArray(Conn(context.Conn), PtNode(context.Start), PtNode(context.End), context.FromSide, context.ToSide))
                    is JsonArray candidates ? candidates.Select(candidate => candidate!.AsArray().Select(J.PtOf).ToList()).ToList() : null
                : null));

        // The renderer's own callback calls the router again (the class accept reads pathFor). The capture logs those calls
        // before the callback's answer, so they are replayed first, from inside the callback.
        bool Answer(string kind, JsonNode args)
        {
            while (at < log.Count && log[at]["call"] is not null) Call(log[at++]);
            Assert.True(at < log.Count && log[at]["answer"] is not null,
                $"{name}: the router asked {kind} {Js.Stringify(args)} at log entry {at}, where upstream logged {(at < log.Count ? log[at].ToJsonString() : "the end")}");
            var entry = log[at++];
            Assert.Equal(entry["answer"]!.GetValue<string>(), kind);
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Js.Stringify(args))))[..16];
            Assert.True(entry["args"]!.GetValue<string>() == hash, $"{name}: {kind} at log entry {at - 1} was asked {Js.Stringify(args)}");
            return entry["value"]!.GetValue<bool>();
        }

        while (at < log.Count)
        {
            var entry = log[at++];
            if (entry["sweep"] is not null) continue;
            if (entry["setPort"] is not null)
            {
                var value = entry["value"]!;
                router.Ports.Set(connections[(int)entry["setPort"]!.D()], new SpreadPorts
                {
                    // erd-routing.mjs:239-241 may reserve one side only; the other stays absent.
                    From = value["from"] is { } from ? J.PtOf(from) : null, To = value["to"] is { } to ? J.PtOf(to) : null,
                });
                continue;
            }
            Assert.True(entry["call"] is not null, $"{name}: upstream logged {entry.ToJsonString()} at {at - 1}, the router made no such callback");
            Call(entry);
        }

        void Call(JsonObject entry)
        {
            var call = entry["call"]!.GetValue<string>();
            var args = entry["args"]!.AsArray();
            JsonNode? result;
            switch (call)
            {
                case "pathFor":
                    result = Points(router.PathFor(Connection(args[0]!)).Points);
                    break;
                case "connectionEndpointSide":
                    result = router.ConnectionEndpointSide(Connection(args[0]!), args[1]!.GetValue<string>());
                    break;
                case "inferredSides":
                    result = SidesNode(router.InferredSides(Connection(args[0]!)));
                    break;
                case "simplifyFinishedRoutes":
                {
                    Assert.True(args[3] is null, $"{name}: simplifyFinishedRoutes with detached labels is not logged for class or erd");
                    var viewBox = args[0]!.AsArray().Select(value => value!.D()).ToArray();
                    var borders = args[1]!.AsArray().Select(border => (JsonObject)border!)
                        .Select(border => new BorderSegment(border.Str("side")!, J.PtOf(border["start"]), J.PtOf(border["end"]))).ToList();
                    Func<JsonObject, List<Pt>, bool>? shouldConsider = args.Count > 4 && args[4]?.GetValue<string>() == "function"
                        ? (conn, points) => Answer("shouldConsider", new JsonArray(Conn(conn), Points(points)))
                        : null;
                    router.SimplifyFinishedRoutes(viewBox, borders,
                        (conn, routed, sides, clearsFrame, detached) => Answer(call,
                            new JsonArray(Conn(conn), Points(routed.Points), SidesNode(sides), clearsFrame, detached)),
                        null, shouldConsider);
                    result = null;
                    break;
                }
                default:
                    throw new Xunit.Sdk.XunitException($"{name}: router method {call} is not replayed");
            }
            Assert.True(Js.Stringify(entry["result"]) == Js.Stringify(result),
                $"{name}: {call}({Js.Stringify(args)}) at log entry {log.IndexOf(entry)} gave {Js.Stringify(result)}, upstream {Js.Stringify(entry["result"])}");
        }
    }
}
