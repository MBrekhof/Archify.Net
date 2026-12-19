using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Archify.Net.CodeAnalysis;

// PORT-038, call model csharp-source-v1: the method invocations of one file and the declaration each binds to statically. Like upstream's
// Java model without constructors, operators, accessors and method groups. An interface or abstract call ends at the declaration.
sealed class CSharpCalls(CSharpCompilation compilation, List<(CSharpSource Unit, CSharpFunctions.Result Functions)> measured)
{
    readonly Dictionary<(string File, int Start), JsonObject> bodies = measured.SelectMany(m => m.Functions.ByExtent.Select(f => ((m.Unit.Path, f.Key.Start), f.Value)))
        .DistinctBy(p => p.Item1).ToDictionary(p => p.Item1, p => p.Value);
    readonly Dictionary<(string File, double Line, double Column), JsonObject> declarations = measured.SelectMany(m => m.Functions.Declarations)
        .ToDictionary(d => (d.Str("file")!, d["sourceRange"]!["line"]!.D(), d["sourceRange"]!["column"]!.D()));
    readonly Dictionary<string, CSharpSource> units = measured.ToDictionary(m => m.Unit.Path, m => m.Unit);

    public List<JsonObject> Of(CSharpSource unit, CSharpFunctions.Result functions)
    {
        var model = compilation.GetSemanticModel(unit.Tree);
        return [.. unit.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(call => !IsNameOf(model, call)).OrderBy(call => call.SpanStart).ThenBy(call => call.Span.End).Select(call =>
        {
            var (line, column) = unit.Point(call.SpanStart);
            var (endLine, endColumn) = unit.Point(call.Span.End);
            var (resolution, target, reason) = Bind(model.GetSymbolInfo(call));
            var record = new JsonObject
            {
                ["file"] = unit.Path, ["line"] = line, ["column"] = column, ["endLine"] = endLine, ["endColumn"] = endColumn, ["resolution"] = resolution,
            };
            if (target is not null) record["target"] = Point(target, "file", "name");
            else record["reason"] = reason;
            if (Caller(call, functions) is { } caller)
            {
                record["directCaller"] = Point(caller.Record, "file", "name", "qualname");
                record["directCaller"]!.AsObject().Insert(3, "kind", caller.Node is LocalFunctionStatementSyntax ? "local-function" : "method");
            }
            return record;
        })];
    }

    static bool IsNameOf(SemanticModel model, InvocationExpressionSyntax call) =>
        call.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" } && model.GetSymbolInfo(call) is { Symbol: null, CandidateSymbols.IsEmpty: true };

    (string Resolution, JsonObject? Target, string? Reason) Bind(SymbolInfo info)
    {
        var symbol = info.Symbol ?? (info.CandidateSymbols is [var only] ? only : null);
        if (symbol is null) return ("unresolved", null, info.CandidateSymbols.IsEmpty ? "csharp-unbound" : "csharp-ambiguous");
        if (symbol is not IMethodSymbol method || method.MethodKind is MethodKind.DelegateInvoke or MethodKind.FunctionPointerSignature) return ("unresolved", null, "csharp-delegate");
        method = (method.ReducedFrom ?? method).OriginalDefinition;
        method = method.PartialImplementationPart ?? method;
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            var (file, start) = (reference.SyntaxTree.FilePath, reference.Span.Start);
            if (bodies.TryGetValue((file, start), out var body)) return ("csharp-source-method", body, null);
            if (units.TryGetValue(file, out var unit) && unit.Point(start) is var at && declarations.TryGetValue((file, at.Line, at.Column), out var declaration))
                return ("csharp-bodyless-method", declaration, null);
        }
        return ("unresolved", null, "csharp-not-in-source");
    }

    // The innermost recorded function around the call; top-level statements are recorded as one function without a node of their own.
    static (JsonObject Record, SyntaxNode? Node)? Caller(SyntaxNode call, CSharpFunctions.Result functions)
    {
        foreach (var node in call.Ancestors())
            if (functions.ByExtent.TryGetValue((node.SpanStart, node.Span.End), out var record) && node is not (BlockSyntax or GlobalStatementSyntax or CompilationUnitSyntax)) return (record, node);
        return call.Ancestors().OfType<GlobalStatementSyntax>().Any() ? (functions.Functions.Find(f => f.Str("name") == "<top-level statements>")!, null) : null;
    }

    static JsonObject Point(JsonObject record, params string[] keys)
    {
        var point = new JsonObject();
        foreach (var key in keys) point[key] = record.Str(key);
        point["line"] = record["sourceRange"]!["line"]!.DeepClone();
        point["column"] = record["sourceRange"]!["column"]!.DeepClone();
        return point;
    }
}
