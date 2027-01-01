using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// extract/shared/files.mjs listFiles and extract/index.mjs otherLanguageFiles with each adapter's countSources: with --facts the
// port still reports the source files of languages the facts do not cover, from the tree at <repo-root>.
public static partial class SourceInventory
{
    static readonly HashSet<string> AlwaysSkip = new(StringComparer.Ordinal) { ".git", "node_modules" };

    [GeneratedRegex(@"\.(?:[mc]?[jt]s|[jt]sx)\z")] private static partial Regex TsSource();
    [GeneratedRegex(@"\.py\z")] private static partial Regex PySource();
    [GeneratedRegex(@"\.c\z")] private static partial Regex CSource();
    [GeneratedRegex(@"\.(?:cc|cpp|cxx|C)\z")] private static partial Regex CppSource();
    static readonly string[] CppInclude = ["**/*.{c,cc,cpp,cxx,C,h,hh,hpp,hxx,inc,ipp,inl,tcc,tpp,def}"];

    // Sorted repo-relative POSIX paths of included, non-excluded regular files; excluded directories are not entered.
    // ponytail: upstream's collectFiles also re-lstats every path against concurrent change (extract/source-changed); this
    // listing only counts files, so it skips links and special files without that check.
    public static List<string> ListFiles(string root, JsonObject config, IEnumerable<string>? includeOverride = null)
    {
        var include = Glob.Matcher(includeOverride ?? Ca.StringItems(config["include"]));
        var exclude = Glob.Matcher(Ca.StringItems(config["exclude"]));
        var output = new List<string>();
        void Walk(DirectoryInfo dir, string rel)
        {
            foreach (var entry in dir.EnumerateFileSystemInfos())
            {
                if (AlwaysSkip.Contains(entry.Name) || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                var path = rel.Length > 0 ? $"{rel}/{entry.Name}" : entry.Name;
                if (entry is DirectoryInfo sub) { if (!exclude($"{path}/")) Walk(sub, path); continue; }
                if (include(path) && !exclude(path)) output.Add(path);
            }
        }
        Walk(new DirectoryInfo(root), "");
        output.Sort(string.CompareOrdinal);
        return output;
    }

    // extract/cpp/index.mjs cppInclude: the default include list widens to C/C++ inputs; a custom one is kept.
    static IEnumerable<string> CppIncludeFor(JsonObject config)
    {
        var include = Ca.StringItems(config["include"]).ToList();
        var defaults = Ca.StringItems(Config.Defaults()["include"]).ToList();
        return include.SequenceEqual(defaults, StringComparer.Ordinal) ? CppInclude : include;
    }

    // Report source counts for languages outside the selected adapter's coverage (adapter order: ts, py, java, kotlin, go, rust, c, cpp).
    public static JsonArray OtherLanguageFiles(string root, JsonObject config, string selectedId)
    {
        var files = ListFiles(root, config);
        List<string>? cppFiles = null;
        List<string> Cpp() => cppFiles ??= ListFiles(root, config, CppIncludeFor(config));
        (string id, Func<int> count)[] adapters =
        [
            ("ts", () => files.Count(f => TsSource().IsMatch(f))),
            ("py", () => files.Count(f => PySource().IsMatch(f))),
            ("java", () => files.Count(f => f.EndsWith(".java", StringComparison.Ordinal))),
            ("kotlin", () => files.Count(f => f.EndsWith(".kt", StringComparison.Ordinal))),
            ("go", () => files.Count(f => f.EndsWith(".go", StringComparison.Ordinal))),
            ("rust", () => files.Count(f => f.EndsWith(".rs", StringComparison.Ordinal))),
            ("c", () => Cpp().Count(f => CSource().IsMatch(f))),
            ("cpp", () => Cpp().Count(f => CppSource().IsMatch(f))),
        ];
        var result = new JsonArray();
        foreach (var (id, count) in adapters)
        {
            if (id == selectedId || (selectedId == "cpp" && id == "c")) continue;
            var n = count();
            if (n > 0) result.Add(new JsonObject { ["adapter"] = id, ["files"] = n });
        }
        return result;
    }
}
