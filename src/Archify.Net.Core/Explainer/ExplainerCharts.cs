using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// archify 3.5.0 explainer/charts.mjs: compileExplainerChart (Compile, PORT-008 Task 5) and chartFromData (FromData).
internal static class ExplainerCharts
{
    // charts.mjs:11 (`treeView` since v3.3.5, archify#1070; the port keyed it so from the start, UPSTREAM-003).
    static readonly Dictionary<string, string> Native = new(StringComparer.Ordinal)
    {
        ["flowchart"] = "workflow or architecture", ["sequence"] = "sequence", ["class"] = "class", ["er"] = "erd", ["state"] = "lifecycle",
        ["timeline"] = "timeline", ["mindmap"] = "tree", ["treeView"] = "tree",
    };
    const string Supported = "pie, xychart-beta (bar and line), quadrantChart, sankey-beta, radar-beta or venn-beta";
    const string Example = "pie title Share\n  \"A\" : 60\n  \"B\" : 40";

    // charts.mjs:38-52. detectType runs outside the try, so a front-matter PeleException propagates (review B1).
    public static ChartResult Compile(string text)
    {
        var type = Pele.DetectType(text);
        // Waterfall measures spans in us, ms or s, so it cannot hold a project schedule.
        if (type == "gantt")
        {
            return new(null, null, null, null, "Mermaid gantt has no native equivalent with duration bars yet. Draw its dated milestones with the native timeline shorthand, using calendar dates (YYYY-MM-DD), which Archify validates and lets readers explore.",
                null, "@timeline id=...");
        }
        if (type is not null && Native.TryGetValue(type, out var native))
        {
            return new(null, null, null, null, $"Mermaid {type} is drawn with the native {native} shorthand, which Archify validates and lets readers explore.",
                null, $"@{native.Split(' ')[0]} id=...");
        }
        try
        {
            var result = Render(text, type);
            var chart = new ChartSvg(UprightHanTitles(result.Svg), result.Width, result.Height);
            if (type == "xychart") chart = CategoryLabels(chart, text);
            // The labels above rewrite the SVG, so the series index goes on the SVG readers see.
            return new(ExplainerChartLabels.AnnotateSeries(chart.Svg), chart.Width, chart.Height, result.Type, null, null, null);
        }
        catch (PeleException error)
        {
            return new(null, null, null, null, error.Code == "unsupported-diagram" ? $"A chart fence supports {Supported}." : error.Message.Split('\n')[0],
                error.Line ?? 0, Example);
        }
    }

    // The category names of an xychart: all of them shown, and clear of the values. The model is parsed from the text alone, without the
    // render options; only a header that names no direction needs a second render to find it.
    static ChartSvg CategoryLabels(ChartSvg chart, string text)
    {
        var model = Pele.ParseXyChart(text);
        if (!model.XAxis.Band || model.XAxis.Categories.Count == 0) return chart;
        var categories = model.XAxis.Categories;
        if (ExplainerChartLabels.Horizontal(chart.Svg, model, text) is not { } horizontal) return chart;
        if (!horizontal) return ExplainerChartLabels.FitCategoryLabels(chart.Svg, categories) ?? chart;
        if (!ExplainerChartLabels.HorizontalCategoriesFit(chart.Svg, categories)) chart = ExplainerChartLabels.HorizontalRoom(text, chart.Svg, categories) ?? chart;
        return ExplainerChartLabels.SeparateNegativeBarLabels(chart.Svg) ?? chart;
    }

    // pieInput (charts.mjs:15-22) runs on the raw text, so the multiline anchors also stand at \r, U+2028 and U+2029, and \s
    // is JS's (review M6); \b and \d are ASCII. It keeps every line break, so Pele's own map still counts the fence's lines.
    const string Ws = Js.WsClass;
    static readonly Regex RePie = new($@"\A{Ws}*pie(?![A-Za-z0-9_])");
    static readonly Regex ReShowData = new($@"\A({Ws}*pie)({Ws}+)showData(?![A-Za-z0-9_])");
    static readonly Regex ReSlice = new($@"(?<=\A|[\n\r  ])({Ws}*)""((?:[^""\\]|\\[^\n\r  ])*)""{Ws}*:{Ws}*(-?[0-9]+(?:\.[0-9]+)?){Ws}*(?=[\n\r  ]|\z)");

