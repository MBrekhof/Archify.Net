using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Archify.Net.Cli.Delivery;
using static Archify.Net.Cli.Receipts;

namespace Archify.Net.Cli.Finalize;

// finalize's autoRepair (finalize.mjs:612-637, :866-967): a validate failure whose every diagnostic is a citation ending past EOF is
// narrowed in place to the file's last line, then finalize reruns once. ponytail: atomic-output's capture, hard-link and mode checks
// are cut (Q5 D1); the candidate is still compared byte for byte before it is replaced and written through a sibling temp file.
internal static partial class FinalizeGate
{
    internal sealed record Repair(byte[] OriginalBytes, byte[] RepairedBytes, JsonObject Record)
    {
        public JsonObject Outcome(string outcome)
        {
            var record = Record.DeepClone().AsObject();
            record["outcome"] = outcome;
            return record;
        }
    }

    // { code: error.finalizeCode || 'finalize/runtime', severity, message, evidence? }
    static JsonObject ErrorDiagnostic(Exception error)
    {
        var diagnostic = new JsonObject
        {
            ["code"] = (error as FinalizeException)?.Code ?? "finalize/runtime", ["severity"] = "error", ["message"] = error.Message,
        };
        if (error is FinalizeException coded) diagnostic["evidence"] = coded.Evidence.DeepClone();
        return diagnostic;
    }

    // replaceCandidate (finalize.mjs:879-918)
    static void ReplaceCandidate(string file, byte[] contents, byte[] expected)
    {
        var staged = Path.Join(Path.GetDirectoryName(file), $".archify-candidate-{Guid.NewGuid()}.json");
        try
        {
            using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write)) stream.Write(contents);
            if (!File.ReadAllBytes(staged).AsSpan().SequenceEqual(contents)) throw new IOException("The staged candidate does not match the prepared bytes.");
            if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(expected)) throw new IOException("The candidate changed since repair preparation.");
            File.Move(staged, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(staged)) File.Delete(staged);
        }
    }

    // pointerTarget (finalize.mjs:920-928): the object or array a JSON pointer names, else null
    static JsonNode? PointerTarget(JsonNode? document, JsonNode? pointer)
    {
        var node = document;
        foreach (var key in (Text(pointer) ?? "").Split('/').Skip(1).Select(key => key.Replace("~1", "/").Replace("~0", "~")))
        {
            node = node switch
            {
                JsonObject o when o.TryGetPropertyValue(key, out var value) => value,
                JsonArray a when int.TryParse(key, out var index) && index >= 0 && index < a.Count && index.ToString() == key => a[index],
                _ => null,
            };
            if (node is null) return null;
        }
        return node is JsonObject or JsonArray ? node : null;
    }

    // repairSourceRanges (finalize.mjs:933-967): null unless every diagnostic is a narrowable end line and the candidate re-serialises
    // to its own bytes, so only the end_line tokens change.
    static Repair? RepairSourceRanges(string candidatePath, JsonNode? diagnostics, JsonObject specification, byte[]? expected, Func<string, byte[]> read)
    {
        if (diagnostics is not JsonArray { Count: > 0 } all || expected is null) return null;
        static bool SafeInt(JsonNode? value, out double number) => (number = Number(value) ?? double.NaN) is var n && IsSafeInteger(n);
        if (!all.All(d =>
            {
                var evidence = P(d, "evidence");
                return Is(P(d, "code"), "repository-evidence/line-out-of-range")
                    && SafeInt(P(evidence, "line"), out var line) && line > 0 && SafeInt(P(evidence, "endLine"), out var endLine)
                    && SafeInt(P(evidence, "lineCount"), out var lineCount) && lineCount >= line && endLine > lineCount;
            })) return null;
        try
        {
            var bytes = read(candidatePath);
            if (!bytes.AsSpan().SequenceEqual(expected) || !IdentitiesMatch(specification,
                    new JsonObject { ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)), ["bytes"] = bytes.Length })) return null;
            var text = Utf8.GetString(bytes);
            var candidate = DiagramLoader.ParseNode(text.StartsWith('﻿') ? text[1..] : text);
            if (!bytes.AsSpan().SequenceEqual(Utf8.GetBytes(Js.Stringify(candidate, 2) + "\n"))) return null;
            var sourceRanges = new JsonArray();
            foreach (var diagnostic in all)
            {
                var evidence = P(diagnostic, "evidence");
                var source = PointerTarget(candidate, P(P(diagnostic, "subject"), "path"));
                if (source is not JsonObject || Number(P(source, "line")) != Number(P(evidence, "line")) || Number(P(source, "end_line")) != Number(P(evidence, "endLine"))
                    || Text(P(source, "path")) is not { } cited || cited != Text(P(evidence, "sourcePath")))
                    return null;
                source["end_line"] = P(evidence, "lineCount")!.DeepClone();
                sourceRanges.Add(new JsonObject
                {
                    ["path"] = P(P(diagnostic, "subject"), "path")?.DeepClone(),
                    ["endLine"] = new JsonArray(P(evidence, "endLine")!.DeepClone(), P(evidence, "lineCount")!.DeepClone()),
                });
            }
            var repaired = Utf8.GetBytes(Js.Stringify(candidate, 2) + "\n");
            ReplaceCandidate(candidatePath, repaired, bytes);
            var record = new JsonObject();
            CopyIfPresent(record, "originalSha256", specification, "sha256");
            record["repairedSha256"] = Convert.ToHexStringLower(SHA256.HashData(repaired));
            record["sourceRanges"] = sourceRanges;
            return new Repair(bytes, repaired, record);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // invalidateRepairedDelivery (finalize.mjs:614-637): a reverted candidate must not keep the retry's current-delivery sidecar;
    // only that delivery's own sidecar is removed.
    static void InvalidateRepairedDelivery(string output, JsonNode? delivery, Func<string, DeliveryPaths> deliveryPaths)
    {
        if (!P(delivery, "ok").Truthy() || !P(delivery, "receiptId").Truthy()) return;
        var file = deliveryPaths(output).Provenance;
        if (!File.Exists(file)) return;
        var sidecar = DiagramLoader.ParseNode(File.ReadAllText(file));
        if (!JsonNode.DeepEquals(P(sidecar, "receiptId"), P(delivery, "receiptId"))) return;
        var owned = Is(P(sidecar, "status"), "current") && Is(P(sidecar, "command"), "deliver")
            && Text(P(sidecar, "output")) is { } recorded && Paths.PathsAlias(recorded, output)
            && JsonNode.DeepEquals(P(P(sidecar, "artifact"), "sha256"), P(P(delivery, "artifact"), "sha256"))
            && JsonNode.DeepEquals(P(P(sidecar, "specification"), "sha256"), P(P(delivery, "specification"), "sha256"));
        if (!owned) throw new InvalidOperationException("The repaired delivery sidecar changed before rollback.");
        File.Delete(file);
    }
}
