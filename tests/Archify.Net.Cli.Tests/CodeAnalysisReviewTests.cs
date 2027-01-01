using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-040: lib/review.mjs and the baseline/previous loaders against every captured review.json and baseline.json, with each step's
// inputs rebuilt from its case (case files, earlier steps' writes and {set} steps) and fed through the port's own loaders.
public sealed class CodeAnalysisReviewTests : IDisposable
{
    const string DefaultReason = "Accepted as existing when the baseline was written; review before relying on it.";   // check.mjs:116
    readonly string work = Directory.CreateTempSubdirectory("archify-ca-review-").FullName;

    public void Dispose() => Directory.Delete(work, recursive: true);

    string Write(string name, string text)
    {
        var path = Path.Combine(work, name.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    static JsonObject Parse(string text) => DiagramLoader.ParseNode(text)!.AsObject();

    // A run step with the work-dir files (outside repo/) as they were just before it ran.
    static (CaStep Step, Dictionary<string, string> State) Find(string name)
    {
        var (caseName, index) = (name[..name.IndexOf('#')], int.Parse(name[(name.IndexOf('#') + 1)..]));
        var doc = CodeAnalysisGoldens.Case(caseName);
        var runs = CodeAnalysisGoldens.Steps(caseName).ToDictionary(s => s.Index);
        var state = doc["files"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
        var i = 0;
        foreach (var node in doc["steps"]!.AsArray())
        {
            i++;
            if (node!["set"] is JsonObject set) { Set(state, set); continue; }
            if (!runs.TryGetValue(i, out var step)) continue;   // {edit} steps change repo/ only
            if (i == index) return (step, state);
            foreach (var (path, text) in step.Written) state[path] = text!.GetValue<string>();
        }
        throw new InvalidOperationException($"no run step {name}");
    }

    // The capture tool's setPointer: JSON pointer set on the parsed file, `-` appends to an array, re-serialised with stableJson.
    static void Set(Dictionary<string, string> state, JsonObject set)
    {
        var file = set["file"]!.GetValue<string>();
        var doc = Parse(state[file]);
        var keys = set["path"]!.GetValue<string>().Split('/').Skip(1).ToList();
        var last = keys[^1];
        JsonNode parent = doc;
        foreach (var key in keys[..^1]) parent = parent is JsonArray a ? a[int.Parse(key)]! : parent[key]!;
        var value = set["value"]!.DeepClone();
        if (parent is JsonArray array) { if (last == "-") array.Add(value); else array[int.Parse(last)] = value; }
        else parent[last] = value;
        state[file] = Ca.StableJson(doc);
    }

    // Findings for a step that did not write them: those of another captured step with the same facts and config. With
    // `ignoreFallback`, a config that only ignores rules is derived from the default-config findings by dropping those rules' diagnostics.
    // ponytail: only `diagnostics` is right in a derived document (analysis.configDigest/ruleVersions are not), so only baseline steps use it.
    static readonly Lazy<Dictionary<string, string>> Bank = new(() =>
    {
        var bank = new Dictionary<string, string>();
        foreach (var step in CodeAnalysisGoldens.StepsWriting("findings"))
        {
            var key = BankKey(step);
            var text = step.Golden("findings")!;
            if (bank.TryGetValue(key, out var seen) && seen != text) throw new InvalidOperationException($"{step}: findings differ for the same facts and config");
            bank[key] = text;
        }
        return bank;
    });
    static string? ConfigText(CaStep step) => step.Option("--config") is { } c ? step.CaseFiles[c]!.GetValue<string>() : null;
    static string BankKey(CaStep step) => $"{step.FactsId}|{ConfigText(step)}";

    static JsonObject? BankFindings(CaStep step, bool ignoreFallback)
    {
        if (step.FactsId is null) return null;
        if (Bank.Value.TryGetValue(BankKey(step), out var exact)) return Parse(exact);
        if (!ignoreFallback || ConfigText(step) is not { } config || !Bank.Value.TryGetValue($"{step.FactsId}|", out var defaults)) return null;
        if (Parse(config) is not { Count: 1 } cfg || cfg["ignore"] is not JsonArray ignore) return null;
        var codes = ignore.Select(i => i!.GetValue<string>()).ToHashSet();
        var doc = Parse(defaults);
        var diagnostics = doc["diagnostics"]!.AsArray();
        foreach (var d in diagnostics.Where(d => codes.Contains(d!["code"]!.GetValue<string>())).ToList()) diagnostics.Remove(d);
        return doc;
    }

    JsonObject ReviewFor(CaStep step, Dictionary<string, string> state, JsonObject findings)
    {
        var baseline = step.Option("--baseline") is { } b && state.TryGetValue(b, out var bt) ? Review.LoadBaseline(Write(b, bt)) : null;
        var outPrevious = step.Option("--out") is { } o && state.TryGetValue($"{o}/findings.json", out var pt) ? pt : null;
        var previous = step.Option("--compare") is { } c ? Review.LoadPrevious(Write(c, state[c]), strict: true)
            : outPrevious is null ? null : Review.LoadPrevious(Write("previous/findings.json", outPrevious));
        return Review.ReviewAnalysis(findings, step.Facts(), baseline, previous);
    }

    public static TheoryData<string> ReviewSteps() => [.. CodeAnalysisGoldens.StepsWriting("review").Select(s => s.ToString())];

    [Theory, MemberData(nameof(ReviewSteps))]
    public void Review_matches_golden(string name)
    {
        var (step, state) = Find(name);
        var findings = Parse(step.Golden("findings") ?? state[$"{step.Option("--out")}/findings.json"]);
        Assert.Equal(step.Golden("review"), Ca.StableJson(ReviewFor(step, state, findings)));
    }

    public static TheoryData<string> BaselineSteps() => [.. CodeAnalysisGoldens.CaseNames().SelectMany(CodeAnalysisGoldens.Steps)
        .Where(s => s.Written.Any(p => p.Key.EndsWith("baseline.json", StringComparison.Ordinal))).Select(s => s.ToString())];

    // check.mjs:73-120: --revoke, --accept and --update-baseline, published through saveBaseline.
    [Theory, MemberData(nameof(BaselineSteps))]
    public void Baseline_matches_golden(string name)
    {
        var (step, state) = Find(name);
        var file = step.Option("--baseline")!;
        var path = state.TryGetValue(file, out var existingText) ? Write(file, existingText) : Path.Combine(work, file);
        JsonObject doc;
        if (step.Option("--revoke") is { } revoke) doc = Review.RevokeFinding(revoke, Review.LoadBaseline(path));
        else
        {
            var diagnostics = (BankFindings(step, ignoreFallback: true) ?? throw new InvalidOperationException($"{name}: no findings captured for its facts"))["diagnostics"]!.AsArray();
            var existing = File.Exists(path) ? Review.LoadBaseline(path) : null;
            var reason = step.Option("--reason");
            doc = step.Option("--accept") is { } id
                ? Review.AcceptFinding(diagnostics.First(d => d!["id"]!.GetValue<string>() == id), existing, reason)
                : Review.BaselineFrom(diagnostics, existing, string.IsNullOrEmpty(reason) ? DefaultReason : reason);
        }
        Review.SaveBaseline(path, doc);
        Assert.Equal(step.Written[file]!.GetValue<string>(), File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.next-*"));   // no temp file left behind
    }

    // --json receipts carry reviewSummary, the comparison reasons and the stale baseline entries (check.mjs:188-190): this reaches the
    // baseline review (accepted/stale), which no captured review.json holds.
    public static TheoryData<string> ReceiptSteps() => [.. CodeAnalysisGoldens.CaseNames().SelectMany(CodeAnalysisGoldens.Steps)
        .Where(s => s.Args.Contains("--json") && s.Exit != 2 && Parse(s.Stdout)["review"] is not null
            && (s.Golden("findings") is not null || BankFindings(s, ignoreFallback: false) is not null))
        .Select(s => s.ToString())];

    [Theory, MemberData(nameof(ReceiptSteps))]
    public void Receipt_review_fields_match(string name)
    {
        var (step, state) = Find(name);
        var receipt = Parse(step.Stdout);
        var review = ReviewFor(step, state, step.Golden("findings") is { } golden ? Parse(golden) : BankFindings(step, ignoreFallback: false)!);
        Assert.Equal(Js.Stringify(receipt["review"]), Js.Stringify(Review.ReviewSummary(review)));
        Assert.Equal(Js.Stringify(receipt["comparisonReasons"]), Js.Stringify(review["comparison"]?["reasons"] ?? new JsonArray()));
        Assert.Equal(Js.Stringify(receipt["staleBaseline"]), Js.Stringify(review["baseline"]?["stale"] ?? new JsonArray()));
    }

    // PORT-068, lib/review.mjs compiledOutputsChanged: only the paths that both runs consulted count.
    [Theory]
    [InlineData("dist/a.js", true, "src/a.ts", false)]
    [InlineData("dist/b.js", false, null, false)]
    [InlineData("dist/a.js", false, "src/a.ts", true)]
    [InlineData("dist/a.js", true, "src/b.ts", true)]
    [InlineData("dist/a.js", true, null, true)]
    public void A_shared_compiled_output_that_changed_makes_runs_incomparable(string path, bool present, string? source, bool changed)
    {
        static JsonObject Context(string path, bool present, string? source)
        {
            var output = new JsonObject { ["path"] = path, ["present"] = present };
            if (source is not null) output["source"] = source;
            return new() { ["language"] = "ts", ["tsCompiledOutputs"] = new JsonArray(output) };
        }
        var reasons = Review.Comparability(Context("dist/a.js", true, "src/a.ts"), Context(path, present, source))["reasons"]!.AsArray();
        Assert.Equal(changed, reasons.Any(r => r.Str("code") == "typescript-compiled-outputs-changed"));
    }

    // PORT-068: a category mapping leaves the capture identity of a task alone; the ownership mode does not.
    [Fact]
    public void A_category_mapping_does_not_change_the_capture_digest()
    {
        var digests = CodeAnalysisGoldens.Steps("external/sarif-categories").Select(s => s.Golden("findings")).OfType<string>()
            .Select(text => Verification.TaskAnalysisDigest(Parse(text).AsObject())).ToList();
        Assert.Equal(4, digests.Count);
        Assert.Equal(digests[0], digests[1]);
        Assert.NotEqual(digests[1], digests[2]);
        Assert.Equal(digests[0], digests[3]);
    }

    // review/comparison-source-mismatch: the previous findings' root was set to "elsewhere", so --new-only refuses the comparison.
    [Fact]
    public void Repository_scope_change_is_detected()
    {
        var (step, state) = Find("review/comparison-source-mismatch#3");
        var previous = Parse(state["first/findings.json"]);
        var current = BankFindings(step, ignoreFallback: false)!;
        Assert.True(Review.RepositoryScopeChanged(previous["repository"], current["repository"]));
        Assert.False(Review.RepositoryScopeChanged(current["repository"], current["repository"]));
        Assert.False(Review.RepositoryScopeChanged(new JsonObject { ["url"] = "SSH://github.com/a/b.git" }, new JsonObject { ["url"] = "git@github.com:A/B" }));
    }
}
