using System.Text.Json.Nodes;

namespace Archify.Net.Mcp;

/// <summary>The starting documents of <c>archify_get_template</c> (MCP-002). The port's own: upstream's draft guide first appears in
/// v3.4.0, after the pin. A re-pin to v3.4.0 or later should replace this by a port of that guide.</summary>
public static class Templates
{
    /// <param name="Example">The embedded upstream example the template is made from.</param>
    /// <param name="Budgets">Text units per field: every node and relationship may use its budget at the same time
    /// (McpTemplateTests holds them to that).</param>
    sealed record Row(string Example, (string Field, int Units)[] Budgets, string[] Tips);

    static readonly Dictionary<string, Row> Rows = new(StringComparer.Ordinal)
    {
        ["architecture"] = new("web-app",
            [("components.label", 28), ("components.sublabel", 36), ("components.tag", 24), ("connections.label", 24)],
            [
                "Follow the reader's main journey. Give components no position or size: layout.mode \"auto\" places them.",
                "A boundary states real isolation, ownership or runtime; list its members in wraps.",
                "Leave a connection label out only when both ends already say it.",
            ]),
        ["workflow"] = new("agent-tool-call",
            [("nodes.label", 20), ("nodes.sublabel", 26), ("nodes.tag", 20), ("edges.label", 14)],
            [
                "A lane is who does the step, a column is when. List the normal path in mainPath and put approvals and failures on their own nodes.",
                "Leave out node width, routes and sides: the compiler sizes nodes and routes edges.",
                "The colour legend names software roles. In another domain, rename them with meta.legend.entries.<kind>.label.",
            ]),
        ["sequence"] = new("cache-miss-request",
            [("participants.label", 16), ("participants.sublabel", 22), ("messages.label", 28)],
            [
                "Every message has a y. Leave 28 between messages, and at least 44 after a message with a one-line note (55 for two lines, 66 for three).",
                "A participant cannot send to itself: put an internal step in a note on a neighbouring message.",
            ]),
        ["dataflow"] = new("product-analytics",
            [("nodes.label", 17), ("nodes.sublabel", 22), ("nodes.tag", 22), ("flows.label", 17)],
            [
                "Use 2 to 5 stages. row (0 to 4) is optional: leave it out for automatic placement.",
                "Every flow needs a label. variant: default is ordinary data, emphasis primary data, security policy or personal data, dashed an async batch.",
            ]),
        ["lifecycle"] = new("deployment-release",
            [("states.label", 14), ("states.sublabel", 18), ("states.tag", 16), ("transitions.label", 10)],
            [
                "List the normal path in mainPath and write every transition, including those of the main path. The renderer places the states.",
                "A failure that can be recovered from needs a real transition back.",
            ]),
        ["erd"] = new("orders",
            [("entities.label", 28), ("entities.tag", 24), ("relationships.label", 24)],
            [
                "Show every column in attributes, with its SQL type. key is pk, fk or uk, or a list such as [\"pk\", \"fk\"]; an fk column also needs references, like \"orders.id\".",
                "tag names a domain. The tables of one domain must fill one rectangle of row/col cells: a row, a column or a block, no L shape.",
                "Leave out width: a table grows with its columns.",
            ]),
        ["tree"] = new("payment-platform",
            [("nodes.label", 32), ("nodes.sublabel", 44)],
            [
                "Every node except the root has exactly one parent. A link means containment, not a call.",
                "For a repository or a folder structure set layout.direction to \"right\".",
            ]),
        ["class"] = new("payments",
            [("types.label", 28), ("types.sublabel", 44), ("relationships.label", 18)],
            ["Use at most three columns and add rows instead: a wider grid makes all text smaller."]),
        ["timeline"] = new("payment-incident",
            [("events.title", 40), ("events.detail", 72)],
            [
                "at is an ISO 8601 time with a zone: Z or an offset such as +02:00.",
                "meta.evidence says whether the times are observed or illustrative. Do not call invented times observed.",
            ]),
        ["waterfall"] = new("checkout-request",
            [("spans.name", 36), ("spans.service", 24), ("spans.detail", 72)],
            [
                "A span has a start and either an end or a duration, in meta.unit. parent nests it; a parent's time is not added to its children's.",
                "meta.evidence says whether the times are measured or illustrative. Do not call invented times measured.",
            ]),
    };

