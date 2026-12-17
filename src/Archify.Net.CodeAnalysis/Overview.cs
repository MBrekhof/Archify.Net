using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// overlay/overview.mjs: the project-level reading of one analysis, built from the top-level findings list (each finding once,
// with moduleIds and componentIds). Answers what was found, what to look at first and what was not checked, without a score.
// - groups: one entry per rule, worst severity first. - related: the same structure seen at another level (a file cycle nested
// in a larger one, or a cross-module file cycle inside a module cycle); related findings never take two priority slots.
// - priorities: at most MaxPriorities, by severity, then reach, then id; the best finding of each rule at the top severity first.
// - review: accepted findings are listed and counted but excluded from the verdict and the priorities.
// - coverage: what this run looked at and what it did not.
public static class Overview
{
    public const int MaxPriorities = 3;
    static int Rank(JsonNode? severity) => Js.String(severity) switch { "error" => 0, "warning" => 1, _ => 2 };

    // buildOverview({ findings, graph, facts, unmapped, ambiguousModules, run, diagram }). `layerCounts` is
    // evaluate/rules/architecture/boundary.mjs layerCounts(raw, files), passed in to keep this stage free of the rules port.
    public static JsonObject BuildOverview(JsonArray findings, JsonObject graph, JsonObject? facts, JsonArray unmapped, JsonArray ambiguousModules,
        JsonObject run, bool diagram, Func<JsonNode?, JsonArray, JsonObject> layerCounts)
    {
        var fs = findings.Select(f => f!.AsObject()).ToList();
        var modules = new Dictionary<string, JsonObject>();
        foreach (var m in graph["modules"].AsArrayOrEmpty()) modules[m!["id"]!.GetValue<string>()] = m.AsObject();
        var related = Relate(fs);
        var entries = fs.Select(f =>
        {
            var e = new JsonObject();
            Put(e, "id", f, "id");
            Put(e, "code", f, "code");
            if (f["external"].Truthy()) { Put(e, "sourceId", f["external"], "sourceId"); Put(e, "ruleId", f["external"], "ruleId"); }
            Put(e, "severity", f, "severity");
            e["componentIds"] = f["componentIds"].Truthy() ? f["componentIds"]!.DeepClone() : new JsonArray();
            e["moduleIds"] = f["moduleIds"].Truthy() ? f["moduleIds"]!.DeepClone() : new JsonArray();
            e["impact"] = ImpactOf(f, modules);
            var rel = related.TryGetValue(Id(f), out var set) ? set.ToList() : [];
            Js.Sort(rel, (a, b) => Ca.CompareText(a, b));
            e["relatedIds"] = Ca.Strings(rel);
            var review = f["review"];
            e["status"] = review?["status"].Truthy() == true ? review["status"]!.DeepClone() : "open";
            if (review?["since"].Truthy() == true) e["since"] = review["since"]!.DeepClone();
            return e;
        }).ToList();
        var ranked = entries.ToList();
        Js.Sort(ranked, CompareEntries);
        var priorities = new List<string>();
        var covered = new HashSet<string>();
        void Take(JsonObject e) { priorities.Add(Id(e)); covered.Add(Id(e)); foreach (var r in Ca.StringItems(e["relatedIds"])) covered.Add(r); }
        var rulesTaken = new HashSet<string>();
        var open = ranked.Where(e => Js.String(e["status"]) != "accepted").ToList();
        // PR priorities need a measured delta witness; a missing impact model never falls back to whole-head hotspots.
        var impacted = run["pullRequest"]?["impact"]?["findingIds"].AsArrayOrEmpty().Select(Js.String).ToHashSet() ?? [];
        var candidates = run["pullRequest"].Truthy() ? open.Where(e => impacted.Contains(Id(e))).ToList() : open;
        var topSeverity = candidates.Count > 0 ? Js.String(candidates[0]["severity"]) : null;
        foreach (var e in candidates)
        {
            if (priorities.Count >= MaxPriorities || Js.String(e["severity"]) != topSeverity) break;
            var code = Js.String(e["code"]);
            if (covered.Contains(Id(e)) || rulesTaken.Contains(code)) continue;
            rulesTaken.Add(code);
            Take(e);
        }
        foreach (var e in candidates)
        {
            if (priorities.Count >= MaxPriorities) break;
            if (!covered.Contains(Id(e))) Take(e);
        }
        // Severity counts and the verdict cover open findings only.
        int error = 0, warning = 0, info = 0;
        foreach (var e in open)
            switch (Js.String(e["severity"])) { case "error": error++; break; case "warning": warning++; break; case "info": info++; break; } // ponytail: schema-valid severities only
        var accepted = entries.Count - open.Count;
        var findingsArray = new JsonArray([.. ranked]);
        var overview = new JsonObject
        {
            ["verdict"] = error + warning > 0 ? "attention" : info > 0 ? "signals-only" : "none-found",
            // acceptedErrors: errors in the baseline still read as unresolved. Without a diagram offDiagram is null.
            ["counts"] = new JsonObject
            {
                ["findings"] = fs.Count, ["error"] = error, ["warning"] = warning, ["info"] = info, ["accepted"] = accepted,
                ["acceptedErrors"] = entries.Count(e => Js.String(e["status"]) == "accepted" && Js.String(e["severity"]) == "error"),
                ["offDiagram"] = diagram ? entries.Count(e => e["componentIds"]!.AsArray().Count == 0) : null,
            },
            ["review"] = ReviewOf(run["review"]),
            ["groups"] = GroupsOf(ranked),
            ["priorities"] = Ca.Strings(priorities),
            ["investigation"] = InvestigationOf(fs, entries, priorities),
            ["findings"] = findingsArray,
            ["coverage"] = CoverageOf(graph, facts, unmapped, ambiguousModules, run, layerCounts),
        };
        overview["investigation"]!["architecture"] = ArchitectureBrief(graph, fs, ranked, priorities);
        return overview;
    }

