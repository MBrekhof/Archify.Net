using System.Text.Json.Nodes;

namespace Archify.Net;

public enum Severity { Error, Warning }

// Mutable the way upstream's are (PORT-032 decision 5): the repair layer edits a normalised diagnostic before it is recorded
// and attached (`supportedFixes.unshift`, `subject.path = …`, `evidence.x = …`). Identity is ReferenceEquals, never record
// equality (`diagnostics.indexOf(primary)`).
public sealed record Diagnostic(string Code, Severity Severity, string Message, JsonObject Subject, JsonObject Evidence,
    List<string> SupportedFixes, IReadOnlyList<string>? Suppresses)
{
    public string? Path => Subject["path"]?.GetValue<string>();

    // Upstream's raw detail objects may lack `supportedFixes`; `diagnostic.supportedFixes ??= [...]` then assigns where an
    // explicit `[]` would stay empty. A raw diagnostic built where upstream omits the key sets this; Normalize clears it.
    internal bool FixesOmitted { get; set; }

    // `diagnostic.supportedFixes ??= fixes`.
    internal void DefaultFixes(params string[] fixes)
    {
        if (!FixesOmitted) return;
        FixesOmitted = false;
        SupportedFixes.Clear();
        SupportedFixes.AddRange(fixes);
    }

    // {code, severity, message, subject, evidence, supportedFixes, [suppresses]}: the order of normalizedDiagnostic
    // (diagnostics.mjs:16-30) and the CLI's diagnostic() (A:2399-2408); `suppresses` only when present.
    public JsonObject ToJson()
    {
        var json = new JsonObject
        {
            ["code"] = Code, ["severity"] = Severity == Severity.Error ? "error" : "warning", ["message"] = Message,
            ["subject"] = Subject.DeepClone(), ["evidence"] = Evidence.DeepClone(), ["supportedFixes"] = new JsonArray([.. SupportedFixes.Select(f => (JsonNode?)f)]),
        };
        if (Suppresses is not null) json["suppresses"] = new JsonArray([.. Suppresses.Select(c => (JsonNode?)c)]);
        return json;
    }

    // diagnostics.mjs:11-31 plainObject + normalizedDiagnostic. JsonObject has no `undefined`, so port authors omit a key JS
    // would leave undefined; explicit nulls (upstream's `x ?? null`) are kept. Subject/Evidence become fresh objects as
    // plainObject's do, which here also keeps one diagnostic recorded and thrown from sharing a JsonNode parent.
    internal static Diagnostic Normalize(Diagnostic diagnostic) => new(
        string.IsNullOrEmpty(diagnostic.Code) ? "internal/unclassified" : diagnostic.Code,
        diagnostic.Severity == Severity.Warning ? Severity.Warning : Severity.Error,
        Js.Trim(string.IsNullOrEmpty(diagnostic.Message) ? "Archify could not classify this failure." : diagnostic.Message),
        PlainObject(diagnostic.Subject),
        PlainObject(diagnostic.Evidence),
        UniqueTrimmed(diagnostic.SupportedFixes) ?? [],
        UniqueTrimmed(diagnostic.Suppresses));

    static JsonObject PlainObject(JsonObject? value) => value?.DeepClone().AsObject() ?? new JsonObject();

    // [...new Set(values.map((v) => String(v).trim()).filter(Boolean))]
    static List<string>? UniqueTrimmed(IReadOnlyList<string>? values)
    {
        if (values is null) return null;
        var set = new JsSet<string>();
        foreach (var value in values) { var trimmed = Js.Trim(value); if (trimmed.Length > 0) set.Add(trimmed); }
        return [.. set];
    }
}

// The `error.archifyDiagnostics` carrier. Library code throws it; the Archify.* facade catches it and returns diagnostics.
public sealed class ArchifyDiagnosticException(string message, IReadOnlyList<Diagnostic> diagnostics) : Exception(message)
{
    public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics;
}

// diagnostics.mjs:1-132, one instance per render instead of module state. Recording is always on (upstream's
// ARCHIFY_DIAGNOSTIC_FORMAT=json mode, the path receipts come from). installRendererDiagnosticBoundary is not ported:
// the facade catches ArchifyDiagnosticException instead of a process-level handler.
public sealed class DiagnosticSink
{
    List<Diagnostic> recorded = [];
    HashSet<string> recordedKeys = new(StringComparer.Ordinal);
    Dictionary<string, Diagnostic> recordedByMessage = new(StringComparer.Ordinal);   // lookup only, never enumerated
    int recordingSuppressionDepth;