    // charts.mjs:42-43, the render call (a PeleException propagates). `type` is detectType's answer for `text`.
    internal static PeleRenderResult Render(string text) => Render(text, Pele.DetectType(text));
    internal static PeleRenderResult Render(string text, double width, double height) => Render(text, Pele.DetectType(text), width, height);
    static PeleRenderResult Render(string text, string? type, double width = 480, double height = 260)
    {
        var config = new JsonObject
        {
            ["xyChart"] = new JsonObject { ["width"] = width, ["height"] = height, ["showDataLabel"] = true },
            ["quadrantChart"] = new JsonObject { ["chartWidth"] = 400, ["chartHeight"] = 400 },
        };
        var options = new PeleOptions(8, 13, false, false, config);
        return type == "pie" ? Pele.Render(PieLegend(Pele.ParsePie(PieInput(text))), options) : Pele.Render(text, options);
    }

    static string Breaks(string text) => string.Concat(text.Where(c => c is '\r' or '\n'));

    internal static string PieInput(string text)
    {
        if (!RePie.IsMatch(text)) return text;
        text = ReShowData.Replace(text, match => match.Groups[1].Value + " showData" + Breaks(match.Groups[2].Value), 1);
        return ReSlice.Replace(text, match =>
        {
            var (indent, label, value) = (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
            return $"{indent}\"{label}\" : {value}{Breaks(match.Value[(indent.Length + label.Length + 2)..])}";
        });
    }

    // pieLegend (charts.mjs:26-35): "Label · value (share%)" on the parsed sections, and Pele's own "[value]" off.
    // ponytail: upstream rebuilds a Map, so two decorated labels that collide would merge; that takes a label spelling another
    // label's legend text, so the sections stay a list.
    internal static PieParsed PieLegend(PieParsed parsed)
    {
        var model = parsed.Model;
        double total = 0;
        foreach (var (_, value) in model.Sections) total += value;
        if (!(total > 0)) return parsed;
        return parsed with
        {
            Model = model with
            {
                ShowData = false,
                Sections = [.. model.Sections.Select(section =>
                {
                    var share = Js.Num(Js.Round(section.Value / total * 100));
                    return ($"{section.Label} · {Js.Num(section.Value)}{(Js.HasHan(section.Label) ? $"（{share}%）" : $" ({share}%)")}", section.Value);
                })],
            },
        };
    }

    // charts.mjs:30: a rotated CJK axis title lies on its side; vertical writing keeps the characters upright. The pattern's
    // `[^<]*\p{Script=Han}[^<]*` is the whole `[^<]*` run holding a Han code point, so the run is matched and then tested.
    static readonly Regex ReRotated = new(@"<g transform=""translate\(([0-9.-]+),([0-9.-]+)\) rotate\(-90\)""><text x=""0"" y=""[0-9.-]+"" text-anchor=""middle"">([^<]*)</text></g>");

    internal static string UprightHanTitles(string svg) => ReRotated.Replace(svg, match => Js.HasHan(match.Groups[3].Value)
        ? $"<text x=\"{match.Groups[1].Value}\" y=\"{match.Groups[2].Value}\" text-anchor=\"middle\" writing-mode=\"vertical-rl\">{match.Groups[3].Value}</text>"
        : match.Value);

    static readonly UTF8Encoding StrictUtf8 = new(false, true);
    // ponytail: JSON.parse nests without limit; the C# parse and Js.String recurse at about 1 KB of stack per level, so a
    // data file nested deeper than this reports "not valid JSON" (deviation, PORT-008 Task 11). 256 levels stay under a
    // quarter of a 1 MB stack. An iterative parser lifts it, if a real data file ever nests that deep.
    const int JsonDepth = 256;

    // `row[column]` is a plain property get: a key no row owns reads through Object.prototype. String() of each (Node 24).
    static readonly Dictionary<string, string> Inherited = new(StringComparer.Ordinal)
    {
        ["constructor"] = "function Object() { [native code] }", ["__proto__"] = "[object Object]",
        ["__defineGetter__"] = "function __defineGetter__() { [native code] }", ["__defineSetter__"] = "function __defineSetter__() { [native code] }",
        ["__lookupGetter__"] = "function __lookupGetter__() { [native code] }", ["__lookupSetter__"] = "function __lookupSetter__() { [native code] }",
        ["hasOwnProperty"] = "function hasOwnProperty() { [native code] }", ["isPrototypeOf"] = "function isPrototypeOf() { [native code] }",
        ["propertyIsEnumerable"] = "function propertyIsEnumerable() { [native code] }", ["toString"] = "function toString() { [native code] }",
        ["valueOf"] = "function valueOf() { [native code] }", ["toLocaleString"] = "function toLocaleString() { [native code] }",
    };

    // charts.mjs:185-259. Rows are JsonObjects: insertion order, `row[key] = v` keeps a duplicate key at its first position
    // (Object.fromEntries and JSON.parse alike), and an absent key is JS undefined. `quality` is the caller's `{ quality }`.
    public static ChartData FromData(byte[] bytes, string filePath, ChartDataSpec spec, string? quality = null)
    {
        var (kind, x, y, unit, orientation, kinds) = spec;
        string text;
        try { text = StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return new(null, null, null, true); }   // TextDecoder fatal: the caller's message (PORT-009)
        for (var i = 0; i < 2 && text.StartsWith('\ufeff'); i++) text = text[1..];   // TextDecoder drops one BOM, the regex a second
        List<JsonObject> rows;
        var isJson = IsJsonPath(filePath);
        if (isJson)
        {
            JsonNode? parsed;
            try { parsed = DiagramLoader.ParseNode(text, JsonDepth); }
            catch (JsonException) { return Fail("The data file is not valid JSON."); }
            if (parsed is not JsonArray array || !array.All(row => row is JsonObject)) return Fail("JSON chart data must be an array of objects.");
            rows = [.. array.Cast<JsonObject>()];
        }
        else
        {
            var (records, error) = CsvRecords(text);
            if (error is not null) return Fail(error);
            if (records.Count < 2) return Fail("CSV chart data needs a header row and at least one data row.");
            var header = records[0].Fields.Select(Js.Trim).ToList();
            var duplicate = y.Prepend(x).FirstOrDefault(column => header.Count(name => name == column) > 1);
            if (duplicate is not null) return Fail($"CSV header repeats selected column {Js.Quote(duplicate)}. Give the selected columns distinct names.");
            var uneven = records.Skip(1).FirstOrDefault(record => record.Fields.Count != header.Count);
            if (uneven is not null)
                return Fail($"CSV line {uneven.Line} has {uneven.Fields.Count} fields; the header has {header.Count}. Supply one field per column, quoting commas and line breaks inside a field.");
            rows = [.. records.Skip(1).Select(record =>
            {
                var row = new JsonObject();
                for (var i = 0; i < header.Count; i++) row[header[i]] = record.Fields[i];
                return row;
            })];
        }
        var columns = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows) foreach (var key in Keys(row)) if (seen.Add(key)) columns.Add(key);
        var missing = y.Prepend(x).FirstOrDefault(column => !seen.Contains(column));
        if (!string.IsNullOrEmpty(missing)) return Fail($"The data file has no column \"{missing}\". Columns: {string.Join(", ", columns)}.");   // `if (missing)`: "" is falsy
        var cap = kind == "pie" ? 12 : 60;
        if (rows.Count > cap) return Fail($"A {kind} chart takes at most {cap} rows; this file has {rows.Count}.");
        var showcase = quality == "showcase";
        var numberTokens = isJson && showcase ? JsonRowNumberTokens(text) : null;
        foreach (var column in y)
        {
            var values = Numbers(rows, column);
            if (showcase)
            {
                var ambiguous = rows.FindIndex(row => Ambiguous(row, column));
                if (ambiguous >= 0)
                {
                    return Fail($"Column \"{column}\" in data row {ambiguous + 1} needs a single numeric value with unambiguous decimal and grouping separators.",
                        "Confirm the recorded number in the source and write it as a decimal scalar.");
                }
                for (var i = 0; i < rows.Count; i++)
                {
                    var lexeme = rows[i].TryGetPropertyValue(column, out var cell) && cell is JsonValue value && value.GetValueKind() == JsonValueKind.String
                        ? value.GetValue<string>() : numberTokens?[i].GetValueOrDefault(column);
                    if (lexeme is not null && LosesPlotPrecision(lexeme, values[i]))
                    {
                        return Fail($"Column \"{column}\" in data row {i + 1} loses numeric precision when converted for plotting: {lexeme}.",
                            "Rescale the column into an exact unit (such as thousands, millions, or basis points) and name that unit in the chart.");
                    }
                }
            }
            var bad = Array.FindIndex(values, value => !double.IsFinite(value));
            if (bad < 0) continue;
            var (blank, str) = Cell(rows[bad], column);
            if (blank) return Fail($"Column \"{column}\" is empty in data row {bad + 1}. A blank is missing data, not zero: fill in the value, or leave the row out and say so in the caption.");
            return Fail($"Column \"{column}\" has a non-numeric value in data row {bad + 1}: {str}.");
        }
        var labels = new List<string>();
        for (var i = 0; i < rows.Count; i++)
        {
            var (label, error) = DataLabel(LabelValue(rows[i], x), $"Label column {Js.Quote(x)}, data row {i + 1}");
            if (error is not null) return Fail(error);
            labels.Add(label!);
        }
        if (kind == "pie" && showcase)
        {
            var firstRows = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < labels.Count; i++)
            {
                if (firstRows.TryGetValue(labels[i], out var firstRow))
                {
                    return Fail($"Data rows {firstRow} and {i + 1} have the same pie label after display normalization.",
                        "Confirm the intended categories, then distinguish their labels or supply one verified total for that category.");
                }
                firstRows[labels[i]] = i + 1;
            }
        }
        var plan = ChartSeriesPlan.Of(kind, y, orientation, kinds);
        if (!plan.Ok) return Fail(plan.Message!, plan.Example);
        if (kind == "pie")
        {
            var values = Numbers(rows, y.Count > 0 ? y[0] : "undefined");   // y[0] of an empty list is undefined
            return new("pie\n" + string.Join("\n", labels.Select((label, i) => $"  {label} : {Js.Num(values[i])}")), null, null, false);
        }
        var series = new List<string>();
        foreach (var column in y)
        {
            var (label, error) = DataLabel(column, $"Series column {Js.Quote(column)}");
            if (error is not null) return Fail(error);
            series.Add(label!);
        }
        string? axis = null;
        if (!string.IsNullOrEmpty(unit))   // `unit ? … : null`: "" is absent (review M8c)
        {
            var (label, error) = DataLabel(unit, "Chart unit");
            if (error is not null) return Fail(error);
            axis = label;
        }
        var lines = string.Join("\n", y.Select((column, i) => $"  {plan.Kinds[i]} {series[i]} [{string.Join(", ", Numbers(rows, column).Select(Js.Num))}]"));
        return new($"xychart-beta{(plan.Horizontal ? " horizontal" : "")}\n  x-axis [{string.Join(", ", labels)}]\n{(axis is null ? "" : $"  y-axis {axis}\n")}{lines}", null, null, false);
    }

    static ChartData Fail(string error, string? fix = null) => new(null, error, fix, false);
    // JSON.stringify(result, null, 2); a null member stands for undefined, which JSON.stringify omits.
    internal static string Json(JsonObject result)
    {
        foreach (var key in result.Where(property => property.Value is null).Select(property => property.Key).ToList()) result.Remove(key);
        return Js.Stringify(result, 2);
    }

    // /\.json$/iu: under `iu` the simple case folding also maps U+017F LATIN SMALL LETTER LONG S to "s".
    static bool IsJsonPath(string path) => path.Length >= 5 && path[^5] == '.' && (path[^4] | 0x20) == 'j'
        && (path[^3] is 's' or 'S' or 'ſ') && (path[^2] | 0x20) == 'o' && (path[^1] | 0x20) == 'n';

    sealed record CsvRecord(List<string> Fields, int Line);
    enum CsvState { Plain, Quoted, Closed }

    // csvRecords (charts.mjs:55-112), per UTF-16 code unit: a quoted field may hold commas, `""` and line breaks (each one
    // `\n`); fields are kept as written, blanks included.
    static (List<CsvRecord> Records, string? Error) CsvRecords(string text)
    {
        var records = new List<CsvRecord>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var state = CsvState.Plain;
        int line = 1, startLine = 1, quoteLine = 1;
        var hasRecord = false;
        (List<CsvRecord>, string?) Error(string message) => (records, $"CSV line {line}, field {fields.Count + 1}: {message}");
        void EndField()
        {
            fields.Add(field.ToString());
            field.Clear();
            state = CsvState.Plain;
        }
        void EndRecord()
        {
            if (hasRecord || fields.Count > 0 || Js.Trim(field.ToString()) != "")
            {
                EndField();
                records.Add(new(fields, startLine));
            }
            fields = [];
            field.Clear();
            state = CsvState.Plain;
            hasRecord = false;
        }
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            var crlf = character == '\r' && index + 1 < text.Length && text[index + 1] == '\n';
            if (state == CsvState.Quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"') { field.Append('"'); index++; }
                    else state = CsvState.Closed;
                }
                else if (character is '\r' or '\n')
                {
                    field.Append('\n');
                    if (crlf) index++;
                    line++;
                }
                else field.Append(character);
                continue;
            }
            if (character == ',') { EndField(); hasRecord = true; continue; }
            if (character is '\r' or '\n')
            {
                EndRecord();
                if (crlf) index++;
                line++;
                startLine = line;
                continue;
            }
            if (state == CsvState.Closed)
            {
                if (Js.IsSpace(character)) continue;
                return Error("Unexpected text after a closing quote. End the field with a comma or newline; double a literal quote inside the quoted field.");
            }
            if (character == '"')
            {
                if (Js.Trim(field.ToString()) != "") return Error("A quote must start a quoted field. Quote the whole field and write each literal quote as \"\".");
                field.Clear();
                state = CsvState.Quoted;
                quoteLine = line;
                hasRecord = true;
            }
            else field.Append(character);
        }
        if (state == CsvState.Quoted) return Error($"The quoted field opened on line {quoteLine} is not closed. Add its closing quote; escape literal quotes as \"\".");
        EndRecord();
        return (records, null);
    }

    // `typeof row[x]` for dataLabel: the text of a string, finite number or boolean, else null (undefined, null, an object,
    // an array, an inherited function or object, a JSON number that overflows to Infinity).
    static string? LabelValue(JsonObject row, string key)
    {
        if (!row.TryGetPropertyValue(key, out var node) || node is not JsonValue value) return null;
        return value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number when double.IsFinite(value.D()) => Js.Num(value.D()),
            _ => null,
        };
    }

    // dataLabel (charts.mjs:116-135): the label as a quoted chart string. Pele's xychart has no string escapes, so the characters
    // that would end the string or read as an entity, comment, icon or markup are written as named entities.
    static (string? Text, string? Error) DataLabel(string? value, string subject)
    {
        if (value is null) return (null, $"{subject} must be text, a finite number or a boolean. Supply an explicit category label.");
        var text = value.Replace("\r\n", "\n").Replace('\r', '\n');
        if (HasUnpreservable(text))
        {
            return (null, $"{subject} contains a control character, Unicode line/paragraph separator or unpaired surrogate that the chart renderer cannot preserve. Use valid display text and LF line breaks.");
        }
        text = Js.Trim(string.Join("\n", text.Split('\n').Select(line => Js.Trim(ReLabelBlanks.Replace(line, " ")))));
        if (text == "") return (null, $"{subject} is empty. Supply a nonblank category label.");
        var quoted = new StringBuilder("\"");
        foreach (var c in text)
        {
            quoted.Append(c switch
            {
                '&' => "&amp;", '"' => "&quot;", '\\' => "&bsol;", '<' => "&lt;", '>' => "&gt;",
                '#' => "&num;", '%' => "&percnt;", ':' => "&colon;", '¶' => "&para;", _ => c.ToString(),
            });
        }
        return (quoted.Append('"').ToString(), null);
    }
    static readonly Regex ReLabelBlanks = new("[ \t]+");

    // /[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f-\u009f\u2028\u2029\ud800-\udfff]/u: under `u` the surrogate range
    // matches only an unpaired half.
    static bool HasUnpreservable(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c <= '\u0008' || c is '\u000b' or '\u000c' or '\u2028' or '\u2029' || c is >= '\u000e' and <= '\u001f' || c is >= '\u007f' and <= '\u009f') return true;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else if (char.IsSurrogate(c)) return true;
        }
        return false;
    }

    // jsonRowNumberTokens (charts.mjs:139-160): each row's numbers as written, by key (a later key wins, as in JSON.parse).
    // The text already parsed as JSON. `.` under `u` stops at line terminators.
    static readonly Regex ReJsonToken = new(@"""[^""\\]*(?:\\[^\n\r\u2028\u2029][^""\\]*)*""|-?[0-9]+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?|true|false|null|[\[\]{},:]");
    static List<Dictionary<string, string>> JsonRowNumberTokens(string text)
    {
        var rows = new List<Dictionary<string, string>>();
        var depth = 0;
        Dictionary<string, string>? numbers = null;
        string? key = null;
        foreach (Match match in ReJsonToken.Matches(text))
        {
            var token = match.Value;
            if (depth == 2 && key is not null)
            {
                if (token == ":") continue;
                if (token[0] == '-' || char.IsAsciiDigit(token[0])) numbers![key] = token;
                else numbers!.Remove(key);
                key = null;
            }
            else if (depth == 2 && token[0] == '"')
            {
                key = DiagramLoader.ParseNode(token)!.GetValue<string>();
            }
            if (depth == 1 && token == "{")
            {
                numbers = new(StringComparer.Ordinal);
                rows.Add(numbers);
            }
            if (token is "{" or "[") depth++;
            if (token is "}" or "]") depth--;
        }
        return rows;
    }

    // losesPlotPrecision (charts.mjs:162-181): whether the double drawn differs from the decimal written.
    static readonly Regex RePlotDecimal = new(@"\A([+-]?)([0-9]*)(?:\.([0-9]*))?(?:[eE]([+-]?[0-9]+))?\z");
    static bool LosesPlotPrecision(string rawLexeme, double parsedNumber)
    {
        if (!double.IsFinite(parsedNumber)) return false;
        var parts = RePlotDecimal.Match(Js.Trim(rawLexeme).Replace(",", ""));
        if (!parts.Success) return false;
        var (sign, intDigits, fraction) = (parts.Groups[1].Value, parts.Groups[2].Value, parts.Groups[3].Value);
        var exponent = parts.Groups[4].Success ? parts.Groups[4].Value : "0";
        var digits = (intDigits + fraction).TrimStart('0');
        if (digits == "") return false;
        if (parsedNumber == 0) return true;
        // Trailing zeros can cancel a negative exponent, including in an integer mantissa.
        var end = digits.Length;
        while (digits[end - 1] == '0') end--;
        var zeros = Js.ToNumber(exponent) - fraction.Length + (digits.Length - end);
        if (zeros < 0) return false;
        // A finite double cannot represent a nonzero decimal integer this large.
        if (zeros > 310) return true;
        var exact = BigInteger.Parse(digits[..end] + new string('0', (int)zeros), CultureInfo.InvariantCulture);
        return (sign == "-" ? -exact : exact) != new BigInteger(parsedNumber);
    }

    // The showcase separator check (charts.mjs:215-220): a value other than a blank or a number is ambiguous, unless it is a
    // string whose commas, if any, group thousands.
    static readonly Regex ReGrouped = new(@"\A[+-]?[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z");
    static bool Ambiguous(JsonObject row, string column)
    {
        if (Cell(row, column).Blank) return false;
        if (!row.TryGetPropertyValue(column, out var node) || node is not JsonValue value) return true;   // an inherited function or object, an object or array
        return value.GetValueKind() switch
        {
            JsonValueKind.Number => false,
            JsonValueKind.String => value.GetValue<string>() is var text && text.Contains(',') && !ReGrouped.IsMatch(Js.Trim(text)),
            _ => true,
        };
    }

    // Object.keys: array-index keys ("0".."4294967294", canonical) ascending first, then the rest in insertion order.
    static IEnumerable<string> Keys(JsonObject row)
    {
        var keys = row.Select(property => property.Key).ToList();
        return keys.Where(IsArrayIndex).OrderBy(key => ulong.Parse(key)).Concat(keys.Where(key => !IsArrayIndex(key)));
    }
    internal static bool IsArrayIndex(string key) => key.Length is > 0 and <= 10 && key.All(char.IsAsciiDigit) && (key == "0" || key[0] != '0')
        && ulong.Parse(key) < uint.MaxValue;

    // blank(row[column]) and String(row[column]): undefined and null are blank, otherwise String(v).trim() === ''.
    static (bool Blank, string Str) Cell(JsonObject row, string key)
    {
        if (!row.TryGetPropertyValue(key, out var value)) return Inherited.TryGetValue(key, out var inherited) ? (false, inherited) : (true, "undefined");
        if (value is null) return (true, "null");
        var str = Js.String(value);
        return (Js.Trim(str) == "", str);
    }
    // blank(v) ? NaN : Number(String(v).replace(/,/gu, ''))
    static double[] Numbers(List<JsonObject> rows, string column) =>
        [.. rows.Select(row => Cell(row, column) is (false, var str) ? Js.ToNumber(str.Replace(",", "")) : double.NaN)];
}

// compileExplainerChart's result: { svg, width, height, type } or { error, line?, example }.
internal sealed record ChartResult(string? Svg, double? Width, double? Height, string? Type, string? Error, int? Line, string? Example)
{
    public string ToJson() => ExplainerCharts.Json(new JsonObject
    {
        ["svg"] = Svg, ["width"] = Width, ["height"] = Height, ["type"] = Type, ["error"] = Error, ["line"] = Line, ["example"] = Example,
    });
}

// Orientation and Series are null when undefined. charts.mjs `unit ? dataLabel(unit, …) : null`: Unit is truthiness-tested, so "" behaves as absent (review M8c).
internal sealed record ChartDataSpec(string Kind, string X, IReadOnlyList<string> Y, string? Unit, string? Orientation = null, IReadOnlyList<string>? Series = null);

// chartFromData's result: { text }, { error } or (showcase checks) { error, fix }. NotUtf8 marks where TextDecoder
// `fatal: true` throws; the capture records that as { notUtf8: true }, and the caller's message for it is PORT-009's.
internal sealed record ChartData(string? Text, string? Error, string? Fix, bool NotUtf8)
{
    public string ToJson() => ExplainerCharts.Json(new JsonObject { ["text"] = Text, ["error"] = Error, ["fix"] = Fix, ["notUtf8"] = NotUtf8 ? true : null });
}