    // `investigation.leads`: the priorities with message and location attached, so an agent needs no join.
    static JsonObject InvestigationOf(List<JsonObject> findings, List<JsonObject> entries, List<string> priorities)
    {
        var byId = new Dictionary<string, JsonObject>();
        foreach (var f in findings) byId[Id(f)] = f;
        var entryById = new Dictionary<string, JsonObject>();
        foreach (var e in entries) entryById[Id(e)] = e;
        return new JsonObject
        {
            ["leads"] = new JsonArray([.. priorities.Select(id =>
            {
                var f = byId.GetValueOrDefault(id);
                var e = entryById.GetValueOrDefault(id);
                return (JsonNode)new JsonObject
                {
                    ["id"] = id,
                    ["code"] = (f?["code"] ?? e?["code"])?.DeepClone(),
                    ["severity"] = (f?["severity"] ?? e?["severity"])?.DeepClone(),
                    ["message"] = f?["message"]?.DeepClone(),
                    ["where"] = f is null ? null : FindingWhere(f),
                    ["symbol"] = (f?["subject"]?["function"] ?? f?["subject"]?["symbol"])?.DeepClone(),
                    ["impact"] = e?["impact"]?.DeepClone(),
                };
            })]),
        };
    }

    // The most useful single location for a finding, as path:line when known.
    public static string? FindingWhere(JsonObject? f)
    {
        var s = f?["subject"].Truthy() == true ? f!["subject"] : new JsonObject();
        var code = f?["code"];
        if (Js.String(code) == "redundancy/duplicate-block" && s!["locations"] is JsonArray locations)
            return string.Join(" <-> ", locations.Select(l => $"{Js.String(l?["file"])}:{Js.String(l?["line"])}"));
        if (s!["file"].Truthy()) return s["line"].Truthy() ? $"{Js.String(s["file"])}:{Js.String(s["line"])}" : Js.String(s["file"]);
        var first = f?["evidence"]?["imports"] is JsonArray imports && imports.Count > 0 ? imports[0] : null;
        if (first.Truthy()) return $"{Js.String(first!["file"])}:{Js.String(first["line"])}";
        if (s["files"] is JsonArray files && files.Count > 0) return Js.String(files[0]);
        if (s["module"].Truthy()) return $"module {Js.String(s["module"])}";
        if (s["modules"] is JsonArray modules) return $"modules {string.Join(", ", modules.Select(m => m is null ? "" : Js.String(m)))}";
        return code is null ? null : Js.String(code);
    }

