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

    static string[] Calls(JsonObject facts) =>
    [
        .. facts["calls"]!.AsArray().Select(c => $"{c.Str("file")}:{c!["line"]}:{c["column"]} "
            + (c["target"] is { } t ? $"{c.Str("resolution")} {t.Str("file")}:{t["line"]}:{t["column"]} {t.Str("name")}" : c.Str("reason")) + $" < {c["directCaller"].Str("qualname") ?? "-"}"),
    ];

    [Fact]
    public void Calls_name_the_declaration_they_bind_to()
    {
        var facts = Extract(
            ("Lib.cs", """
                using System;
                namespace Lib;
                public interface IJob { void Run(); int Size() => 1; }
                public abstract class Base { public abstract void Do(); public virtual void Open() { } }
                public class Job : Base, IJob
                {
                    public void Run() { }
                    public override void Do() { }
                    public override void Open() { base.Open(); }
                    public T Map<T>(T value) => value;
                    public static void Send(string a) { }
                    public static void Send(int a) { }
                }
                public static class Ext { public static Job Twice(this Job job) => job; }
                public partial class Split { partial void Hook(); partial void Empty(); partial int Full(); public void Go() { Hook(); Empty(); } }
                public partial class Split { partial void Hook() { } partial int Full() => 2; }
                """),
            ("Use.cs", """
                using Lib;
                class Use
                {
                    int field = Lists.Count(x => Local(x));
                    static int Local(int x) => x;
                    void M(Job job, IJob any, Base b, Action<int> act, dynamic dyn)
                    {
                        job.Run(); any.Run(); any.Size();
                        b.Do(); b.Open();
                        job?.Twice().Map("x");
                        Ext.Twice(job);
                        act(1); act.Invoke(2); dyn.Go();
                        Job.Send(Acme.Value()); Job.Send(1);
                        Inner(nameof(M));
                        void Inner(string s) { Local(1); }
                        job.ToString();
                        System.Func<int> f = () => Local(2);
                        job.Gone();
                    }
                }
                static class Lists { public static int Count(System.Func<int, int> f) => f(0); }
                """),
            ("Top.cs", "new Lib.Job().Run();\nSystem.Console.WriteLine();\n"));
        Assert.Equal("csharp-source-v1", facts.Str("callModel"));
        Assert.Equal([
            "Lib.cs:9:35 csharp-source-method Lib.cs:4:57 Open < Job.Open()",
            "Lib.cs:15:112 csharp-source-method Lib.cs:16:30 Hook < Split.Go()",
            "Lib.cs:15:120 csharp-bodyless-method Lib.cs:15:51 Empty < Split.Go()",
            "Top.cs:1:1 csharp-source-method Lib.cs:7:5 Run < <top-level statements>",
            "Top.cs:2:1 csharp-not-in-source < <top-level statements>",
            "Use.cs:4:17 csharp-source-method Use.cs:21:22 Count < Use.field",
            "Use.cs:4:34 csharp-source-method Use.cs:5:5 Local < Use.field",
            "Use.cs:8:9 csharp-source-method Lib.cs:7:5 Run < Use.M(Job,IJob,Base,Action<int>,dynamic)",
        ], Calls(facts).Take(8));
        Assert.Equal([
            "8:20 csharp-bodyless-method Lib.cs:3:25 Run", "8:31 csharp-source-method Lib.cs:3:37 Size",
            "9:9 csharp-bodyless-method Lib.cs:4:30 Do", "9:17 csharp-source-method Lib.cs:4:57 Open",
            "10:13 csharp-source-method Lib.cs:14:27 Twice", "10:13 csharp-source-method Lib.cs:10:5 Map",
            "11:9 csharp-source-method Lib.cs:14:27 Twice",
            "12:9 csharp-delegate", "12:17 csharp-delegate", "12:32 csharp-unbound",
            "13:9 csharp-ambiguous", "13:18 csharp-unbound", "13:33 csharp-source-method Lib.cs:12:5 Send",
            "14:9 csharp-source-method Use.cs:15:9 Inner", "15:32 csharp-source-method Use.cs:5:5 Local",
            "16:9 csharp-not-in-source", "17:36 csharp-source-method Use.cs:5:5 Local", "18:9 csharp-unbound",
            "21:74 csharp-delegate",
        ], Calls(facts).Skip(8).Select(c => c["Use.cs:".Length..c.IndexOf(" < ")]));
        Assert.Equal("local-function", facts["calls"]!.AsArray().Single(c => c!["directCaller"].Str("name") == "Inner")!["directCaller"].Str("kind"));
        Assert.Equal(["Run interfaceMethodDeclaration", "Do methodDeclaration", "Hook methodDeclaration", "Empty methodDeclaration", "Full methodDeclaration"],
            facts["methodDeclarations"]!.AsArray().Select(d => $"{d.Str("name")} {d.Str("kind")}"));
    }

    // Two projects that declare the same type share one compilation.
    [Fact]
    public void Calls_on_a_type_declared_twice_are_not_guessed() =>
        Assert.Equal(["B/Use.cs:1:24 csharp-ambiguous < Use.M()"], Calls(Extract(
            ("A/Help.cs", "static class Help { public static void Go() { } }\n"), ("B/Help.cs", "static class Help { public static void Go() { } }\n"),
            ("B/Use.cs", "class Use { void M() { Help.Go(); } }\n"))));

    // The facts of the question fixtures: what a producer of a declared language writes (PORT-048) passes the schema and its semantic checks.
    [Theory, InlineData("declared"), InlineData("function")]
    public void Question_facts_are_valid(string name) =>
        Assert.Empty(Schemas.Errors("raw-facts", DiagramLoader.ParseNode(CodeAnalysisGoldens.Case($"question/{name}")["files"].Str("an/raw-facts.json")!)));

    [Fact]
    public void A_call_target_must_be_a_captured_declaration()
    {
        var facts = DiagramLoader.ParseNode(CodeAnalysisGoldens.Case("question/declared")["files"].Str("an/raw-facts.json")!)!;
        facts["calls"]![0]!["target"]!["column"] = 2;
        Assert.Contains("must match a captured definition start", Schemas.Errors("raw-facts", facts).Select(e => e.Str("message")));
    }

    [Theory, InlineData("languageScope", """{"language":"StepScript"}"""), InlineData("methodDeclarations", "[]")]
    public void Declared_facts_leave_out_what_belongs_to_known_languages(string key, string value)
    {
        var facts = DiagramLoader.ParseNode(CodeAnalysisGoldens.Case("question/declared")["files"].Str("an/raw-facts.json")!)!;
        facts[key] = JsonNode.Parse(value);
        Assert.NotEmpty(Schemas.Errors("raw-facts", facts));
    }

    // The declared-* resolutions belong to a declared language and its call model.
    [Theory, InlineData("/callModel", "declared-calls-v2"), InlineData("/repository/language", "csharp")]
    public void Declared_targets_need_a_declared_language_and_its_call_model(string path, string value)
    {
        var facts = DiagramLoader.ParseNode(CodeAnalysisGoldens.Case("question/declared")["files"].Str("an/raw-facts.json")!)!;
        var keys = path.Split('/')[1..];
        (keys.Length == 1 ? facts : facts[keys[0]])![keys[^1]] = value;
        Assert.Contains("requires the declared-calls-v1 call model and a language the facts file declares", Schemas.Errors("raw-facts", facts).Select(e => e.Str("message")));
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
            // A Windows shell completes the entry with backslashes.
            (exit, text) = Run("task", Path.Join("out", "analysis"), "--question", "Who uses this?", "--entry", ".\\Core\\Order.cs", "--root", "repo", "--format", "json");
            Assert.True(exit == 0, text);
            Assert.Equal("Ui/View.cs", DiagramLoader.ParseNode(text)!["importers"]!["records"]![0]!["fact"].Str("from"));
            (exit, text) = Run("check", "repo", "--language", "ts", "--json");
            Assert.Equal(2, exit);
            Assert.Contains("extract/adapter-unavailable", text);
            return 0;
        });
}
