using System.Text.RegularExpressions;

namespace Archify.Net;

// A marker definition read from SVG (arrowhead.mjs markerDefinition): `{ scaleX, scaleY, [points], refX, refY, markerUnits,
// angle, [hull] }`, or `{ empty: true }` for a marker that paints nothing. Angle null is `orient="auto"`.
public sealed record ArrowheadDefinition(double ScaleX, double ScaleY, double RefX, double RefY, string? MarkerUnits, double? Angle,
    IReadOnlyList<Pt>? Points = null, bool Empty = false, IReadOnlyList<Pt>? Hull = null);

// The drawn arrowhead: `{ points, bounds }`.
public sealed record ArrowheadMarker(List<Pt> Points, Rect Bounds);

// arrowhead.mjs at v3.5.0, whole. The renderers only feed the parser the fixed markers of change-marks.mjs; the checker
// (C11) runs it on arbitrary SVG.
public static class Arrowhead
{
    static readonly Pt[] ArrowheadPoints = [new(0, 7), new(10, 3.5), new(0, 0)];
    // The open chevron used by the connector families: a filled concave outline
    // whose sharp tip sits on the marker reference point and whose rounded arm
    // ends stay inside the 10 x 7 marker viewport. Geometry checks use its hull.
    public static readonly IReadOnlyList<Pt> ChevronPoints =
    [
        new(9, 3.5), new(4.06, 0.17), new(3.55, 0.06), new(3.11, 0.35), new(3.01, 0.86), new(3.3, 1.29), new(6.57, 3.5),
        new(3.3, 5.71), new(3.01, 6.14), new(3.11, 6.65), new(3.55, 6.94), new(4.06, 6.83),
    ];
    public static readonly string ChevronPolygon = string.Join(", ", ChevronPoints.Select(p => $"{Js.Num(p.X)} {Js.Num(p.Y)}"));
    static readonly IReadOnlyList<Pt> ChevronHull = ConvexHull(ChevronPoints);
    // Renderers predict collisions before choosing a marker family, so their
    // standard shape covers both the legacy triangle and the chevron.
    public static readonly ArrowheadDefinition StandardArrowhead = new(1, 1, 9, 3.5, "strokeWidth", null, Hull: ConvexHull([.. ArrowheadPoints, .. ChevronPoints]));
    static readonly ArrowheadDefinition ChevronMarker = StandardArrowhead with { Hull = ChevronHull };
    static readonly Regex ArrowheadId = JsRegex.Rx(@"^arrowhead(?:-[\w-]+)?$");
    static readonly Regex SvgAngle = JsRegex.Rx(@"^([+-]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?)(deg|rad|grad|turn)?$", true);
    static readonly Regex SvgAlignment = JsRegex.Rx(@"^x(Min|Mid|Max)Y(Min|Mid|Max)$");
    static double AlignmentFraction(string key) => key switch { "Min" => 0, "Mid" => 0.5, _ => 1 };
    static readonly Dictionary<string, double> RadiansPerUnit = new(StringComparer.Ordinal)
        { ["deg"] = Math.PI / 180, ["rad"] = 1, ["grad"] = Math.PI / 200, ["turn"] = 2 * Math.PI };
    static readonly Dictionary<string, double> RefXKeywords = new(StringComparer.Ordinal) { ["left"] = 0, ["center"] = 5, ["right"] = 10 };
    static readonly Dictionary<string, double> RefYKeywords = new(StringComparer.Ordinal) { ["top"] = 0, ["center"] = 3.5, ["bottom"] = 7 };
    static readonly HashSet<string> DescriptiveElements = new(StringComparer.Ordinal) { "title", "desc", "metadata" };
    static readonly (string Name, string Initial)[] InheritedPaint =
    [
        ("visibility", "visible"), ("fill", "black"), ("fill-opacity", "1"),
        ("stroke", "none"), ("stroke-opacity", "1"), ("stroke-width", "1"), ("color", "black"),
    ];
    static readonly HashSet<string> MarkerPresentationNames = new(InheritedPaint.Select(p => p.Name).Concat(["display", "opacity", "overflow"]), StringComparer.Ordinal);
    static readonly HashSet<string> UnsupportedMarkerEffects = new(StringComparer.Ordinal)
    {
        "all", "animation", "animation-name", "content-visibility",
        "d", "transform", "transform-origin", "transform-box", "translate", "rotate", "scale", "offset", "zoom",
        "clip", "clip-path", "mask", "filter", "overflow-x", "overflow-y",
        "marker", "marker-start", "marker-mid", "marker-end", "vector-effect", "stroke-dasharray", "stroke-dashoffset",
    };
    // A hex escape eats one whitespace (CRLF counts as one) after it.
    const string CssEscapeSource = @"\\(?:[0-9a-f]{1,6}(?:\r\n|[ \t\n\f\r])?|[^\n\r\f])";
    static readonly Regex CssEscape = JsRegex.Rx(CssEscapeSource, true);
    static readonly Regex HexStart = JsRegex.Rx("^[0-9a-f]", true);
    // The `is` flags: `i` through Rx, `s` by writing the one dot as [\s\S]. The \u0080-\uffff ranges are written as the
    // characters themselves, which is the form Rx's class translator reads as a range.
    const string NonAscii = "\u0080-\uffff";
    static readonly Regex CssDeclaration = JsRegex.Rx(
        "^((?:--|-?(?:[_a-z" + NonAscii + "]|" + CssEscapeSource + "))"
        + "(?:[\\w" + NonAscii + "-]|" + CssEscapeSource + ")*)\\s*:\\s*([\\s\\S]*?)\\s*(!\\s*important)?\\s*$", true);
    // Alternation order matters: comment, string, escape, then the single structural characters.
    static readonly Regex CssStyleToken = JsRegex.Rx(string.Join("|",
        @"\/\*[\s\S]*?(?:\*\/|$)",
        @"""(?:\\(?:\r\n|[\s\S])|[^""\\\r\n\f])*""|'(?:\\(?:\r\n|[\s\S])|[^'\\\r\n\f])*'",
        CssEscapeSource,
        @"[()[\]{};'""\\]"), true);
    static string? CssClosingToken(string token) => token switch { "(" => ")", "[" => "]", "{" => "}", _ => null };
    static readonly Regex SvgStyleEntity = JsRegex.Rx(@"&(?:quot;|apos;|amp;|lt;|gt;|#(?:x[0-9a-f]+|[0-9]+);?)", true);
    static string? SvgStyleEntityText(string entity) => entity switch { "&quot;" => "\"", "&apos;" => "'", "&amp;" => "&", "&lt;" => "<", "&gt;" => ">", _ => null };
    static readonly HashSet<string> VisibilityValues = new(StringComparer.Ordinal) { "visible", "hidden", "collapse", "inherit", "initial", "unset" };
    static readonly HashSet<string> CssNamedColors = new((
        "aliceblue antiquewhite aqua aquamarine azure beige bisque black blanchedalmond blue blueviolet brown burlywood "
        + "cadetblue chartreuse chocolate coral cornflowerblue cornsilk crimson cyan darkblue darkcyan darkgoldenrod "
        + "darkgray darkgreen darkgrey darkkhaki darkmagenta darkolivegreen darkorange darkorchid darkred darksalmon "
        + "darkseagreen darkslateblue darkslategray darkslategrey darkturquoise darkviolet deeppink deepskyblue dimgray "
        + "dimgrey dodgerblue firebrick floralwhite forestgreen fuchsia gainsboro ghostwhite gold goldenrod gray green "
        + "greenyellow grey honeydew hotpink indianred indigo ivory khaki lavender lavenderblush lawngreen lemonchiffon "
        + "lightblue lightcoral lightcyan lightgoldenrodyellow lightgray lightgreen lightgrey lightpink lightsalmon "
        + "lightseagreen lightskyblue lightslategray lightslategrey lightsteelblue lightyellow lime limegreen linen "
        + "magenta maroon mediumaquamarine mediumblue mediumorchid mediumpurple mediumseagreen mediumslateblue "
        + "mediumspringgreen mediumturquoise mediumvioletred midnightblue mintcream mistyrose moccasin navajowhite "
        + "navy oldlace olive olivedrab orange orangered orchid palegoldenrod palegreen paleturquoise palevioletred "
        + "papayawhip peachpuff peru pink plum powderblue purple rebeccapurple red rosybrown royalblue saddlebrown "
        + "salmon sandybrown seagreen seashell sienna silver skyblue slateblue slategray slategrey snow springgreen "
        + "steelblue tan teal thistle tomato turquoise violet wheat white whitesmoke yellow yellowgreen").Split(' '), StringComparer.Ordinal);
    const string CssNumber = @"[+-]?(?:\d*\.\d+|\d+)(?:e[+-]?\d+)?";
    static readonly Regex CssNumberOrPercent = JsRegex.Rx($"^{CssNumber}%?$");
    static readonly Regex CssHue = JsRegex.Rx($"^{CssNumber}(?:deg|grad|rad|turn)?$");
    static readonly Regex WebkitPrefix = JsRegex.Rx("^-webkit-");
    static readonly Regex CssWhitespaceEdges = JsRegex.Rx(@"^[ \t\n\f\r]+|[ \t\n\f\r]+$");
    static readonly Regex CssWhitespaceRun = JsRegex.Rx(@"[ \t\n\f\r]+");
    static readonly Regex JsWhitespaceRun = JsRegex.Rx(@"\s+");
    static readonly Regex EndsWithLetter = JsRegex.Rx("[a-z]$", true);
    static readonly Regex ShortHex = JsRegex.Rx("^#(?:[0-9a-f]{3}|[0-9a-f]{6})$");
    static readonly Regex AlphaHex = JsRegex.Rx("^#(?:[0-9a-f]{4}|[0-9a-f]{8})$");
    static readonly Regex ColorFunction = JsRegex.Rx(@"^(rgba?|hsla?)\(([^()]*)\)$");
    static readonly Regex CssVariable = JsRegex.Rx(@"^var\([ \t\n\f\r]*--[\w-]+[ \t\n\f\r]*(?:,([\s\S]*))?\)$");

    static List<Pt> ConvexHull(IEnumerable<Pt> points)
    {
        var sorted = points.ToList();
        Js.Sort(sorted, (a, b) => a.X - b.X is var d && d != 0 ? d : a.Y - b.Y);
        static double Cross(Pt o, Pt a, Pt b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        static List<Pt> Half(IEnumerable<Pt> list)
        {
            var half = new List<Pt>();
            foreach (var point in list)
            {
                while (half.Count >= 2 && Cross(half[^2], half[^1], point) <= 0) half.RemoveAt(half.Count - 1);
                half.Add(point);
            }
            half.RemoveAt(half.Count - 1);
            return half;
        }
        return [.. Half(sorted), .. Half(Enumerable.Reverse(sorted))];
    }

    // Work within one subpath. SVG uses the last direction reaching its endpoint,
    // even if the last command is stationary or its endpoint derivative vanishes.
    public static Segment? MarkerApproach(IReadOnlyList<PathCommand>? commands)
    {
        if (commands is null || commands.Count == 0) return null;
        var tip = commands[^1].End;
        bool ReachesTip(Pt point) => Js.Hypot(tip.X - point.X, tip.Y - point.Y) > 1e-9;
        for (var index = commands.Count - 1; index >= 0; index -= 1)
        {
            var (start, control) = (commands[index].Start, commands[index].Control);
            if (control is { } c && ReachesTip(c)) return new(c, tip);
            if (ReachesTip(start)) return new(start, tip);
        }
        // A drawable subpath with no direction uses the positive x-axis.
        return new(new Pt(tip.X - 1, tip.Y), tip);
    }

    // The SVG endpoint is the marker's reference point. `definition` null is upstream's null (no marker); pass
    // StandardArrowhead for the default argument.
    public static ArrowheadMarker? ArrowheadTriangle(Pt? tip, Pt? before, double stroke, ArrowheadDefinition? definition)
    {
        if (tip is not { } tipPoint || before is not { } beforePoint || definition is null || definition.Empty) return null;
        var visiblePoints = definition.Points ?? definition.Hull ?? ArrowheadPoints;
        var unitFactor = definition.MarkerUnits == "userSpaceOnUse" ? 1 : stroke;
        var scaleX = definition.ScaleX * unitFactor;
        var scaleY = definition.ScaleY * unitFactor;
        if (!(scaleX > 0 && scaleY > 0 && double.IsFinite(scaleX) && double.IsFinite(scaleY))) return null;
        var dx = tipPoint.X - beforePoint.X;
        var dy = tipPoint.Y - beforePoint.Y;
        var length = Js.Hypot(dx, dy);
        if (length == 0) return null;
        var ux = definition.Angle is { } angle ? JsMath.Cos(angle) : dx / length;
        var uy = definition.Angle is { } sinAngle ? JsMath.Sin(sinAngle) : dy / length;
        var points = visiblePoints.Select(v =>
        {
            var x = (v.X - definition.RefX) * scaleX;
            var y = (v.Y - definition.RefY) * scaleY;
            return new Pt(tipPoint.X + x * ux - y * uy, tipPoint.Y + x * uy + y * ux);
        }).ToList();
        // Math.min(...[]) is Infinity and Math.max(...[]) -Infinity; a NaN coordinate makes the bound NaN.
        var (minX, minY, maxX, maxY) = (double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
        foreach (var point in points)
        {
            (minX, minY) = (Math.Min(minX, point.X), Math.Min(minY, point.Y));
            (maxX, maxY) = (Math.Max(maxX, point.X), Math.Max(maxY, point.Y));
        }
        return new(points, new Rect(minX, minY, maxX - minX, maxY - minY));
    }

    // Use the drawn chevron when the connector family is already known.
    public static ArrowheadMarker? ChevronArrowhead(Pt? tip, Pt? before, double stroke) => ArrowheadTriangle(tip, before, stroke, ChevronMarker);

    public static ArrowheadMarker? ArrowheadForPath(IReadOnlyList<PathCommand>? commands, double stroke) =>
        MarkerApproach(commands) is { } approach ? ArrowheadTriangle(approach.End, approach.Start, stroke, StandardArrowhead) : null;

    // The bounds check handles the rectangle's axes. Each edge of the visible
    // arrowhead supplies another separating axis.
    public static bool MaskCoversArrowhead(Rect rect, ArrowheadMarker? marker)
    {
        if (marker is null || !Geometry.RectsOverlap(rect, marker.Bounds)) return false;
        var points = marker.Points;
        var count = points.Count;
        double sumX = 0, sumY = 0;
        foreach (var point in points) { sumX += point.X; sumY += point.Y; }
        var center = new Pt(sumX / count, sumY / count);
        var right = rect.X + rect.Width;
        var bottom = rect.Y + rect.Height;
        Pt[] corners = [new(rect.X, rect.Y), new(right, rect.Y), new(right, bottom), new(rect.X, bottom)];
        for (var index = 0; index < count; index++)
        {
            var (x, y) = (points[index].X, points[index].Y);
            var next = points[(index + 1) % count];
            double Project(Pt p) => (next.X - x) * (p.Y - y) - (next.Y - y) * (p.X - x);
            var projected = Project(center);
            var sign = projected > 0 ? 1 : projected < 0 ? -1 : projected;   // Math.sign: NaN stays NaN
            if (!corners.Any(corner => sign * Project(corner) > 1e-7)) return false;
        }
        return true;
    }

    // null: auto. NaN: not an angle.
    static double? MarkerAngle(string value)
    {
        var orient = Js.Trim(SvgTags.DecodeNumericReferences(value));
        // auto-start-reverse behaves like auto at marker-end.
        if (orient is "auto" or "auto-start-reverse") return null;
        var match = SvgAngle.Match(orient);
        if (!match.Success) return double.NaN;
        var unit = match.Groups[2].Success ? match.Groups[2].Value.ToLowerInvariant() : "deg";
        return Js.ToNumber(match.Groups[1].Value) * RadiansPerUnit[unit];   // the regex admits these four units only
    }

    static bool MatchesSvgNumbers(string? value, double[] expected)
    {
        var numbers = SvgTags.ParseSvgNumberList(value);
        return numbers?.Length == expected.Length && numbers.SequenceEqual(expected);
    }

    // The convex outline of a recognised standard marker shape; ArrowheadPoints itself for the triangle.
    static IReadOnlyList<Pt>? StandardPolygonHull(string? value)
    {
        var points = SvgTags.ParseSvgNumberList(value);
        if (points?.Length == 8 && points[6] == points[0] && points[7] == points[1]) points = points[..6];
        if (points?.Length == 6 && ArrowheadPoints.All(p =>
            new[] { 0, 2, 4 }.Any(index => points[index] == p.X && points[index + 1] == p.Y))) return ArrowheadPoints;
        return points?.Length == ChevronPoints.Count * 2
            && ChevronPoints.Select((p, index) => points[index * 2] == p.X && points[index * 2 + 1] == p.Y).All(same => same) ? ChevronHull : null;
    }

    static bool HasUnsupportedMarkerEffect(string name)
    {
        var property = WebkitPrefix.Replace(name, "");
        return UnsupportedMarkerEffects.Contains(property) || property.StartsWith("mask-", StringComparison.Ordinal) || property.StartsWith("offset-", StringComparison.Ordinal);
    }

    static readonly string Replacement = new((char)0xFFFD, 1);

    static string DecodeCssEscapes(string value) => CssEscape.Replace(value, escape =>
    {
        var code = escape.Value[1..];
        if (!HexStart.IsMatch(code)) return code;
        var point = Js.ParseInt(code, 16);
        return point > 0 && point <= 0x10ffff && !(point >= 0xd800 && point <= 0xdfff)
            ? char.ConvertFromUtf32((int)point) : Replacement;
    });

    static List<string>? SplitMarkerStyle(string style)
    {
        var declarations = new List<string>();
        var closingTokens = new List<string>();
        var declaration = "";
        var previousEnd = 0;
        // Semicolons in strings, functions, and custom property blocks are value text.
        for (var match = CssStyleToken.Match(style); match.Success; match = match.NextMatch())
        {
            var (token, index) = (match.Value, match.Index);
            declaration += style[previousEnd..index];
            previousEnd = index + token.Length;
            if (token.StartsWith("/*", StringComparison.Ordinal))
            {
                if (token.Length < 4 || !token.EndsWith("*/", StringComparison.Ordinal)) return null;
                declaration += " ";
                continue;
            }
            if (CssClosingToken(token) is { } closer) closingTokens.Add(closer);
            if (token is ")" or "]" or "}")
            {
                if (closingTokens.Count == 0 || closingTokens[^1] != token) return null;   // `pop() !== token`; the caller returns either way
                closingTokens.RemoveAt(closingTokens.Count - 1);
            }
            if (token is "\"" or "'" or "\\") return null;
            if (token == ";" && closingTokens.Count == 0)
            {
                declarations.Add(declaration);
                declaration = "";
            }
            else
            {
                declaration += token;
            }
        }
        if (closingTokens.Count > 0) return null;
        declarations.Add(declaration + style[previousEnd..]);
        return declarations;
    }

    static string TrimCssWhitespace(string value) => CssWhitespaceEdges.Replace(value, "");

    static string LowerAscii(string value) => string.Create(value.Length, value, (span, source) =>
    {
        for (var i = 0; i < source.Length; i++) span[i] = source[i] is >= 'A' and <= 'Z' ? (char)(source[i] | 0x20) : source[i];
    });

    static string PresentationValue(string value) => LowerAscii(TrimCssWhitespace(value));

    static Dictionary<string, string>? MarkerPresentation(Dictionary<string, string> attrs, bool outsideMarker)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        bool Unsupported(string name) => name == "all" || (!outsideMarker && HasUnsupportedMarkerEffect(name));
        foreach (var (name, value) in attrs)
        {
            if ((!outsideMarker && name == "hidden") || Unsupported(name)) return null;
            if (MarkerPresentationNames.Contains(name)) properties[name] = PresentationValue(SvgTags.DecodeNumericReferences(value));
        }

        // A named entity is looked up by its exact spelling: `&QUOT;` matches the pattern and stays as written.
        var style = SvgStyleEntity.Replace(attrs.GetValueOrDefault("style") ?? "",
            entity => SvgStyleEntityText(entity.Value) ?? SvgTags.DecodeNumericReferences(entity.Value));
        var declarations = SplitMarkerStyle(style);
        if (declarations is null) return null;
        var important = new HashSet<string>(StringComparer.Ordinal);
        foreach (var declaration in declarations)
        {
            var trimmed = Js.Trim(declaration);
            if (trimmed.Length == 0) continue;
            var match = CssDeclaration.Match(trimmed);
            if (!match.Success) return null;
            var (property, value, priority) = (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Success && match.Groups[3].Length > 0);
            var name = Js.ToLowerCase(DecodeCssEscapes(property));
            if (name.StartsWith("--", StringComparison.Ordinal)) continue;
            if (value.Length == 0 || Unsupported(name)) return null;
            if (!MarkerPresentationNames.Contains(name)) continue;
            if (!priority && important.Contains(name)) continue;
            if (priority) important.Add(name);
            properties[name] = PresentationValue(DecodeCssEscapes(value));
        }
        if (properties.Values.Any(value => value is "revert" or "revert-layer")) return null;
        return properties;
    }

    static bool IsZeroOpacity(string? value)
    {
        value ??= "";
        return !EndsWithLetter.IsMatch(value) && SvgTags.ParseSvgLength(value, 1) <= 0;
    }

    // Accept numeric rgb()/hsl() forms whose alpha we can resolve without CSS evaluation.
    static string FunctionalColor(string functionName, string args)
    {
        var legacy = args.Contains(',');
        var parts = args.Split(legacy ? ',' : '/').Select(TrimCssWhitespace).ToArray();
        var channels = legacy ? parts.Take(3).ToArray() : CssWhitespaceRun.Split(parts[0]);
        var alpha = parts.Length > (legacy ? 3 : 1) ? parts[legacy ? 3 : 1] : null;
        if (parts.Length > (legacy ? 4 : 2) || channels.Length != 3) return "unsupported";
        var hsl = functionName.StartsWith("hsl", StringComparison.Ordinal);
        var validChannels = channels.Select((channel, index) =>
            (!legacy && channel == "none") || (hsl && index == 0
                ? CssHue.IsMatch(channel)
                : CssNumberOrPercent.IsMatch(channel) && (!legacy || !hsl || channel.EndsWith('%')))).All(valid => valid);
        if (!validChannels || (legacy && !hsl && channels.Any(channel => channel.EndsWith('%') != channels[0].EndsWith('%'))))
        {
            return "unsupported";
        }
        if (alpha is null) return "opaque";
        if (!legacy && alpha == "none") return "none";
        if (!CssNumberOrPercent.IsMatch(alpha)) return "unsupported";
        return Js.ParseFloat(alpha) <= 0 ? "none" : "opaque";
    }

    static string LiteralColor(string value)
    {
        if (value == "transparent") return "none";
        if (CssNamedColors.Contains(value) || ShortHex.IsMatch(value)) return "opaque";
        if (AlphaHex.IsMatch(value))
        {
            return Js.ParseInt(value[(value.Length == 5 ? ^1 : ^2)..], 16) == 0 ? "none" : "opaque";
        }
        var fn = ColorFunction.Match(value);
        return fn.Success ? FunctionalColor(fn.Groups[1].Value, fn.Groups[2].Value) : "unsupported";
    }

    static string MarkerPaintColor(string value, string color)
    {
        if (value == "none") return "none";
        var resolved = value == "currentcolor" ? color : value;
        var variable = CssVariable.Match(resolved);
        // Archify's theme supplies solid colors. A fallback must also be known to paint.
        if (variable.Success)
        {
            return !variable.Groups[1].Success || LiteralColor(TrimCssWhitespace(variable.Groups[1].Value)) == "opaque" ? "opaque" : "unsupported";
        }
        return LiteralColor(resolved);
    }

    // null: not the standard marker. Empty: paints nothing.
    static (bool Empty, bool OverflowVisible)? StandardMarkerPaint(List<(string? Name, Dictionary<string, string> Attrs)> ancestors, List<Dictionary<string, string>> elements)
    {
        var paint = InheritedPaint.ToDictionary(p => p.Name, p => p.Initial, StringComparer.Ordinal);
        var overflowVisible = false;
        var empty = false;
        var opacity = "1";
        var display = "inline";
        var all = ancestors.Concat(elements.Select(attrs => ((string?)null, attrs))).ToList();
        for (var index = 0; index < all.Count; index++)
        {
            var (name, attrs) = all[index];
            var outsideMarker = index < ancestors.Count;
            var properties = MarkerPresentation(attrs, outsideMarker);
            if (properties is null) return null;
            // `properties.visibility &&`: an empty value is falsy and skips the check.
            if (properties.GetValueOrDefault("visibility") is { Length: > 0 } visibility && !VisibilityValues.Contains(visibility)) return null;
            if (properties.GetValueOrDefault("display") != "inherit") display = properties.GetValueOrDefault("display") ?? "inline";
            if (properties.GetValueOrDefault("opacity") != "inherit") opacity = properties.GetValueOrDefault("opacity") ?? "1";
            // Chromium cannot resolve markers inside a <defs> explicitly hidden by display.
            if (outsideMarker && name == "defs" && display == "none") return null;
            if (index == ancestors.Count) overflowVisible = properties.GetValueOrDefault("overflow") == "visible";
            // A referenced marker ignores its own display. Its children use display normally.
            if (!outsideMarker && !empty) empty = IsZeroOpacity(opacity) || (index > ancestors.Count && display == "none");
            foreach (var (paintName, initial) in InheritedPaint)
            {
                var value = properties.GetValueOrDefault(paintName);
                if (paintName == "color" && value == "currentcolor") continue;
                if (!string.IsNullOrEmpty(value) && value != "inherit" && value != "unset") paint[paintName] = value == "initial" ? initial : value;
            }
        }

        var fill = MarkerPaintColor(paint["fill"], paint["color"]);
        var stroke = MarkerPaintColor(paint["stroke"], paint["color"]);
        if (fill == "unsupported" || stroke == "unsupported") return null;
        var strokeWidth = SvgTags.ParseSvgLength(paint["stroke-width"], 1);
        // An unresolved width may still paint a stroke.
        var hasStroke = stroke == "opaque" && !IsZeroOpacity(paint["stroke-opacity"]) && !(strokeWidth <= 0);
        var hasFill = fill == "opaque" && !IsZeroOpacity(paint["fill-opacity"]);
        if (empty || paint["visibility"] is "hidden" or "collapse" || (!hasFill && !hasStroke)) return (true, false);
        // A stroke can extend beyond the polygon or leave its interior unpainted.
        if (hasStroke) return null;
        return (false, overflowVisible);
    }

    // The elements of a standard marker body: its <g> wrappers, then the polygon. One token cursor is shared by the
    // element reader and the descriptive-element skipper, as upstream's single matchAll iterator is.
    static (List<Dictionary<string, string>> Elements, IReadOnlyList<Pt> Hull)? StandardPolygonElements(string contents)
    {
        var token = SvgTags.SvgTagToken.Match(contents);
        var started = false;
        bool Next()
        {
            if (started) token = token.NextMatch();
            started = true;
            return token.Success;
        }
        var previousEnd = 0;
        static string? NameOf(Match m) => m.Groups[2].Success ? m.Groups[2].Value.ToLowerInvariant() : null;
        static bool Closing(Match m) => m.Groups[1].Value.Length > 0;

        bool SkipDescriptiveElement(string name)
        {
            var depth = 1;
            while (Next())
            {
                if (NameOf(token) != name) continue;
                if (Closing(token))
                {
                    depth -= 1;
                    if (depth == 0)
                    {
                        previousEnd = token.Index + token.Length;
                        return true;
                    }
                }
                else if (!SvgTags.IsSelfClosingTag(token.Value))
                {
                    depth += 1;
                }
            }
            return false;
        }

        (string Tag, bool Closing, string Name)? NextElement(bool insidePolygon = false)
        {
            while (Next())
            {
                var tag = token.Value;
                var name = NameOf(token);
                if (Js.Trim(contents[previousEnd..token.Index]).Length > 0) return null;
                previousEnd = token.Index + tag.Length;
                if (name is not null)
                {
                    if (Closing(token) || !DescriptiveElements.Contains(name)) return (tag, Closing(token), name);
                    if (!SvgTags.IsSelfClosingTag(tag) && !SkipDescriptiveElement(name)) return null;
                }
                else if (insidePolygon && tag.StartsWith("<![CDATA[", StringComparison.Ordinal)
                    && tag.Length - 3 > 9 && Js.Trim(tag[9..^3]).Length > 0)   // tag.slice(9, -3)
                {
                    return null;
                }
            }
            return null;
        }

        var elements = new List<Dictionary<string, string>>();
        var element = NextElement();
        while (element is { Name: "g", Closing: false } group)
        {
            if (SvgTags.IsSelfClosingTag(group.Tag)) return null;
            elements.Add(SvgTags.ParseHtmlSvgAttrs(group.Tag));
            element = NextElement();
        }
        if (element is not { Name: "polygon", Closing: false } polygonElement) return null;
        var polygon = SvgTags.ParseHtmlSvgAttrs(polygonElement.Tag);
        if (StandardPolygonHull(polygon.GetValueOrDefault("points")) is not { } hull) return null;
        if (!SvgTags.IsSelfClosingTag(polygonElement.Tag))
        {
            if (NextElement(true) is not { Closing: true, Name: "polygon" }) return null;
        }
        for (var remainingGroups = elements.Count; remainingGroups > 0; remainingGroups -= 1)
        {
            if (NextElement() is not { Closing: true, Name: "g" }) return null;
        }
        elements.Add(polygon);
        return NextElement() is { Closing: true, Name: "marker" } ? (elements, hull) : null;
    }

    // Clip against one side of the viewport in viewBox coordinates, preserving vertex order.
    static List<double[]> ClipArrowhead(List<double[]> points, int axis, double edge, double direction)
    {
        var clipped = new List<double[]>();
        for (var index = 0; index < points.Count; index += 1)
        {
            var start = points[index];
            var end = points[(index + 1) % points.Count];
            var from = direction * (start[axis] - edge);
            var to = direction * (end[axis] - edge);
            if ((from < 0 && to > 0) || (from > 0 && to < 0))
            {
                var ratio = from / (from - to);
                double[] intersection = [start[0] + ratio * (end[0] - start[0]), start[1] + ratio * (end[1] - start[1])];
                intersection[axis] = edge;
                clipped.Add(intersection);
            }
            if (to >= 0) clipped.Add(end);
        }
        return clipped;
    }

    static List<double[]> AsArrays(IReadOnlyList<Pt> points) => [.. points.Select(p => new[] { p.X, p.Y })];
    static List<Pt> AsPoints(List<double[]> points) => [.. points.Select(p => new Pt(p[0], p[1]))];

    static (double ScaleX, double ScaleY, List<Pt>? Points)? MarkerViewBoxGeometry(string preserveAspectRatio, double markerWidth, double markerHeight, bool overflowVisible,
        IReadOnlyList<Pt> hull)
    {
        var tokens = JsWhitespaceRun.Split(Js.Trim(SvgTags.DecodeNumericReferences(preserveAspectRatio))).ToList();
        if (tokens[0] == "defer") tokens.RemoveAt(0);
        var align = tokens.Count > 0 ? tokens[0] : null;
        var mode = tokens.Count > 1 ? tokens[1] : "meet";
        if (tokens.Count > 2 || (mode != "meet" && mode != "slice")) return null;
        var scaleX = markerWidth / 10;
        var scaleY = markerHeight / 7;
        if (align == "none") return (scaleX, scaleY, null);
        var alignment = align is null ? Match.Empty : SvgAlignment.Match(align);
        if (!alignment.Success) return null;

        var scale = mode == "meet" ? Math.Min(scaleX, scaleY) : Math.Max(scaleX, scaleY);
        if (mode == "meet" || scaleX == scaleY || overflowVisible) return (scale, scale, null);

        // Slice overflows along one axis. Alignment moves the viewport relative to
        // the polygon and ref point, which keep the same position relative to each other.
        var axis = scaleX < scaleY ? 0 : 1;
        var viewportSize = (axis == 0 ? markerWidth : markerHeight) / scale;
        var viewBoxSize = axis == 0 ? 10 : 7;
        var start = (viewBoxSize - viewportSize) * AlignmentFraction(alignment.Groups[axis + 1].Value);
        var points = ClipArrowhead(ClipArrowhead(AsArrays(hull), axis, start, 1), axis, start + viewportSize, -1);
        return points.Count >= 3 ? (scale, scale, AsPoints(points)) : null;
    }

    static (double ScaleX, double ScaleY, List<Pt>? Points)? MarkerViewportGeometry(double markerWidth, double markerHeight, bool overflowVisible, IReadOnlyList<Pt> hull)
    {
        if (overflowVisible || (markerWidth >= 10 && markerHeight >= 7)) return (1, 1, null);
        // The standard shapes start at or after zero on both axes. Only the far edges can clip it.
        var points = ClipArrowhead(ClipArrowhead(AsArrays(hull), 0, markerWidth, -1), 1, markerHeight, -1);
        return points.Count >= 3 ? (1, 1, AsPoints(points)) : null;
    }

    static double MarkerReference(string value, Dictionary<string, double> keywords, double percentageBasis) =>
        keywords.TryGetValue(Js.Trim(SvgTags.DecodeNumericReferences(value)), out var keyword) ? keyword : SvgTags.ParseSvgLength(value, percentageBasis);

    static ArrowheadDefinition? MarkerDefinition(Dictionary<string, string> attrs, string contents, double[] viewport, SvgTagContext? parent)
    {
        var hasViewBox = attrs.TryGetValue("viewbox", out var viewBox);
        var markerUnits = SvgTags.DecodeNumericReferences(attrs.GetValueOrDefault("markerunits") ?? "strokeWidth");
        if (markerUnits != "strokeWidth" && markerUnits != "userSpaceOnUse") return null;
        if (hasViewBox && !MatchesSvgNumbers(viewBox, [0, 0, 10, 7])) return null;
        var (viewportWidth, viewportHeight) = (viewport[0], viewport[1]);
        var markerWidth = SvgTags.ParseSvgLength(attrs.GetValueOrDefault("markerwidth") ?? "3", viewportWidth);
        var markerHeight = SvgTags.ParseSvgLength(attrs.GetValueOrDefault("markerheight") ?? "3", viewportHeight);
        if (!(markerWidth > 0 && markerHeight > 0)) return null;
        if (StandardPolygonElements(contents) is not var (elements, hull)) return null;
        var ancestors = new List<(string? Name, Dictionary<string, string> Attrs)>();
        for (var ancestor = parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            ancestors.Add((ancestor.Name, SvgTags.ParseHtmlSvgAttrs(ancestor.Tag)));
        }
        ancestors.Reverse();
        if (StandardMarkerPaint(ancestors, [attrs, .. elements]) is not { } paint) return null;
        if (paint.Empty) return new(double.NaN, double.NaN, double.NaN, double.NaN, null, null, Empty: true);
        var geometry = hasViewBox
            ? MarkerViewBoxGeometry(attrs.GetValueOrDefault("preserveaspectratio") ?? "xMidYMid meet", markerWidth, markerHeight, paint.OverflowVisible, hull)
            : MarkerViewportGeometry(markerWidth, markerHeight, paint.OverflowVisible, hull);
        if (geometry is not { } shape) return null;

        // SVG 2 uses the marker viewBox when present. Without one, Chromium uses the enclosing SVG viewport.
        var (refWidth, refHeight) = hasViewBox ? (10, 7) : (viewport[0], viewport[1]);
        var refX = MarkerReference(attrs.GetValueOrDefault("refx") ?? "0", RefXKeywords, refWidth);
        var refY = MarkerReference(attrs.GetValueOrDefault("refy") ?? "0", RefYKeywords, refHeight);
        var angle = MarkerAngle(attrs.GetValueOrDefault("orient") ?? "0");
        if (!double.IsFinite(refX) || !double.IsFinite(refY) || (angle is { } a && !double.IsFinite(a))) return null;
        return new(shape.ScaleX, shape.ScaleY, refX, refY, markerUnits, angle, shape.Points, Hull: ReferenceEquals(hull, ArrowheadPoints) ? null : hull);
    }

    // Every `arrowhead…` marker by id; the first definition of an id wins. A null value is an invalid definition, kept
    // distinct from a missing id (JsMap.Has).
    public static JsMap<string, ArrowheadDefinition?> ArrowheadMarkerDefinitions(string svg)
    {
        var markers = new JsMap<string, ArrowheadDefinition?>();
        foreach (var (token, viewport, parent) in SvgTags.SvgTagsWithViewports(svg))
        {
            var tag = token.Value;
            if (token.Groups[1].Value.Length > 0 || !token.Groups[2].Success || token.Groups[2].Value.ToLowerInvariant() != "marker") continue;
            var attrs = SvgTags.ParseHtmlSvgAttrs(tag);
            // ARROWHEAD_ID.test(undefined) tests the text "undefined", which the pattern rejects.
            if (!attrs.TryGetValue("id", out var id) || !ArrowheadId.IsMatch(id) || markers.Has(id)) continue;
            // Keep invalid definitions distinct from missing marker IDs.
            markers.Set(id, SvgTags.IsSelfClosingTag(tag) ? null : MarkerDefinition(attrs, svg[(token.Index + tag.Length)..], viewport, parent));
        }
        return markers;
    }

    // The renderers' bounded and change markers use the standard reference point
    // and an even scale in user-space units.
    public static JsMap<string, double> FixedArrowheadScales(string svg)
    {
        var scales = new JsMap<string, double>();
        foreach (var (id, marker) in ArrowheadMarkerDefinitions(svg).Entries)
        {
            if (marker is { MarkerUnits: "userSpaceOnUse", RefX: 9, RefY: 3.5, Angle: null, Points: null }
                && Math.Abs(marker.ScaleY - marker.ScaleX) * 7 < 0.0001)
            {
                scales.Set(id, marker.ScaleX);
            }
        }
        return scales;
    }

    public static IEnumerable<string> LabelArrowheadMaskPairs(IEnumerable<LabelRect> labels, IReadOnlyList<(ArrowheadMarker? Marker, int RelationIndex)> arrowheads)
    {
        foreach (var label in labels)
        {
            foreach (var (marker, relationIndex) in arrowheads)
            {
                if (MaskCoversArrowhead(label, marker)) yield return $"{(label.RelationIndex is { } index ? Js.Num(index) : "undefined")}/{Js.Num(relationIndex)}";
            }
        }
    }
}