    static JsonObject? ReviewOf(JsonNode? review)
    {
        if (!review.Truthy() || (!review!["baseline"].Truthy() && !review["comparison"].Truthy())) return null;
        JsonObject? baseline = null, comparison = null;
        if (review["baseline"] is JsonObject b)
        {
            baseline = [];
            Put(baseline, "entries", b, "entries");
            baseline["accepted"] = b["accepted"]!.AsArray().Count;
            Put(baseline, "changed", b, "changed");
            Put(baseline, "stale", b, "stale");
        }
        if (review["comparison"] is JsonObject c)
        {
            // `fixed` is a deprecated alias of `notDetected`: a finding that is gone is not proven fixed (lib/review.mjs).
            var notDetected = c["notDetected"].Truthy() ? "notDetected" : "fixed";
            comparison = new JsonObject { ["comparable"] = c["comparable"]?.DeepClone(), ["reasons"] = c["reasons"].Truthy() ? c["reasons"]!.DeepClone() : new JsonArray() };
            Put(comparison, "new", c, "new");
            Put(comparison, "notDetected", c, notDetected);
            Put(comparison, "fixed", c, notDetected);
            Put(comparison, "evidenceChanged", c, "evidenceChanged");
            Put(comparison, "unchanged", c, "unchanged");
        }
        return new JsonObject { ["baseline"] = baseline, ["comparison"] = comparison };
    }

    static Dictionary<string, HashSet<string>> Relate(List<JsonObject> findings)
    {
        var output = new Dictionary<string, HashSet<string>>();
        void Link(JsonObject a, JsonObject b)
        {
            (output.TryGetValue(Id(a), out var sa) ? sa : output[Id(a)] = []).Add(Id(b));
            (output.TryGetValue(Id(b), out var sb) ? sb : output[Id(b)] = []).Add(Id(a));
        }
        var fileCycles = findings.Where(f => Js.String(f["code"]) == "coupling/import-cycle" && f["subject"]?["files"] is JsonArray).ToList();
        var moduleCycles = findings.Where(f => Js.String(f["code"]) == "coupling/cycle" && f["subject"]?["modules"] is JsonArray).ToList();
        foreach (var a in fileCycles)
            foreach (var b in fileCycles)
            {
                var af = Ca.StringItems(a["subject"]!["files"]).ToList();
                var bf = Ca.StringItems(b["subject"]!["files"]).ToList();
                if (!ReferenceEquals(a, b) && af.Count < bf.Count && IsSubset(af, bf)) Link(a, b);
            }
        foreach (var fc in fileCycles)
        {
            var mods = Ca.StringItems(fc["moduleIds"]).ToList();
            if (mods.Count < 2) continue; // a cycle inside one module does not make a module cycle
            foreach (var mc in moduleCycles) if (IsSubset(mods, Ca.StringItems(mc["subject"]!["modules"]))) Link(fc, mc);
        }
        return output;
    }

    static JsonObject ImpactOf(JsonObject f, Dictionary<string, JsonObject> modules)
    {
        var moduleIds = Ca.StringItems(f["moduleIds"]).ToList();
        double ModuleSum(string key) => moduleIds.Sum(id => modules.TryGetValue(id, out var m) && m[key].Truthy() ? m[key]!.D() : 0);
        var fanIn = ModuleSum("fanIn");
        var files = f["subject"]?["files"] is JsonArray subjectFiles ? subjectFiles.Count : ModuleSum("files");
        // Size of a measured finding (cyclomatic complexity); 0 for structural ones.
        var complexity = f["evidence"]?["complexity"];
        var size = Ca.IsInteger(complexity) ? complexity!.D() : 0;
        return new JsonObject { ["modules"] = moduleIds.Count, ["size"] = size, ["fanIn"] = fanIn, ["files"] = files };
    }

