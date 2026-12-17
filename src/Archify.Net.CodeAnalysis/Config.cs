using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// lib/analysis.mjs loadConfig / mergeConfig / readJsonInput.
public static class Config
{
    public static JsonObject Defaults() => DiagramLoader.ParseNode(Schemas.Resource("config/defaults.json"))!.AsObject();

    // `explicit` is the option value as given (messages quote it); `cwd` resolves it.
    public static JsonObject Load(string? explicitPath, string cwd)
    {
        var defaults = Defaults();
        if (string.IsNullOrEmpty(explicitPath)) return defaults;
        var file = Path.GetFullPath(explicitPath, cwd);
        if (!File.Exists(file) && !Directory.Exists(file)) throw Ca.Fail("cli/config-missing", $"Config file not found: {explicitPath}",
            new JsonObject { ["option"] = "--config" }, new JsonObject { ["path"] = explicitPath }, "pass an existing JSON file");
        JsonNode? custom;
        try { custom = DiagramLoader.ParseNode(ReadUtf8(file)); }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            throw Ca.Fail("cli/config-invalid", $"{explicitPath} is not valid JSON.", new JsonObject { ["option"] = "--config" },
                new JsonObject { ["path"] = explicitPath, ["reason"] = error.Message }, "fix the JSON syntax");
        }
        if (custom is not JsonObject customObject) throw Ca.Fail("cli/config-invalid", $"{explicitPath} must contain a JSON object.",
            new JsonObject { ["option"] = "--config" }, new JsonObject { ["path"] = explicitPath }, "wrap the settings in { … }");
        return Merge(defaults, customObject)!.AsObject();
    }

    // Objects merge key by key at every depth; arrays, scalars and null replace.
    public static JsonNode? Merge(JsonNode? @base, JsonNode? @override)
    {
        if (@base is not JsonObject b || @override is not JsonObject o) return @override?.DeepClone();
        var output = b.DeepClone().AsObject();
        foreach (var (key, value) in o)
            output[key] = value is JsonObject && output[key] is JsonObject ? Merge(output[key], value) : value?.DeepClone();
        return output;
    }

    // fs.readFileSync(file, 'utf8'): invalid bytes become U+FFFD, a BOM stays a character.
    public static string ReadUtf8(string file)
    {
        using var reader = new StreamReader(file, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        return reader.ReadToEnd();
    }

    // lib/analysis.mjs readJsonInput: `file` is already resolved.
    public static JsonNode? ReadJsonInput(string? file, string what)
    {
        if (string.IsNullOrEmpty(file)) throw Ca.Fail("cli/input-missing", $"{what} requires an input file argument.", null, null, "pass the JSON file path");
        if (!File.Exists(file) && !Directory.Exists(file)) throw Ca.Fail("cli/input-invalid", $"Not a file: {file}", new JsonObject { ["file"] = file }, null, "pass an existing JSON file");
        try { return DiagramLoader.ParseNode(ReadUtf8(file)); }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            // ponytail: the reason is .NET's parser text, not V8's (masked by the replay tests, as DeliverCommandTests does).
            throw Ca.Fail("cli/input-not-json", $"{file} is not valid JSON.", new JsonObject { ["file"] = file },
                new JsonObject { ["reason"] = error.Message }, "regenerate the input");
        }
    }
}
