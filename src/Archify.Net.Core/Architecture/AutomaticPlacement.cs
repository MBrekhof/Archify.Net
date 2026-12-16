using System.Text.Json.Nodes;

namespace Archify.Net;

// automatic-placement.mjs at v3.3.5. Signature stubs: PORT-031 task B replaces this file. The result records
// (DirectedColumnGroup, SharedSink) live in ArchitectureMeasures.cs.
public static class AutomaticPlacement
{
    // `automaticComponentPositions(arch, defaultSize = [120, 60], { fixedCanvasRecovery, balanceFanOut = false })`: id to
    // `[x, y]`. `arch` is the placement input (`{ ...arch, components: [{ ...c, size }] }`); fixedCanvasRecovery is
    // undefined, 'card-bounds', 'insets' or 'packing'.
    public static JsMap<string, Pt> AutomaticComponentPositions(JsonObject arch, double[]? defaultSize = null,
        string? fixedCanvasRecovery = null, bool balanceFanOut = false) => throw new NotImplementedException("PORT-031 task B");

    // `directedColumns(boxes, connections)`: `[{ columns, links, sharedSinks }]`.
    public static List<DirectedColumnGroup> DirectedColumns(JsMap<string, Box> boxes, IReadOnlyList<JsonObject> connections) =>
        throw new NotImplementedException("PORT-031 task B");
}
