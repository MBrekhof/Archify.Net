using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Archify.Net.CodeAnalysis;

// Function records of one C# file, on the scale of upstream's adapters (extract/java/functions.mjs, extract/ts/functions.mjs): base 1, then
// if, loops, catch, ?:, case labels and arms, when, && || ?? ??=. Lambdas belong to the function that contains them; local functions do not.
static class CSharpFunctions
{
    // Functions, the methods without a body (methodDeclarations), and each record's node by its extent, for the callers of CSharpCalls.
    public sealed record Result(List<JsonObject> Functions, List<JsonObject> Declarations, Dictionary<(int Start, int End), JsonObject> ByExtent);

    public static Result Measure(CSharpSource unit)
    {
        var records = new List<JsonObject>();
        var declarations = new List<JsonObject>();
        var byExtent = new Dictionary<(int Start, int End), JsonObject>();
        void Record(string owner, string name, string signature, int start, int end, IEnumerable<SyntaxNode> bodies)
        {
            var (line, column) = unit.Point(start);
            var (endLine, endColumn) = unit.Point(end);
            var (complexity, nesting, deepestLine) = Complexity(unit, bodies, line);
            records.Add(byExtent[(start, end)] = new JsonObject
            {
                ["file"] = unit.Path, ["name"] = name, ["qualname"] = Join(owner, name + signature), ["line"] = line, ["endLine"] = endLine,
                ["complexity"] = complexity, ["nesting"] = nesting, ["deepestLine"] = deepestLine,
                ["sourceRange"] = new JsonObject { ["line"] = line, ["column"] = column, ["endLine"] = endLine, ["endColumn"] = endColumn, ["sha256"] = Ca.Sha256(unit.Text[start..end]) },
            });
        }

        var pending = new Stack<(SyntaxNode Node, string Owner)>();
        pending.Push((unit.Root, ""));
        while (pending.TryPop(out var item))
        {
            var (node, owner) = item;
            void Function(string name, string signature, SyntaxNode? body, SyntaxNode? initializer = null)
            {
                if (body is null)   // abstract, extern, partial definition, auto-property accessor
                {
                    if (node is not (MethodDeclarationSyntax or LocalFunctionStatementSyntax)) return;
                    var (line, column) = unit.Point(node.SpanStart);
                    var (endLine, endColumn) = unit.Point(node.Span.End);
                    declarations.Add(new JsonObject
                    {
                        ["file"] = unit.Path, ["name"] = name, ["kind"] = node.Parent is InterfaceDeclarationSyntax ? "interfaceMethodDeclaration" : "methodDeclaration",
                        ["line"] = line, ["endLine"] = endLine,
                        ["sourceRange"] = new JsonObject { ["line"] = line, ["column"] = column, ["endLine"] = endLine, ["endColumn"] = endColumn, ["sha256"] = Ca.Sha256(unit.Text[node.SpanStart..node.Span.End]) },
                    });
                    return;
                }
                Record(owner, name, signature, node.SpanStart, node.Span.End, initializer is null ? [body] : [initializer, body]);
                owner = Join(owner, $"{name}{signature}.<locals>");
            }
            void Initializer(string name, SyntaxNode declaration, SyntaxNode? value)
            {
                if (value is not null && value.DescendantNodesAndSelf().Any(n => n is AnonymousFunctionExpressionSyntax))
                    Record(owner, name, "", declaration.SpanStart, declaration.Span.End, [value]);
            }
            switch (node)
            {
                case CompilationUnitSyntax root when root.Members.OfType<GlobalStatementSyntax>().ToList() is { Count: > 0 } statements:
                    Record("", "<top-level statements>", "", statements[0].SpanStart, statements[^1].Span.End, statements);
                    break;
                case BaseTypeDeclarationSyntax type:
                    owner = Join(owner, type.Identifier.Text + (type as TypeDeclarationSyntax)?.TypeParameterList);
                    break;
                case MethodDeclarationSyntax m:
                    Function($"{m.ExplicitInterfaceSpecifier}{m.Identifier.Text}", $"{m.TypeParameterList}{Parameters(m.ParameterList)}", (SyntaxNode?)m.Body ?? m.ExpressionBody);
                    break;
                case ConstructorDeclarationSyntax c:
                    Function((c.Modifiers.Any(SyntaxKind.StaticKeyword) ? "static " : "") + c.Identifier.Text, Parameters(c.ParameterList), (SyntaxNode?)c.Body ?? c.ExpressionBody, c.Initializer);
                    break;
                case DestructorDeclarationSyntax d:
                    Function("~" + d.Identifier.Text, "()", (SyntaxNode?)d.Body ?? d.ExpressionBody);
                    break;
                case OperatorDeclarationSyntax o:
                    Function($"{o.ExplicitInterfaceSpecifier}operator {o.OperatorToken.Text}", Parameters(o.ParameterList), (SyntaxNode?)o.Body ?? o.ExpressionBody);
                    break;
                case ConversionOperatorDeclarationSyntax c:
                    Function($"{c.ExplicitInterfaceSpecifier}{c.ImplicitOrExplicitKeyword.Text} operator {Compact(c.Type)}", Parameters(c.ParameterList), (SyntaxNode?)c.Body ?? c.ExpressionBody);
                    break;
                case LocalFunctionStatementSyntax f:
                    Function(f.Identifier.Text, $"{f.TypeParameterList}{Parameters(f.ParameterList)}", (SyntaxNode?)f.Body ?? f.ExpressionBody);
                    break;
                case PropertyDeclarationSyntax p:
                    Initializer(p.Identifier.Text, p, p.Initializer);
                    Function($"{p.ExplicitInterfaceSpecifier}{p.Identifier.Text}", "", p.ExpressionBody);
                    break;
                case IndexerDeclarationSyntax i:
                    Function($"{i.ExplicitInterfaceSpecifier}this", Parameters(i.ParameterList), i.ExpressionBody);
                    break;
                case AccessorDeclarationSyntax a:
                    var member = a.Parent!.Parent switch
                    {
                        PropertyDeclarationSyntax p => $"{p.ExplicitInterfaceSpecifier}{p.Identifier.Text}",
                        IndexerDeclarationSyntax i => $"{i.ExplicitInterfaceSpecifier}this{Parameters(i.ParameterList)}",
                        EventDeclarationSyntax e => $"{e.ExplicitInterfaceSpecifier}{e.Identifier.Text}",
                        _ => "",
                    };
                    Function($"{member}.{a.Keyword.Text}", "", (SyntaxNode?)a.Body ?? a.ExpressionBody);
                    break;
                case VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax } v:
                    Initializer(v.Identifier.Text, v, v.Initializer);
                    break;
            }
            foreach (var child in node.ChildNodes()) pending.Push((child, owner));
        }
        Js.Sort(records, (a, b) => a["line"]!.D() - b["line"]!.D() is var n && n != 0 ? n : Ca.CompareText(Js.String(a["qualname"]), Js.String(b["qualname"])));
        Js.Sort(declarations, (a, b) => a["line"]!.D() - b["line"]!.D() is var n && n != 0 ? n : a["sourceRange"]!["column"]!.D() - b["sourceRange"]!["column"]!.D());
        return new(records, declarations, byExtent);
    }

    // An extension block has no name.
    static string Join(string owner, string name) => name.Length == 0 ? owner : owner.Length == 0 ? name : $"{owner}.{name}";

    static string Compact(SyntaxNode node) => string.Concat(node.DescendantTokens().Select(t => t.Text));

    static string Parameters(BaseParameterListSyntax list)
    {
        var types = string.Join(",", list.Parameters.Select(p => p.Type is null ? "?" : Compact(p.Type)));
        return list is BracketedParameterListSyntax ? $"[{types}]" : $"({types})";
    }

    static (int Complexity, int Nesting, int DeepestLine) Complexity(CSharpSource unit, IEnumerable<SyntaxNode> bodies, int startLine)
    {
        int complexity = 1, nesting = 0, deepestLine = startLine;
        var pending = new Stack<(SyntaxNode Node, int Depth)>(bodies.Reverse().Select(b => (b, 0)));
        while (pending.TryPop(out var item))
        {
            var (node, depth) = item;
            if (node is LocalFunctionStatementSyntax) continue;
            if (node is IfStatementSyntax or CommonForEachStatementSyntax or ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax or CatchClauseSyntax
                    or CatchFilterClauseSyntax or WhenClauseSyntax or ConditionalExpressionSyntax or CaseSwitchLabelSyntax or CasePatternSwitchLabelSyntax
                or SwitchExpressionArmSyntax { Pattern: not DiscardPatternSyntax }
                || node.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or SyntaxKind.CoalesceExpression or SyntaxKind.CoalesceAssignmentExpression)
                complexity++;
            if (node is IfStatementSyntax or CommonForEachStatementSyntax or ForStatementSyntax or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax
                or SwitchExpressionSyntax or TryStatementSyntax or LockStatementSyntax or UsingStatementSyntax)
            {
                // An else-if stays at the first if's depth.
                if (node is IfStatementSyntax { Parent: ElseClauseSyntax }) depth--;
                depth++;
                if (depth > nesting) { nesting = depth; deepestLine = unit.Point(node.SpanStart).Line; }
            }
            foreach (var child in node.ChildNodes().Reverse()) pending.Push((child, depth));
        }
        return (complexity, nesting, deepestLine);
    }
}
