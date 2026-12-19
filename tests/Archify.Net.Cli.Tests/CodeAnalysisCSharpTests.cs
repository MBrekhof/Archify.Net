using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-043: the C# adapter. Upstream has none, so the expectations are written by hand.
public class CodeAnalysisCSharpTests
{
    static JsonObject Extract(params (string Path, string Text)[] files) => InTree(files, root =>
    {
        var (facts, _, _) = Check.ExtractFacts(root, null, null, null, root, "check");   // the schema and its semantic checks included
        return facts;
    });

    static T InTree<T>((string Path, string Text)[] files, Func<string, T> use)
    {
        var root = Directory.CreateTempSubdirectory("archify-cs-").FullName;
        try
        {
            foreach (var (path, text) in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Join(root, path))!);
                File.WriteAllText(Path.Join(root, path), text);
            }
            return use(root);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    static string[] Edges(JsonObject facts) =>
        [.. facts["imports"]!.AsArray().Select(i => $"{i.Str("from")}:{i!["line"]} {i.Str("specifier")} -> {i.Str("to") ?? "?"}")];

    static string[] Functions(JsonObject facts) =>
        [.. facts["functions"]!.AsArray().Select(f => $"{f.Str("qualname")} {f!["line"]}-{f["endLine"]} c{f["complexity"]} n{f["nesting"]}")];

    [Fact]
    public void Type_references_become_dependencies_on_the_declaring_file()
    {
        var facts = Extract(
            ("App/Order.cs", "namespace App;\npublic class Order { public Line First = new(); }\npublic class Note { }\n"),
            ("App/Line.cs", "namespace App;\npublic class Line { }\n"),
            ("Lib/Text.cs", "namespace Lib;\npublic static class Text { public static string Short(this string s) => s; }\npublic class MarkAttribute : System.Attribute { }\n"),
            ("Web/Page.cs", """
                using System.Text.Json;
                using App;
                using Acme.Grid;
                using App.Missing;
                using static Lib.Text;
                using Alias = App.Line;

                namespace Web;

                [Lib.Mark]
                public class Page : GridBase
                {
                    readonly Order order = new Order();
                    Alias? line;
                    Dictionary<string, Note> notes = [];
                    public string Title => nameof(Order) + "x".Short();
                    public object Make() { var made = order.First; return made; }
                }
                """));
        Assert.Equal([
            "App/Order.cs:2 App.Line -> App/Line.cs",
            "Web/Page.cs:1 System.Text.Json -> ?",
            "Web/Page.cs:3 Acme.Grid -> ?",
            "Web/Page.cs:4 App.Missing -> ?",
            "Web/Page.cs:5 Lib.Text -> Lib/Text.cs",
            "Web/Page.cs:6 App.Line -> App/Line.cs",
            "Web/Page.cs:10 Lib.MarkAttribute -> Lib/Text.cs",
            "Web/Page.cs:13 App.Order -> App/Order.cs",
            "Web/Page.cs:14 App.Line -> App/Line.cs",
            "Web/Page.cs:15 App.Note -> App/Order.cs",
            "Web/Page.cs:16 App.Order -> App/Order.cs",
            "Web/Page.cs:16 Lib.Text -> Lib/Text.cs",
        ], Edges(facts));
        // System.Text.Json and Acme.Grid are outside the tree; App.Missing looks like it belongs to it.
        Assert.Equal("""{"external":2,"outside":0,"unknown":1,"opaque":0}""", facts["unresolved"]!.ToJsonString());
    }

    [Fact]
    public void Members_of_a_global_using_static_are_dependencies()
    {
        var facts = Extract(
            ("Globals.cs", "global using static Lib.Guard;\n"),
            ("Lib/Guard.cs", "namespace Lib;\npublic static class Guard { public const int Max = 3; public static void NotNull(object? o) { } }\n"),
            ("Use.cs", "class Use\n{\n    void M() { NotNull(this); }\n    int n = Max;\n    static int own = 1;\n    int m = own;\n}\n"));
        Assert.Equal(["Globals.cs:1 Lib.Guard -> Lib/Guard.cs", "Use.cs:3 Lib.Guard -> Lib/Guard.cs", "Use.cs:4 Lib.Guard -> Lib/Guard.cs"], Edges(facts));
    }