    public IReadOnlyList<Diagnostic> Recorded => recorded;

    public void Record(Diagnostic diagnostic)
    {
        if (recordingSuppressionDepth > 0) return;
        var normalized = Diagnostic.Normalize(diagnostic);
        // Identical messages can describe different subjects; only exact repeats dedupe.
        if (!recordedKeys.Add(DiagnosticKey(normalized))) return;
        recorded.Add(normalized);
        recordedByMessage.TryAdd(normalized.Message, normalized);
    }

    public T WithRecordingSuppressed<T>(Func<T> callback)
    {
        recordingSuppressionDepth += 1;
        try { return callback(); }
        finally { recordingSuppressionDepth -= 1; }
    }

    // Speculative synchronous work needs typed message lookup without publishing
    // its discarded diagnostics into the caller's eventual renderer failure.
    // v3.3.5 `{ diagnostics }`: the isolated entries land in the caller's list. `capture` has no counterpart: the port always records.
    public T WithIsolatedRecording<T>(Func<T> callback, List<Diagnostic>? diagnostics = null)
    {
        var (previousRecorded, previousKeys, previousByMessage) = (recorded, recordedKeys, recordedByMessage);
        recorded = diagnostics ?? [];
        recordedKeys = new(StringComparer.Ordinal);
        recordedByMessage = new(StringComparer.Ordinal);
        try { return callback(); }
        finally { (recorded, recordedKeys, recordedByMessage) = (previousRecorded, previousKeys, previousByMessage); }
    }

    // Returns the exception so call sites read `throw sink.ThrowDiagnosticError(...)` and flow analysis sees the throw.
    public Exception ThrowDiagnosticError(string message, IEnumerable<Diagnostic> diagnostics)
    {
        var list = diagnostics.ToList();
        foreach (var diagnostic in list) Record(diagnostic);
        return new ArchifyDiagnosticException(message, [.. list.Select(Diagnostic.Normalize)]);
    }

    // One `layout/constraint` diagnostic per repeated id (diagnostics.mjs:77-93). Ids are schema strings; a missing id is one key.
    public static List<Diagnostic> DuplicateDeclarationDiagnostics(string diagramType, string collection, IReadOnlyList<string?> ids,
        Func<string?, string> messageForId)
    {
        var firstIndices = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        var diagnostics = new List<Diagnostic>();
        for (var index = 0; index < ids.Count; index++)
        {
            var id = ids[index];
            var key = id is null ? "\0undefined" : "s" + id;
            if (firstIndices.TryGetValue(key, out var first))
            {
                var path = $"/{collection}/{Js.Num(index)}/id";
                var evidence = new JsonObject();
                if (id is not null) evidence["duplicateId"] = id;
                evidence["firstPath"] = $"/{collection}/{Js.Num(first)}/id";
                evidence["duplicatePath"] = path;
                diagnostics.Add(new("layout/constraint", Severity.Error, messageForId(id),
                    new JsonObject { ["diagramType"] = diagramType, ["path"] = path }, evidence, [], null));
            }
            else firstIndices[key] = index;
        }
        return diagnostics;
    }

    public Exception ThrowDiagnosticProblems(string prefix, IEnumerable<string> problems, string code = "layout/constraint",
        JsonObject? subject = null, IEnumerable<Diagnostic>? details = null, Action<List<Diagnostic>>? enrichDiagnostics = null)
    {
        var messages = problems.ToList();
        // Consume matching details in emission order: repeated messages map to
        // different subjects, so a single lookup would attribute every occurrence to
        // the last detail entry.
        var queuesByMessage = new Dictionary<string, Queue<Diagnostic>>(StringComparer.Ordinal);
        foreach (var entry in details ?? [])
        {
            if (queuesByMessage.TryGetValue(entry.Message, out var queue)) queue.Enqueue(entry);
            else queuesByMessage[entry.Message] = new Queue<Diagnostic>([entry]);
        }
        var diagnostics = messages.Select(message =>
        {
            // Without a queued detail, reuse the structured diagnostic already
            // recorded under this message rather than attaching a bare fallback.
            var entry = queuesByMessage.TryGetValue(message, out var queue) && queue.Count > 0
                ? queue.Dequeue()
                : recordedByMessage.GetValueOrDefault(message);
            return Diagnostic.Normalize(entry ?? new Diagnostic(code, Severity.Error, message, subject ?? new JsonObject(), new JsonObject(), [], null));
        }).ToList();
        enrichDiagnostics?.Invoke(diagnostics);
        // Known deviation: upstream keeps the copy recorded before the enrichment, so a repair verified for a composition error
        // never reaches the JSON receipt (docs/deviations.md).
        foreach (var diagnostic in diagnostics.Where(diagnostic => recordingSuppressionDepth == 0 && diagnostic.Evidence.ContainsKey("verifiedRepair")))
        {
            var normalized = Diagnostic.Normalize(diagnostic);
            var index = recorded.FindIndex(entry => DiagnosticKey(entry) == DiagnosticKey(normalized));
            if (index >= 0) recorded[index] = normalized;
        }
        return ThrowDiagnosticError($"{prefix}:\n- {string.Join("\n- ", messages)}", diagnostics);
    }

