using System.Text.Json.Nodes;

namespace Archify.Net;

// change-marks.mjs at v3.3.5: only the measurements the architecture router and composition share. The badges, markers,
// legend entries and data-change* attributes are C8's (inactive until that card).
public static class ChangeMarks
{
    const double ChangeEdgePrefixPx = 12;

    static bool IsMarked(JsonObject? item) => item.Str("change") is "added" or "modified" or "removed";

    public static double ChangeEdgeLabelExtraWidth(JsonObject? item) => IsMarked(item) ? ChangeEdgePrefixPx : 0;
}