    [Fact]
    public void A_locked_file_is_named_in_the_diagnostic() => InTree([("A.cs", "class A { }\n"), ("B.cs", "class B { }\n")], root =>
    {
        if (!OperatingSystem.IsWindows()) return 0;   // file locks are advisory elsewhere
        using var held = new FileStream(Path.Join(root, "B.cs"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var stdout = new StringWriter();
        Assert.Equal(2, Cli.Run(["code-analysis", "check", root, "--json"], new CliIo(stdout, new StringWriter(), root, CliServices.Default)));
        Assert.Contains("extract/source-changed", stdout.ToString());
        Assert.Contains("B.cs", stdout.ToString());
        return 0;
    });

    [Fact]
    public void A_partial_type_has_one_file_and_a_duplicate_name_has_none()
    {
        var facts = Extract(
            ("A/Form.Designer.cs", "namespace A;\npartial class Form { Helper h; }\n"),
            ("A/Form.cs", "namespace A;\npublic partial class Form { }\n"),
            ("A/Helper.cs", "namespace A;\npublic class Helper { Form owner; }\n"),
            ("B/Settings.cs", "class Settings { }\n"),
            ("C/Settings.cs", "class Settings { }\n"),
            ("D/Use.cs", "#:package NUnit@4.0.0\nclass Use { Settings s; [Test] void M() { } }\n"),
            ("E/Test.cs", "class Test { }\n"));   // NUnit's [Test] is not this class
        Assert.Equal(["A/Form.Designer.cs:2 A.Helper -> A/Helper.cs", "A/Helper.cs:2 A.Form -> A/Form.cs", "D/Use.cs:2 Settings -> ?"], Edges(facts));
        Assert.Equal(1, facts["unresolved"]!["unknown"]!.GetValue<int>());
    }

    [Fact]
    public void Functions_are_measured_on_upstreams_scale()
    {
        var facts = Extract(("F.cs", """
            namespace N;
            public class Box<T>
            {
                static Box() { }
                public Box(int a, List<T> b) { if (a > 0 && b != null) { } else if (a < 0) { } else { } }
                ~Box() { }
                public int Size { get; set; }
                public int Twice => Size * 2;
                public int Half { get { return Size / 2; } set => Size = value ?? 0; }
                public int this[int i] => i;
                public Func<int, int> Map = x => x > 0 ? x : 0;
                public static Box<T> operator +(Box<T> a, Box<T> b) => a;
                public abstract void None();
                public int Run(string s)
                {
                    foreach (var c in s)
                        try { lock (s) { } } catch (Exception e) when (e is null) { }
                    int Inner(int k) { while (k > 0) k--; return k; }
                    switch (s) { case "a": case "b": break; default: break; }
                    return s switch { "x" when s.Length > 1 => 1, "y" => 2, _ => Inner(3) };
                }
                void IDisposable.Dispose() { }
            }
            """));
        Assert.Equal([
            "Box<T>.static Box() 4-4 c1 n0",
            "Box<T>.Box(int,List<T>) 5-5 c4 n1",
            "Box<T>.~Box() 6-6 c1 n0",
            "Box<T>.Twice 8-8 c1 n0",
            "Box<T>.Half.get 9-9 c1 n0",
            "Box<T>.Half.set 9-9 c2 n0",
            "Box<T>.this[int] 10-10 c1 n0",
            "Box<T>.Map 11-11 c2 n0",
            "Box<T>.operator +(Box<T>,Box<T>) 12-12 c1 n0",
            "Box<T>.Run(string) 14-21 c9 n3",
            "Box<T>.Run(string).<locals>.Inner(int) 18-18 c2 n1",
            "Box<T>.IDisposable.Dispose() 22-22 c1 n0",
        ], Functions(facts));
    }

    [Fact]
    public void Roles_broken_files_line_ends_and_top_level_statements()
    {
        var facts = Extract(
            ("src/App/Program.cs", "\uFEFFusing System;\r\nConsole.WriteLine(args.Length > 0 ? \"a\" : \"b\");\r\nvoid Local() { }\r\nclass Tail { }\r\n"),
            ("src/App/Broken.cs", "class Broken { void M( }\n"),
            ("src/App/Gen.cs", "// <auto-generated/>\nclass Gen { }\n"),
            ("src/App/Data.g.cs", "class Data { }\n"),
            ("src/App.Tests/PageTests.cs", "class PageTests { }\n"),
            ("Tests/UnitTest1.cs", "class UnitTest1 { }\n"),
            ("src/App/obj/Debug/Skip.cs", "class Skip { }\n"),
            ("src/App/bin/Skip.cs", "class Skip2 { }\n"));
        Assert.Equal(["Tests/UnitTest1.cs test", "src/App.Tests/PageTests.cs test", "src/App/Broken.cs source", "src/App/Data.g.cs generated", "src/App/Gen.cs generated", "src/App/Program.cs source"],
            facts["files"]!.AsArray().Select(f => $"{f.Str("path")} {f.Str("role")}").Order(StringComparer.Ordinal));
        var broken = Assert.Single(facts["parse_errors"]!.AsArray());
        Assert.Equal("src/App/Broken.cs", broken.Str("path"));
        Assert.StartsWith("line 1: ", broken.Str("message"));
        Assert.Equal(["<top-level statements> 2-3 c2 n0", "Local() 3-3 c1 n0"], Functions(facts));
        Assert.Equal(4, facts["files"]!.AsArray().Single(f => f.Str("path") == "src/App/Program.cs")!["loc"]!.GetValue<int>());
    }

    [Fact]
    public void Check_and_prepare_run_on_a_csharp_tree_without_facts() => InTree(
        [
            ("repo/Core/Order.cs", "namespace Core;\npublic class Order { public Ui.View? Shown; }\n"),
            ("repo/Ui/View.cs", "using Core;\nnamespace Ui;\npublic class View { public Order? Order; }\n"),
            ("repo/web/app.js", "export {};\n"),
        ], work =>
        {
            (int Exit, string Out) Run(params string[] args)
            {
                var stdout = new StringWriter();
                var exit = Cli.Run(["code-analysis", .. args], new CliIo(stdout, new StringWriter(), work, CliServices.Default));
                return (exit, stdout.ToString());
            }
            var (exit, text) = Run("check", "repo", "--language", "csharp");
            Assert.Equal(1, exit);
            Assert.Contains("C# · 2 files", text);
            Assert.Contains("Not analyzed, other language: 1 ts", text);
            Assert.Contains("coupling/cycle  Core/Order.cs:2", text);
            Assert.DoesNotContain("coupling/internal-leak (", text);   // C# has no entry-file convention
            (exit, text) = Run("prepare", "repo", "--out", "out");
            Assert.True(exit == 0, text);
            Assert.True(File.Exists(Path.Join(work, "out", "analysis", "repo.analysis.html")));
            (exit, text) = Run("check", "repo", "--language", "ts", "--json");
            Assert.Equal(2, exit);
            Assert.Contains("extract/adapter-unavailable", text);
            return 0;
        });
}