    // rendererFailure without the { schemaVersion, ok, source } envelope; the facade adds it. `thrown` is what the human-mode
    // boundary prints (diagnostics.mjs:159-176): the attached diagnostics, never the recorded ones. Upstream lets an error
    // without any crash with a Node stack; the port keeps the internal/unclassified fallback there.
    public (string error, IReadOnlyList<Diagnostic> diagnostics, IReadOnlyList<Diagnostic> thrown) RendererFailure(Exception error)
    {
        IReadOnlyList<Diagnostic> attached = error is ArchifyDiagnosticException carrier ? [.. carrier.Diagnostics.Select(Diagnostic.Normalize)] : [];
        // Earlier diagnostics do not classify a later, unrelated implementation error.
        IReadOnlyList<Diagnostic> diagnostics = attached.Count > 0
            ? (recorded.Count > 0 ? [.. recorded.Select(diagnostic => RebaseRepairIndex(diagnostic, attached, recorded))] : attached)
            : [FallbackDiagnostic(error)];
        return (string.IsNullOrEmpty(error.Message) ? "Renderer failed without a diagnostic." : error.Message, diagnostics, attached.Count > 0 ? attached : diagnostics);
    }

    static string DiagnosticKey(Diagnostic diagnostic) => $"{diagnostic.Code}\0{diagnostic.Message}\0{Js.Stringify(diagnostic.Subject)}";

    // diagnostics.mjs:154-169. Earlier warnings and deduplicated entries can shift the primary in the receipt.
    static Diagnostic RebaseRepairIndex(Diagnostic diagnostic, IReadOnlyList<Diagnostic> attached, IReadOnlyList<Diagnostic> recorded)
    {
        // Number.isInteger: a JSON number with no fraction.
        if (diagnostic.Evidence["verifiedRepairIndex"] is not JsonValue value || !value.TryGetValue<double>(out var number)
            || !double.IsFinite(number) || Math.Floor(number) != number) return diagnostic;
        var originalIndex = (int)number;
        var primary = originalIndex >= 0 && originalIndex < attached.Count ? attached[originalIndex] : null;
        if (primary is null || !primary.Evidence["verifiedRepair"].Truthy()) return diagnostic;
        var key = DiagnosticKey(primary);
        var index = -1;
        for (var at = 0; at < recorded.Count && index < 0; at++) if (DiagnosticKey(recorded[at]) == key) index = at;
        if (index < 0 || index == originalIndex) return diagnostic;
        var evidence = diagnostic.Evidence.DeepClone().AsObject();
        evidence["verifiedRepairIndex"] = (double)index;
        var from = $"verifiedRepair bundle in diagnostics[{originalIndex}]";
        var to = $"verifiedRepair bundle in diagnostics[{index}]";
        // String.prototype.replace with a string pattern: the first occurrence only.
        return diagnostic with
        {
            Evidence = evidence,
            SupportedFixes = [.. diagnostic.SupportedFixes.Select(fix => fix.IndexOf(from, StringComparison.Ordinal) is var at and >= 0
                ? string.Concat(fix.AsSpan(0, at), to, fix.AsSpan(at + from.Length)) : fix)],
        };
    }

    static Diagnostic FallbackDiagnostic(Exception error) => Diagnostic.Normalize(new(
        "internal/unclassified",
        Severity.Error,
        string.IsNullOrEmpty(error.Message) ? "Renderer failed without a diagnostic." : error.Message,
        new JsonObject(),   // upstream's subject.input is the CLI's argv[2] path: undefined in a library call, so omitted
        new JsonObject { ["errorName"] = error switch { JsError => "Error", PeleException => "PeleError", _ => error.GetType().Name } },   // JsError is upstream's plain `new Error(...)`, PeleException its `PeleError`
        [],
        null));
}