    static double CompareEntries(JsonObject a, JsonObject b)
    {
        double Impact(JsonObject e, string key) => e["impact"]![key]!.D();
        var r = Rank(a["severity"]) - Rank(b["severity"]);
        if (r != 0) return r;
        foreach (var key in new[] { "modules", "size", "fanIn", "files" })
        {
            var d = Impact(b, key) - Impact(a, key);
            if (d != 0) return d;
        }
        return Ca.CompareText(Id(a), Id(b));
    }

    static JsonArray GroupsOf(List<JsonObject> ranked)
    {
        var groups = new JsMap<string, (string severity, List<string> ids)>();
        foreach (var e in ranked)
        {
            var code = Js.String(e["code"]);
            var severity = Js.String(e["severity"]);
            if (!groups.Has(code)) groups.Set(code, (severity, []));
            var g = groups.Get(code);
            g.ids.Add(Id(e));
            if (Rank(severity) < Rank(g.severity)) groups.Set(code, (severity, g.ids));
        }
        var list = groups.Entries.ToList();
        Js.Sort(list, (a, b) => Rank(a.Value.severity) - Rank(b.Value.severity) is var r && r != 0 ? r
            : b.Value.ids.Count - a.Value.ids.Count is var c && c != 0 ? c : Ca.CompareText(a.Key, b.Key));
        return new JsonArray([.. list.Select(g => (JsonNode)new JsonObject
        {
            ["code"] = g.Key, ["severity"] = g.Value.severity, ["count"] = g.Value.ids.Count, ["ids"] = Ca.Strings(g.Value.ids),
        })]);
    }

    static JsonObject CoverageOf(JsonObject graph, JsonObject? facts, JsonArray unmapped, JsonArray ambiguousModules, JsonObject run,
        Func<JsonNode?, JsonArray, JsonObject> layerCounts)
    {
        var excludedRoles = Ca.StringItems(graph["excluded"]?["roles"]).ToHashSet();
        var parseErrors = facts?["parse_errors"].AsArrayOrEmpty().Select(e => Js.String(e!["path"])).ToList() ?? [];
        Js.Sort(parseErrors, (a, b) => Ca.CompareText(a, b));
        var failedPaths = parseErrors.ToHashSet();
        // Some extractors retain failed files for recovered facts and source navigation.
        var analyzedPaths = facts is null ? null : Ca.Strings(facts["files"]!.AsArray()
            .Where(file => !(file!["role"] is { } role && excludedRoles.Contains(Js.String(role))) && !failedPaths.Contains(Js.String(file["path"])))
            .Select(file => Js.String(file!["path"])));
        var rules = Ca.StringItems(run["rules"]).ToList();
        var suppressed = Ca.StringItems(run["suppressed"]).ToList();
        var sortedRoles = excludedRoles.ToList();
        Js.Sort(sortedRoles, (a, b) => Ca.CompareText(a, b));
        var files = new JsonObject
        {
            ["analyzed"] = analyzedPaths?.Count,
            ["excludedByRole"] = graph["excluded"]?["files"]?.DeepClone() ?? 0,
            ["excludedRoles"] = Ca.Strings(sortedRoles),
            // Files matching these patterns are never enumerated, so they are named, not counted.
            ["excludePatterns"] = run["exclude"].Truthy() ? run["exclude"]!.DeepClone() : new JsonArray(),
            ["parseErrors"] = Ca.Strings(parseErrors),
        };
        if (Js.String(facts?["repository"]?["language"]) is "c" or "cpp")
        {
            var scope = facts!["languageScope"];
            files["notCompiled"] = (scope?["excludedFiles"] as JsonArray)?.Count ?? 0;
            files["translationUnits"] = (scope?["build"]?["units"] as JsonArray)?.Count ?? 0;
        }
        var coverage = new JsonObject
        {
            ["language"] = graph["repository"]?["language"]?.DeepClone(),
            ["adapter"] = graph["repository"]?["adapter"]?.DeepClone(),
            ["files"] = files,
            ["otherLanguages"] = run["otherLanguages"].Truthy() ? run["otherLanguages"]!.DeepClone() : new JsonArray(),
            ["unresolved"] = graph["unresolved"].Truthy() ? graph["unresolved"]!.DeepClone() : null,
            ["rules"] = new JsonObject
            {
                ["run"] = Ca.Strings(rules.Where(r => !suppressed.Contains(r))),
                ["suppressed"] = Ca.Strings(suppressed.Where(rules.Contains)),
            },
            ["unmappedModules"] = new JsonArray([.. unmapped.Select(m => m!["id"]?.DeepClone())]),
        };
        if (ambiguousModules.Count > 0) coverage["ambiguousModules"] = ambiguousModules.DeepClone();
        // Declared layers and how many analyzed files each matched; null when no boundaries are configured.
        coverage["boundaries"] = run["boundaries"].Truthy() && analyzedPaths is not null ? layerCounts(run["boundaries"], analyzedPaths) : null;
        // Files the duplicate detector analyzed out of those selected for it; null when it did not run.
        coverage["duplicates"] = DuplicateCoverage(run["duplicates"]);
        if (run["external"] is JsonArray { Count: > 0 } external) coverage["external"] = external.DeepClone();
        return coverage;
    }

