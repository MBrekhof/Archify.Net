using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// import/sarif.mjs. The report is valid against the official schema before any of it is read, so the casts below hold.
internal static partial class Sarif
{
    static readonly Lazy<string> SchemaId = new(() => SchemaValidator.Register(Schemas.Resource("import/vendor/sarif-schema-2.1.0.json")));

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.-]*:")] private static partial Regex HasScheme();
    [GeneratedRegex(@"^[A-Za-z]:[\\/]")] private static partial Regex DrivePath();
    [GeneratedRegex(@"^[a-fA-F0-9]{64}\z")] private static partial Regex Sha256Text();
    [GeneratedRegex(@"\{\{|\}\}|\{([0-9]+)\}")] private static partial Regex Placeholder();

    static void ValidateReport(JsonNode? report)
    {
        var errors = SchemaValidator.Errors(SchemaId.Value, report);
        if (errors.Count > 0) throw LintReports.Invalid("Input does not conform to the official SARIF 2.1.0 schema.", "/", new JsonObject
        {
            ["errors"] = R.Arr(errors.Take(20).Select(e => new JsonObject { ["path"] = e.InstancePath, ["message"] = e.Message })),
        });
    }

    public static List<ReportRun> Parse(JsonNode? report)
    {
        ValidateReport(report);
        return [.. report!["runs"]!.AsArray().Select((raw, index) => new RunReader(raw!.AsObject(), index).Read())];
    }

    static string? NonEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;
    static JsonNode? At(JsonNode? array, JsonNode? index) => array is JsonArray a && index!.D() is >= 0 and var i && i < a.Count ? a[(int)i] : null;
    static bool Offset(JsonNode? value) => value is not null && value.D() >= 0;

    static string? MessageText(JsonNode? message, JsonNode? rules = null, JsonNode? globals = null)
    {
        if (message is null) return null;
        var id = message.Str("id");
        JsonNode? Named(JsonNode? strings) => id is null ? null : strings?[id];
        var template = message.Str("text") ?? message.Str("markdown") ?? Named(rules).Str("text") ?? Named(rules).Str("markdown") ?? Named(globals).Str("text") ?? Named(globals).Str("markdown");
        if (template is null) return null;
        var arguments = message["arguments"] as JsonArray;
        return Placeholder().Replace(template, m => m.Value switch
        {
            "{{" => "{",
            "}}" => "}",
            _ => Js.ToNumber(m.Groups[1].Value) is var i && arguments is not null && i < arguments.Count ? arguments[(int)i]!.GetValue<string>() : m.Value,
        });
    }

    sealed class RunReader
    {
        readonly JsonObject raw;
        readonly int runIndex;
        readonly JsonObject driver;
        readonly List<JsonObject> components;
        readonly ReportRun run;
        readonly Dictionary<string, HashSet<string>> outcomes = new(StringComparer.Ordinal);

        public RunReader(JsonObject raw, int runIndex)
        {
            (this.raw, this.runIndex) = (raw, runIndex);
            driver = raw["tool"]!["driver"]!.AsObject();
            components = [driver, .. raw["tool"]!["extensions"].AsArrayOrEmpty().Select(e => e!.AsObject())];
            run = new ReportRun
            {
                Key = Js.Stringify(new JsonArray(NonEmpty(driver.Str("guid")) ?? driver.Str("name"), NonEmpty(raw["automationDetails"].Str("id")))),
                Tool = driver.Str("name")!, Version = NonEmpty(driver.Str("semanticVersion")) ?? NonEmpty(driver.Str("version")),
                Incomplete = raw["results"] is not JsonArray,
            };
        }

        void Partial(string code, string message) { run.Incomplete = true; run.Notice(code, message); }

        public ReportRun Read()
        {
            if (raw["results"] is not JsonArray) run.Notice("external/results-missing", "This SARIF run omitted results; it is not a positive empty scan.");
            if (raw["externalPropertyFileReferences"] is JsonObject { Count: > 0 })
                Partial("external/properties-not-loaded", "SARIF external property files are not loaded; this import may omit externally stored data.");
            foreach (var invocation in raw["invocations"].AsArrayOrEmpty())
            {
                if (invocation!["executionSuccessful"] is JsonValue ok && !ok.GetValue<bool>()) Partial("external/tool-failed", "The source tool reported executionSuccessful=false.");
                foreach (var notification in invocation["toolExecutionNotifications"].AsArrayOrEmpty().Concat(invocation["toolConfigurationNotifications"].AsArrayOrEmpty()))
                {
                    var message = notification!["message"];
                    run.Notice("external/tool-notification", NonEmpty(message.Str("text")) ?? NonEmpty(message.Str("markdown")) ?? NonEmpty(message.Str("id")) ?? "Source tool notification");
                    if (notification.Str("level") == "error") run.Incomplete = true;
                }
            }
            foreach (var artifact in raw["artifacts"].AsArrayOrEmpty())
            {
                if (NonEmpty(ArtifactUri(artifact!["location"])) is not { } file) continue;
                run.Files.Add(file);
                if (artifact["contents"].Str("text") is { } text) run.SourceTexts.Add((file, text));
                if ((NonEmpty(artifact["hashes"].Str("sha-256")) ?? artifact["hashes"].Str("sha256")) is { } hash && Sha256Text().IsMatch(hash)) run.SourceHashes.Add((file, hash.ToLowerInvariant()));
            }
            var index = 0;
            foreach (var result in raw["results"].AsArrayOrEmpty()) ReadResult(result!.AsObject(), $"/runs/{runIndex}/results/{index++}");
            run.RuleOutcomes = RuleOutcomes();
            return run;
        }

        void Report(string? ruleId, string outcome)
        {
            if (string.IsNullOrEmpty(ruleId)) return;
            if (!outcomes.TryGetValue(ruleId, out var seen)) outcomes[ruleId] = seen = [];
            seen.Add(outcome);
        }

        const int MaxReportedRules = 200;
        static readonly string[] OutcomeOrder = ["failed", "suppressed", "notApplicable", "passed"];

        // Per-rule outcomes the report states explicitly. A declared rule without any result is only counted as unreported: absence is
        // never read as a pass.
        JsonObject? RuleOutcomes()
        {
            var declared = components.SelectMany(c => c["rules"].AsArrayOrEmpty()).Select(r => NonEmpty(r.Str("id"))).OfType<string>().ToHashSet(StringComparer.Ordinal);
            if (declared.Count == 0 && outcomes.Count == 0) return null;
            var reported = outcomes.OrderBy(o => o.Key, StringComparer.Ordinal).Select(o => (RuleId: o.Key, Outcome: OutcomeOrder.First(o.Value.Contains))).ToList();
            // A hierarchical result id such as RULE/sub reports on the declared RULE.
            var covered = outcomes.Keys.SelectMany(id => id.Select((ch, i) => (ch, i)).Where(p => p.ch == '/').Select(p => id[..p.i]).Append(id)).ToHashSet(StringComparer.Ordinal);
            var output = new JsonObject
            {
                ["reported"] = R.Arr(reported.Take(MaxReportedRules).Select(r => new JsonObject { ["ruleId"] = r.RuleId, ["outcome"] = r.Outcome })),
                ["counts"] = new JsonObject(OutcomeOrder.Select(outcome => KeyValuePair.Create(outcome, (JsonNode?)reported.Count(r => r.Outcome == outcome)))),
                ["unreported"] = declared.Count(id => !covered.Contains(id)),
            };
            if (reported.Count > MaxReportedRules) output["truncated"] = reported.Count - MaxReportedRules;
            return output;
        }

        // The rule a non-finding result names. Unlike findings, these are not validated against the catalog: an unresolvable reference
        // only loses its rule.
        string? StatedRuleId(JsonObject result)
        {
            if ((NonEmpty(result.Str("ruleId")) ?? NonEmpty(result["rule"].Str("id"))) is { } stated) return stated;
            var component = FindComponent(result["rule"]?["toolComponent"]);
            return ((result["rule"]?["index"] ?? result["ruleIndex"]) is { } index ? NonEmpty(At(component?["rules"], index).Str("id")) : null)
                ?? (result["rule"].Str("guid") is { } guid ? NonEmpty((component?["rules"]).AsArrayOrEmpty().FirstOrDefault(r => r.Str("guid") == guid).Str("id")) : null);
        }

        string? ArtifactUri(JsonNode? location, HashSet<double>? seen = null)
        {
            if (location is null) return null;
            if (location.Str("uri") is not { } value)
            {
                if (!Offset(location["index"])) return null;
                seen ??= [];
                var index = location["index"]!.D();
                if (seen.Contains(index) || At(raw["artifacts"], location["index"])?["location"] is not { } target)
                {
                    Partial("external/artifact-unresolved", "A SARIF artifact index could not be resolved.");
                    return null;
                }
                seen.Add(index);
                return ArtifactUri(target, seen);
            }
            if (NonEmpty(location.Str("uriBaseId")) is { } baseId)
            {
                if (ResolveBase(baseId, []) is not { } @base)
                {
                    Partial("external/uri-base-unresolved", $"Could not resolve SARIF URI base {baseId}.");
                    return null;
                }
                if (FileUrl.Parse(value, @base) is not { } url)
                {
                    Partial("external/uri-base-unresolved", "SARIF URI base is not an absolute URI.");
                    return null;
                }
                value = url.Href;
            }
            // SARIF artifact paths are URI references, unlike native lint paths. file: URLs are decoded later by repoPath; relative
            // references need one decode here (so a literal percent in a native filename is untouched).
            if (HasScheme().IsMatch(value) && !DrivePath().IsMatch(value)) return value;
            if (value.Contains('?') || value.Contains('#'))
            {
                Partial("external/location-unresolved", "A relative artifact URI has unsupported query or fragment components.");
                return null;
            }
            if (Js.DecodeUriComponent(value) is not { } decoded)
            {
                Partial("external/location-unresolved", "An artifact URI could not be percent-decoded.");
                return null;
            }
            return decoded;
        }

        string? ResolveBase(string id, HashSet<string> seen)
        {
            if (!seen.Add(id) || raw["originalUriBaseIds"]?[id] is not { } @base || NonEmpty(@base.Str("uri")) is not { } uri) return null;
            if (NonEmpty(@base.Str("uriBaseId")) is not { } parentId) return uri;
            return NonEmpty(ResolveBase(parentId, seen)) is { } parent ? FileUrl.Parse(uri, parent)?.Href : null;
        }

        void ReadResult(JsonObject result, string pointer)
        {
            // These are not findings, but they state what the tool concluded about a rule; only that outcome is kept.
            if (result.Str("kind") is "pass" or "notApplicable") { Report(StatedRuleId(result), result.Str("kind") == "pass" ? "passed" : "notApplicable"); return; }
            if (result["suppressions"].AsArrayOrEmpty().Any(s => s.Str("status") is null or "accepted")) { run.Suppressed++; Report(StatedRuleId(result), "suppressed"); return; }
            var component = Component(result["rule"]?["toolComponent"], pointer);
            var (ruleId, rule) = Rule(result, component, pointer);
            Report(ruleId, "failed");
            var message = MessageText(result["message"], rule?["messageStrings"], component["globalMessageStrings"]);
            var messageId = result["message"].Str("id");
            if (message is null) Partial("external/message-unresolved", $"Message template {NonEmpty(messageId) ?? "(unknown)"} was not available.");

            List<JsonObject> locations = [.. ReadLocations(result["locations"], "primary"), .. ReadLocations(result["relatedLocations"], "related")];

            string? fingerprint = null;
            var partial = false;
            if (result["fingerprints"] is JsonObject { Count: > 0 } fingerprints)
            {
                var key = fingerprints.ContainsKey("primaryLocationLineHash") ? "primaryLocationLineHash" : R.Sorted(fingerprints.Select(f => f.Key))[^1];
                if (key.Length > 0) fingerprint = $"{key}:{fingerprints.Str(key)}";
            }
            else if (result["partialFingerprints"] is JsonObject { Count: > 0 } contributors)
            {
                // SARIF 3.27.17: no single partial value is promised unique, so every contributor stays, in a deterministic order.
                fingerprint = $"sarif-partial/v1:{Js.Stringify(R.Arr(R.Sorted(contributors.Select(f => f.Key)).Select(k => new JsonArray(k, contributors.Str(k)))))}";
                partial = true;
            }
            var ambiguous = NonEmpty(component.Str("guid")) is null && components.Count(c => NonEmpty(c.Str("guid")) is null && c.Str("name") == component.Str("name")) > 1;
            if (ambiguous)
            {
                run.Incomplete = true;
                if (!run.Notices.Any(n => n.Code == "external/tool-component-identity-ambiguous"))
                    run.Notice("external/tool-component-identity-ambiguous", "Same-named tool components without GUIDs can only be distinguished by their report indexes; a new report requires another review.");
            }
            var level = result.Str("level") ?? rule?["defaultConfiguration"].Str("level") ?? "warning";
            run.Records.Add(new()
            {
                RuleId = ruleId, Message = message switch { null => $"Source message template: {messageId ?? "undefined"}", "" => "(Empty source tool message)", _ => message },
                OriginalSeverity = level, Severity = LintReports.SourceSeverity(level)!, Locations = locations, HelpUri = NonEmpty(rule.Str("helpUri")),
                Fingerprint = fingerprint, FingerprintPartial = partial,
                Origin = Origin(result, component, ambiguous, message == "" ? result["message"] : null),
                Suggestions = [.. result["fixes"].AsArrayOrEmpty().Select(fix => NonEmpty(MessageText(fix!["description"], rule?["messageStrings"], component["globalMessageStrings"])) ?? "The source tool supplied an edit; verify applicability before applying it.")],
                Pointer = pointer,
            });
        }

        JsonObject? FindComponent(JsonNode? reference)
        {
            if (reference is null || reference["index"] is null && reference["guid"] is null) return driver;
            return reference["index"] is { } index ? At(raw["tool"]!["extensions"], index)?.AsObject() : components.Find(c => c.Str("guid") == reference.Str("guid"));
        }

        JsonObject Component(JsonNode? reference, string pointer) => FindComponent(reference)
            ?? throw LintReports.Invalid("SARIF tool component reference does not identify an available driver or extension.", $"{pointer}/rule");

        (string? id, JsonNode? rule) Rule(JsonObject result, JsonObject component, string pointer)
        {
            var rules = component["rules"].AsArrayOrEmpty().ToList();
            var ruleId = NonEmpty(result.Str("ruleId")) ?? NonEmpty(result["rule"].Str("id"));
            // SARIF 3.27.5: a ruleId may extend the descriptor's id ("CA5350/sha-1").
            bool Extends(JsonNode? rule) => ruleId!.StartsWith(rule.Str("id") + "/", StringComparison.Ordinal);
            var rule = ruleId is null ? null : rules.Find(r => r.Str("id") == ruleId) ?? rules.Where(Extends).OrderByDescending(r => r.Str("id")!.Length).FirstOrDefault();
            var guid = NonEmpty(result["rule"].Str("guid"));
            if (guid is not null)
            {
                rule = rules.Find(r => r.Str("guid") == guid);
                if (rule is null) Partial("external/rule-unresolved", "A SARIF rule GUID could not be resolved to an available descriptor.");
                else if (ruleId is not null && rule.Str("id") != ruleId && !Extends(rule)) throw LintReports.Invalid("SARIF rule GUID conflicts with the declared rule id.", $"{pointer}/rule");
            }
            if ((result["rule"]?["index"] ?? result["ruleIndex"]) is { } index && index.D() >= 0)
            {
                var indexed = At(component["rules"], index);
                if (indexed is null || ruleId is not null && indexed.Str("id") != ruleId && !Extends(indexed) || guid is not null && indexed.Str("guid") != guid)
                    throw LintReports.Invalid("SARIF ruleIndex does not identify the declared rule.", pointer);
                rule = indexed;
                ruleId ??= NonEmpty(rule.Str("id"));
            }
            return (ruleId ?? NonEmpty(rule.Str("id")), rule);
        }

        IEnumerable<JsonObject> ReadLocations(JsonNode? reported, string role)
        {
            foreach (var location in reported.AsArrayOrEmpty())
            {
                var physical = location!["physicalLocation"];
                if (NonEmpty(ArtifactUri(physical?["artifactLocation"])) is not { } file)
                {
                    Partial("external/location-unresolved", "A SARIF location has no supported local artifact path.");
                    // Logical-only and otherwise unsupported locations stay for audit; dropping a primary here would promote a related
                    // citation to it.
                    var kept = location.DeepClone().AsObject();
                    kept["role"] = role;
                    yield return kept;
                    continue;
                }
                var region = physical!["region"];
                var native = LintReports.LineLocation(file, region?["startLine"], region?["startColumn"], region?["endLine"], region?["endColumn"], raw.Str("columnKind") ?? "utf16CodeUnits");
                native["role"] = role;
                if (region?["startLine"] is null && (Offset(region?["charOffset"]) || physical["address"] is not null || Offset(region?["byteOffset"])))
                {
                    native["noSource"] = true;
                    Partial("external/location-unsupported", "Offset-only or binary SARIF regions have no inferred source line range.");
                }
                run.Files.Add(file);
                yield return native;
            }
        }

        JsonObject Origin(JsonObject result, JsonObject component, bool ambiguous, JsonNode? emptyMessage)
        {
            var tool = new JsonObject { ["name"] = component.Str("name") };
            if (NonEmpty(component.Str("guid")) is { } guid) tool["guid"] = guid;
            if ((NonEmpty(component.Str("semanticVersion")) ?? NonEmpty(component.Str("version"))) is { } version) tool["version"] = version;
            if (ambiguous)
            {
                tool["index"] = component == driver ? null : components.IndexOf(component) - 1;
                tool["identityAmbiguous"] = true;
            }
            var origin = new JsonObject { ["sarifRun"] = runIndex, ["toolComponent"] = tool };
            if (NonEmpty(result.Str("baselineState")) is { } state) origin["baselineState"] = state;
            if (NonEmpty(result["message"].Str("id")) is { } messageId) origin["messageId"] = messageId;
            if (NonEmpty(result["rule"].Str("guid")) is { } ruleGuid) origin["ruleGuid"] = ruleGuid;
            if (emptyMessage is not null) origin["sourceMessage"] = emptyMessage.DeepClone();
            return origin;
        }
    }
}