    static readonly string[] MetaPresentation = ["animation", "visual_preset", "subtitle", "viewBox", "column_fit"];

    // The geometry an example pins on its nodes and relationships. Pins switch the automatic layout off, so an edited copy breaks.
    static readonly string[] Pins =
    [
        "pos", "size", "width", "fromSide", "toSide", "route", "via", "channelX", "channelY", "labelAt", "labelDx", "labelDy", "labelSegment",
    ];

    static readonly string[] SharedTips =
    [
        "Replace all content: the template shows the shape of the fields, not facts. Keep ids unique, short and lowercase.",
        "Keep meta.output a plain file name such as shop.html. Where the page goes is the tool's output argument.",
        "Write all text in the user's language. Set meta.locale when that is en, zh-CN, zh-TW, es, ko, ar, ru or th. For any other language leave meta.locale out: the viewer around your text is then English.",
    ];

    public static IReadOnlyCollection<string> Types => Rows.Keys;

    /// <summary>The example of a type without what upstream's authoring-defaults.md calls no defaults: presentation and pins.</summary>
    public static JsonObject Template(string type)
    {
        var document = JsonNode.Parse(Resources.Example($"{Rows[type].Example}.{type}.json"))!.AsObject();
        var meta = document["meta"]!.AsObject();
        foreach (var key in MetaPresentation) meta.Remove(key);
        meta["output"] = $"{type}.html";
        if (type == "architecture") document["layout"] = new JsonObject { ["mode"] = "auto" };
        foreach (var item in document.Select(entry => entry.Value).OfType<JsonArray>().SelectMany(list => list).OfType<JsonObject>())
            foreach (var key in Pins) item.Remove(key);
        return document;
    }

    /// <summary>Field (<c>list.name</c>) to text units.</summary>
    public static IReadOnlyList<(string Field, int Units)> Budgets(string type) => Rows[type].Budgets;

    public static JsonObject Reply(string type, bool full)
    {
        var row = Rows[type];
        static JsonObject Call(string tool, params (string Key, string Value)[] arguments) => new()
        {
            ["tool"] = tool,
            ["arguments"] = new JsonObject(arguments.Select(a => KeyValuePair.Create(a.Key, (JsonNode?)a.Value))),
        };
        const string yours = "<your JSON object>";
        var reply = new JsonObject
        {
            ["ok"] = true, ["type"] = type, ["detail"] = full ? "full" : "minimal",
            ["tips"] = new JsonArray([.. row.Tips.Concat(SharedTips).Select(tip => (JsonNode)tip)]),
            ["textBudgets"] = new JsonObject
            {
                ["unit"] = "Maximum length. An ASCII character counts as 1, a Chinese, Japanese or Korean character as 2.",
                ["fields"] = new JsonObject(row.Budgets.Select(b => KeyValuePair.Create(b.Field, (JsonNode?)b.Units))),
            },
            ["template"] = Template(type),
            ["next"] = new JsonObject
            {
                ["validate"] = Call("archify_validate", ("type", type), ("diagram", yours)),
                ["finalize"] = Call("archify_finalize", ("type", type), ("diagram", yours), ("output", $"<folder>/{type}.html")),
            },
        };
        if (full)
        {
            reply["schema"] = JsonNode.Parse(Resources.Text($"schemas/{type}.schema.json"));
            reply["commonSchema"] = JsonNode.Parse(Resources.Text("schemas/common.schema.json"));
        }
        else reply["next"]!["allFieldsAndValues"] = Call("archify_get_template", ("type", type), ("detail", "full"));
        return reply;
    }
}