    static JsonObject? DuplicateCoverage(JsonNode? analysis)
    {
        var c = analysis?["coverage"];
        if (!c.Truthy()) return null;
        int Length(string key) => c![key] is JsonArray a ? a.Count : 0; // ponytail: `(c.x || []).length` on arrays only
        var selected = Length("selected");
        var analyzed = Length("analyzed");
        return new JsonObject
        {
            ["analyzed"] = analyzed, ["selected"] = selected, ["omitted"] = Length("omitted"),
            ["complete"] = c!["complete"] is JsonValue v && v.TryGetValue<bool>(out var complete) && complete && selected > 0 && analyzed == selected,
        };
    }

    static bool IsSubset(IEnumerable<string> small, IEnumerable<string> big)
    {
        var set = big.ToHashSet();
        return small.All(set.Contains);
    }

    // lib/architecture-brief.mjs: bounded static orientation shared by the headless receipt and reading view.
    const int MaxHotspots = 5, MaxStrongestEdges = 5, MaxStructuralSignals = 5;

    static JsonObject ArchitectureBrief(JsonObject graph, List<JsonObject> findings, List<JsonObject> overviewFindings, List<string> priorities)
    {
        static double N(JsonNode? n) => n!.D();
        // ponytail: Math.Log2 equals V8's fdlibm log2 bit for bit for 1 + fanIn < 1375; above it may differ by 1 ulp
        // (seen at 1375, 2287, ...), which only shows if it moves a 3-decimal rounding boundary. Port ieee754::log2 if it ever does.
        static double ReadingWeight(JsonObject m) => N(m["loc"]) * (1 + Math.Log2(1 + N(m["fanIn"])));
        var modules = graph["modules"].AsArrayOrEmpty().Select(m => m!.AsObject()).ToList();
        var connected = modules.Where(m => N(m["fanIn"]) + N(m["fanOut"]) > 0).ToList();
        Js.Sort(connected, (a, b) => ReadingWeight(b) - ReadingWeight(a) is var w && w != 0 ? w
            : N(b["fanIn"]) - N(a["fanIn"]) is var i && i != 0 ? i
            : N(b["fanOut"]) - N(a["fanOut"]) is var o && o != 0 ? o : Ca.CompareText(Id(a), Id(b)));
        var hotspots = new JsonArray([.. connected.Take(MaxHotspots).Select(m =>
        {
            var h = new JsonObject();
            Put(h, "id", m, "id");
            h["path"] = m["path"].Truthy() ? m["path"]!.DeepClone() : null;
            foreach (var key in new[] { "files", "loc", "fanIn", "fanOut", "instability", "entry" }) Put(h, key, m, key);
            h["readingWeight"] = Js.Round(ReadingWeight(m) * 1000) / 1000;
            return (JsonNode)h;
        })]);
        var edges = graph["edges"].AsArrayOrEmpty().Select(e => e!.AsObject()).ToList();
        Js.Sort(edges, (a, b) => N(b["weight"]) - N(a["weight"]) is var w && w != 0 ? w
            : Ca.CompareText(Js.String(a["from"]), Js.String(b["from"])) is var f && f != 0 ? f : Ca.CompareText(Js.String(a["to"]), Js.String(b["to"])));
        var strongestEdges = new JsonArray([.. edges.Take(MaxStrongestEdges).Select(e =>
        {
            var s = new JsonObject();
            foreach (var key in new[] { "from", "to", "weight" }) Put(s, key, e, key);
            s["sample"] = Sample(e);
            return (JsonNode)s;
        })]);
        var byId = new Dictionary<string, JsonObject>();
        foreach (var f in findings) byId[Id(f)] = f;
        var entryById = new Dictionary<string, JsonObject>();
        foreach (var e in overviewFindings) entryById[Id(e)] = e;
        var covered = new HashSet<string>();
        foreach (var id in priorities)
        {
            covered.Add(id);
            if (entryById.TryGetValue(id, out var entry)) foreach (var r in Ca.StringItems(entry["relatedIds"])) covered.Add(r);
        }
        var candidates = overviewFindings.Where(e =>
        {
            if (Js.String(e["status"]) == "accepted" || covered.Contains(Id(e))) return false;
            var d = byId.GetValueOrDefault(Id(e));
            return d is not null && !d["external"].Truthy() && Js.String(d["dimension"]) is "coupling" or "architecture";
        }).ToList();
        var picked = new List<JsonObject>();
        var rulesTaken = new HashSet<string>();
        void Take(JsonObject e) { picked.Add(e); covered.Add(Id(e)); foreach (var r in Ca.StringItems(e["relatedIds"])) covered.Add(r); }
        foreach (var e in candidates)
        {
            if (picked.Count >= MaxStructuralSignals) break;
            var code = Js.String(e["code"]);
            if (covered.Contains(Id(e)) || rulesTaken.Contains(code)) continue;
            rulesTaken.Add(code);
            Take(e);
        }
        foreach (var e in candidates)
        {
            if (picked.Count >= MaxStructuralSignals) break;
            if (!covered.Contains(Id(e))) Take(e);
        }
        return new JsonObject
        {
            ["modules"] = modules.Count,
            ["edges"] = edges.Count,
            ["hotspots"] = hotspots,
            ["hotspotRanking"] = "Connected modules ordered by loc * (1 + log2(1 + fanIn)), then fanIn, fanOut and id. A bounded reading order, not inferred business importance, defect severity or refactoring advice.",
            ["strongestEdges"] = strongestEdges,
            ["structuralSignals"] = new JsonArray([.. picked.Select(e =>
            {
                var d = byId[Id(e)];
                var s = new JsonObject { ["id"] = e["id"]?.DeepClone() };
                foreach (var key in new[] { "code", "severity", "message" }) Put(s, key, d, key);
                s["where"] = FindingWhere(d);
                s["impact"] = e["impact"]?.DeepClone();
                return (JsonNode)s;
            })]),
        };
    }

    // `e.evidence?.[0] ? `${file}:${line}` : null` (architecture-brief.mjs:31, bin/check.mjs:180)
    internal static string? Sample(JsonObject edge) =>
        edge["evidence"] is JsonArray { Count: > 0 } ev && ev[0].Truthy() ? $"{Js.String(ev[0]!["file"])}:{Js.String(ev[0]!["line"])}" : null;

    internal static string Id(JsonObject o) => Js.String(o["id"]);

    // `{ key: from.fromKey }`: a JS undefined value leaves the key out.
    internal static void Put(JsonObject to, string key, JsonNode? from, string fromKey)
    {
        if (from is JsonObject o && o.TryGetPropertyValue(fromKey, out var v)) to[key] = v?.DeepClone();
    }
}
