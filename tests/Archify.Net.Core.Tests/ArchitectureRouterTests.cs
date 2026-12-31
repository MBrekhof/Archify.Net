using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Archify.Net;
using Xunit;

namespace Archify.Net.Tests;

// PORT-022 Task 3: replays tests/fixtures/js/architecture-router.json (tools/capture-fixtures.mjs:659-766). Each row is one
// architecture input; its router is built from the logged components, frames and options, every logged top-level call is
// made again and must give the logged result, and every callback the router makes is answered from the log, in order,
// after checking its kind and the hash of what it was asked.
public class ArchitectureRouterTests
{
    static readonly JsonArray Rows = (JsonArray)JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture("js/architecture-router.json")))!["rows"]!;

    public static IEnumerable<object[]> Inputs() => Rows.Select(row => new object[] { row!["input"]!.GetValue<string>() });

    [Theory, MemberData(nameof(Inputs))]
    public void Router_replays_upstream_calls(string input)
    {
        var row = Rows.Single(r => r!["input"]!.GetValue<string>() == input)!;
        var connections = row["connections"]!.AsArray().Select(node => (JsonObject)node!).ToList();
        var record = Assert.Single(row["routers"]!.AsArray())!;
        Assert.False(record["options"]!["automaticPlacement"]!.GetValue<bool>());
        // The compiler passes no router option beyond these without auto.
        Assert.Equal(["acceptSimplification", "automaticPlacement", "fixedCanvas", "frames", "readablePorts", "spaciousLabels", "spreadLanes"],
            record["options"]!["keys"]!.AsArray().Select(key => key!.GetValue<string>()));
        var components = new JsMap<string, Box>();
        foreach (var node in record["components"]!.AsArray())
        {
            var component = (JsonObject)node!;
            components.Set(component.Str("id")!, new Box
            {
                Id = component.Str("id")!, X = component.Num("x")!.Value, Y = component.Num("y")!.Value,
                Width = component.Num("width")!.Value, Height = component.Num("height")!.Value,
                Cx = component.Num("cx")!.Value, Cy = component.Num("cy")!.Value, Source = component,
            });
        }
        var frames = record["options"]!["frames"]!.AsArray().Select(node => (JsonObject)node!).Select(frame => new Frame(
            frame.Num("x")!.Value, frame.Num("y")!.Value, frame.Num("width")!.Value, frame.Num("height")!.Value,
            frame.Num("radius") ?? 0, frame.Str("kind"), frame.Str("label"))).ToList();
        var log = record["log"]!.AsArray().Select(node => (JsonObject)node!).ToList();
        var at = 0;

        JsonNode? Conn(JsonObject conn) => new JsonObject { ["conn"] = connections.FindIndex(c => ReferenceEquals(c, conn)) };
        JsonNode Points(IEnumerable<Pt> points) => new JsonArray([.. points.Select(point => (JsonNode?)new JsonArray(point.X, point.Y))]);
        JsonNode SidesNode(Sides sides) => new JsonObject { ["fromSide"] = sides.FromSide, ["toSide"] = sides.ToSide };
        bool Option(string key) => record["options"]![key]!.GetValue<bool>();
        Router router = null!;
        // The compiler's own callback calls the router again (acceptRoutes reads pathFor and the endpoint sides). The capture
        // logs those calls before the callback's answer, so they are replayed first, from inside the callback.
        bool Answer(string kind, JsonNode args)
        {
            while (at < log.Count && log[at]["call"] is not null) Call(log[at++]);
            Assert.True(at < log.Count && log[at]["answer"] is not null,
                $"{input}: the router asked {kind} {Js.Stringify(args)} at log entry {at}, where upstream logged {(at < log.Count ? log[at].ToJsonString() : "the end")}");
            var entry = log[at++];
            Assert.Equal(entry["answer"]!.GetValue<string>(), kind);
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Js.Stringify(args))))[..16];
            Assert.True(entry["args"]!.GetValue<string>() == hash, $"{input}: {kind} at log entry {at - 1} was asked {Js.Stringify(args)}");
            return entry["value"]!.GetValue<bool>();
        }
        router = Routing.CreateArchitectureRouter(components, connections, frames, record["options"]!["fixedCanvas"]!.GetValue<bool>(),
            (_, after) => Answer("acceptSimplification", new JsonArray([.. connections.Select(conn => after(conn) is { } routed ? Points(routed.Points) : null)])),
            routingOptions: new RouterOptions(ReadablePorts: Option("readablePorts"), SpreadLanes: Option("spreadLanes"), SpaciousLabels: Option("spaciousLabels")));

        // The capture encodes non-finite numbers as `{number: "NaN"}`.
        double[] ViewBox(JsonNode node) => node.AsArray().Select(value => value is JsonObject boxed
            ? double.Parse(boxed["number"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture) : value!.D()).ToArray();
        List<BorderSegment> Borders(JsonNode node) => node.AsArray().Select(border => (JsonObject)border!)
            .Select(border => new BorderSegment(border.Str("side")!, J.PtOf(border["start"]), J.PtOf(border["end"]))).ToList();
        JsonObject Connection(JsonNode node) => connections[(int)node["conn"]!.D()];

        while (at < log.Count)
        {
            var entry = log[at++];
            if (entry["sweep"] is not null) continue;
            Assert.True(entry["call"] is not null, $"{input}: upstream logged {entry.ToJsonString()} at {at - 1}, the router made no such callback");
            Call(entry);
        }

        void Call(JsonObject entry)
        {
            var name = entry["call"]!.GetValue<string>();
            var args = entry["args"]!.AsArray();
            JsonNode? result;
            switch (name)
            {
                case "pathFor":
                    result = Points(router.PathFor(Connection(args[0]!)).Points);
                    break;
                case "connectionEndpointSide":
                    result = router.ConnectionEndpointSide(Connection(args[0]!), args[1]!.GetValue<string>());
                    break;
                case "simplifyFinishedRoutes":
                {
                    JsMap<JsonObject, LabelRect>? detached = null;
                    if (args.Count > 3 && args[3] is JsonObject { } map)
                    {
                        detached = new();
                        foreach (var pair in map["map"]!.AsArray())
                        {
                            var rect = (JsonObject)pair![1]!;
                            var conn = Connection(pair[0]!);
                            detached.Set(conn, new LabelRect
                            {
                                Relation = conn, Label = rect.Str("label"), X = rect.Num("x")!.Value, Y = rect.Num("y")!.Value,
                                Width = rect.Num("width")!.Value, Height = rect.Num("height")!.Value, Lx = rect.Num("lx"), Ly = rect.Num("ly"),
                            });
                        }
                    }
                    router.SimplifyFinishedRoutes(ViewBox(args[0]!), Borders(args[1]!),
                        (conn, routed, sides, clearsFrame, isDetached) => Answer(name,
                            new JsonArray(Conn(conn), Points(routed.Points), SidesNode(sides), clearsFrame, isDetached)),
                        detached, entry["considers"] is null ? null : (conn, points) => Answer("shouldConsider", new JsonArray(Conn(conn), Points(points))),
                        repeat: args.Count > 5 && args[5]!["repeat"]!.GetValue<bool>());
                    result = null;
                    break;
                }
                case "repairFinishedRoutes":
                    Assert.True(args.Count > 3 && args[3]!["tryIncidentRepairs"]?.GetValue<bool>() == false,
                        $"{input}: repairFinishedRoutes with incident repairs is C13 (PORT-031)");
                    result = router.RepairFinishedRoutes(ViewBox(args[0]!), Borders(args[1]!), changes => Answer("repair",
                        new JsonArray([.. changes.Select(change => (JsonNode?)new JsonArray(Conn(change.Conn), Points(change.Routed.Points), SidesNode(change.Sides)))])),
                        checkBypasses: args[3]!["checkBypasses"]!.GetValue<bool>());
                    break;
                default:
                    throw new Xunit.Sdk.XunitException($"{input}: router method {name} is not ported");
            }
            Assert.True(Js.Stringify(entry["result"]) == Js.Stringify(result),
                $"{input}: {name}({Js.Stringify(args)}) at log entry {log.IndexOf(entry)} gave {Js.Stringify(result)}, upstream {Js.Stringify(entry["result"])}");
        }
    }
}
