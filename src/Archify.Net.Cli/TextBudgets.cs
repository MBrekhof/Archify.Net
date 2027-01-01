using System.Text.Json.Nodes;

namespace Archify.Net.Cli;

// bin/cli/text-budgets.mjs: text units that fit the usual card, label and note of a native diagram.
public static class TextBudgets
{
    // Usable line widths exclude padding and icon rails. Lifecycle v3 also
    // imposes a single-line input limit before rendering its larger reader cards.
    static double Budget(double width, double lines, double floor) => lines * Math.Floor(width / (floor * NodeTextFit.WidthFactor));

    public const string DetailGuidance = "Optional node or relationship string for the full condition. Cite label and detail together.";

    public static JsonObject For(string type) => new()
    {
        ["title"] = type == "architecture" ? Budget(340 - NodeTextFit.HorizontalPadding, 2, 12)
            : type == "lifecycle" ? Budget(212, 1, 12) : Budget(144, 2, 12),
        ["sublabel"] = type == "lifecycle" ? Budget(212, 1, 10) : Budget(144, 2, 10),
        ["tag"] = Budget(96, 1, 10), ["edgeLabel"] = Budget(108, 2, 10), ["note"] = Budget(192, 3, 10), ["heading"] = Budget(180, 1, 10),
        ["member"] = Budget(240, 1, 10),
    };
}
