using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// archify 3.3.5 explainer/revision.mjs (the authored-content identity) and explainer/page-bundle.mjs (the page's packed native
// children).
internal static class ExplainerBundle
{
    internal static string Hash(string text) => ExplainerSources.Sha256(Encoding.UTF8.GetBytes(text));   // a lone surrogate as EF BF BD

    // createHash().update(value) on a value that is not a string: Node's ERR_INVALID_ARG_TYPE TypeError (an undefined child html).
    static string HashOf(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? Hash(s)
        : throw new ArgumentException("The \"data\" argument must be of type string or an instance of Buffer, TypedArray, or DataView. Received undefined");

    /// <summary>stable (revision.mjs:10): object keys sorted by UTF-16 code units, recursively. Object.fromEntries then lists
    /// array-index keys first, ascending, as V8 orders any object.</summary>
    internal static JsonNode? Stable(JsonNode? value) => value switch
    {
        JsonArray a => new JsonArray([.. a.Select(Stable)]),
        JsonObject o => new JsonObject(o.Where(kv => ExplainerCharts.IsArrayIndex(kv.Key)).OrderBy(kv => uint.Parse(kv.Key))
            .Concat(o.Where(kv => !ExplainerCharts.IsArrayIndex(kv.Key)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            .Select(kv => KeyValuePair.Create(kv.Key, Stable(kv.Value)))),
        _ => value?.DeepClone(),
    };

    static void Copy(JsonObject to, JsonNode? from, params string[] keys)
    {
        if (from is not JsonObject source) return;
        foreach (var key in keys) if (source.TryGetPropertyValue(key, out var value)) to[key] = value?.DeepClone();
    }

    /// <summary>computeExplainerRevision (revision.mjs:5-20) over {document, sourceText, preparedSources, preparedDiagrams,
    /// dependencies}, a prepared bundle being one such object.</summary>
    public static string Revision(JsonObject args) =>
        Revision(args["document"], args.Str("sourceText"), args.Obj("preparedSources"), args.Obj("preparedDiagrams"), args["dependencies"]);

    internal static string Revision(JsonNode? document, string? sourceText, JsonObject? preparedSources, JsonObject? preparedDiagrams, JsonNode? dependencies)
    {
        preparedSources ??= [];
        preparedDiagrams ??= [];
        var sources = (preparedSources["sources"].Truthy() ? preparedSources["sources"] : preparedSources) as JsonObject ?? [];
        var assets = (preparedSources["assets"].Truthy() ? preparedSources["assets"] : null) as JsonObject ?? [];
        var diagrams = (preparedDiagrams["diagrams"].Truthy() ? preparedDiagrams["diagrams"] : preparedDiagrams) as JsonObject ?? [];
        var entries = dependencies.Truthy() ? dependencies.AsArrayOrEmpty()
            : preparedSources["dependencies"].AsArrayOrEmpty().Concat(preparedDiagrams["dependencies"].AsArrayOrEmpty());
        var identities = entries.Select(entry => { var identity = new JsonObject(); Copy(identity, entry, "kind", "id", "sha256", "bytes"); return Stable(identity); }).ToList();
        Js.Sort(identities, (a, b) => string.CompareOrdinal(Js.Stringify(a), Js.Stringify(b)));
        var sourceIdentities = new JsonObject();
        foreach (var (id, source) in sources)
        {
            var identity = new JsonObject();
            Copy(identity, source, "title", "url", "path", "lines", "revision");
            if (source?["text"] is JsonValue text && text.TryGetValue<string>(out var s)) identity["textSha256"] = Hash(s);
            sourceIdentities[id] = identity;
        }
        var children = new JsonObject();
        foreach (var (id, child) in diagrams)
            children[id] = new JsonObject
            {
                ["htmlSha256"] = HashOf(child?["html"]),
                ["specSha256"] = Hash(Js.Stringify(Stable(child?["spec"].Truthy() == true ? child["spec"] : new JsonObject()))),
            };
        var assetIdentities = new JsonObject();
        foreach (var (id, asset) in assets)
        {
            var identity = new JsonObject();
            Copy(identity, asset, "sha256");
            identity["dataSha256"] = asset?["dataUrl"].Truthy() == true ? HashOf(asset["dataUrl"]) : Hash("");
            Copy(identity, asset, "mime", "bytes");
            assetIdentities[id] = identity;
        }
        var resourceIdentity = new JsonObject
        {
            ["version"] = 1, ["sourceSha256"] = Hash(sourceText ?? Js.Stringify(document)), ["documentSha256"] = Hash(Js.Stringify(Stable(document))),
            ["dependencies"] = new JsonArray([.. identities]), ["sources"] = sourceIdentities, ["children"] = children, ["assets"] = assetIdentities,
        };
        return Hash(Js.Stringify(Stable(resourceIdentity)));
    }

    /// <summary>The prepared bundle's digest (prepare.mjs:14): sha256 of the bundle without its digest.</summary>
    public static string Digest(JsonObject bundle) => ExplainerPrepare.Digest(bundle);

    // swap (page-bundle.mjs:6-11): each native child's `from` string becomes `to`, converted, at the same key position.
    static JsonObject Swap(JsonObject bundle, string from, string to, Func<string, string> convert)
    {
        var copy = bundle.DeepClone().AsObject();
        if (copy["preparedDiagrams"]?["diagrams"] is not JsonObject diagrams) return copy;
        foreach (var (id, node) in diagrams.ToList())
        {
            if (node is not JsonObject child || child[from] is not JsonValue v || !v.TryGetValue<string>(out var value)) continue;
            var swapped = new JsonObject();
            foreach (var (key, entry) in child) swapped[key == from ? to : key] = key == from ? convert(value) : entry?.DeepClone();   // fromEntries: a later duplicate wins in place
            diagrams[id] = swapped;
        }
        return copy;
    }

    // replaceKey (page-bundle.mjs:20): `from` renamed to `to` in place; a null value is JS undefined, which JSON drops.
    static JsonObject ReplaceKey(JsonObject entry, string from, string to, JsonNode? value)
    {
        var copy = new JsonObject();
        foreach (var (key, current) in entry)
            if (key != from) copy[key] = current?.DeepClone();
            else if (value is not null) copy[to] = value.DeepClone();
        return copy;
    }

    const string Contents = "dependencyContents";

    // packDependencies (page-bundle.mjs:22-38): content cited more than once is stored once in `dependencyContents`, keyed by
    // the entry's sha256, and the entry names it with `contentRef`; a page without repeats keeps its bytes.
    static JsonObject PackDependencies(JsonObject bundle)
    {
        if (bundle["dependencies"] is not JsonArray dependencies) return bundle;
        static bool Packable(JsonNode? entry) => entry is JsonObject o && o["contentBase64"] is JsonValue c && c.GetValueKind() == System.Text.Json.JsonValueKind.String
            && o["sha256"] is JsonValue s && s.GetValueKind() == System.Text.Json.JsonValueKind.String && !o.ContainsKey("contentRef");
        static string Key(JsonNode entry) => $"{entry.Str("sha256")}:{entry.Str("contentBase64")}";
        var uses = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in dependencies) if (Packable(entry)) uses[Key(entry!)] = uses.GetValueOrDefault(Key(entry!)) + 1;
        var contents = new JsonObject();
        var packed = new JsonArray();
        foreach (var entry in dependencies)
        {
            // Never merge two different strings under one identity: a corrupt entry keeps its own bytes inline.
            if (!Packable(entry) || uses[Key(entry!)] < 2 || (contents[entry.Str("sha256")!] is { } stored && stored.GetValue<string>() != entry.Str("contentBase64")))
            {
                packed.Add(entry?.DeepClone());
                continue;
            }
            contents[entry.Str("sha256")!] = entry.Str("contentBase64");
            packed.Add(ReplaceKey(entry!.AsObject(), "contentBase64", "contentRef", entry.Str("sha256")));
        }
        if (contents.Count == 0) return bundle;
        bundle["dependencies"] = packed;
        bundle.Remove(Contents);
        bundle[Contents] = contents;
        return bundle;
    }

    // unpackDependencies (page-bundle.mjs:40-49): each `contentRef` restored to `contentBase64` in place.
    static JsonObject UnpackDependencies(JsonObject bundle)
    {
        if (!bundle.TryGetPropertyValue(Contents, out var stored)) return bundle;
        bundle.Remove(Contents);
        var contents = stored as JsonObject ?? [];
        if (bundle["dependencies"] is not JsonArray dependencies) return bundle;
        bundle["dependencies"] = new JsonArray([.. dependencies.Select(entry => entry is JsonObject o && o["contentRef"] is JsonValue r && r.TryGetValue<string>(out var reference)
            ? ReplaceKey(o, "contentRef", "contentBase64", contents[reference] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String ? v : null)
            : entry?.DeepClone())]);
        return bundle;
    }

    /// <summary>packPageBundle (page-bundle.mjs:138): each child's `html` becomes `htmlGzip`, GZip level 6 in base64, then
    /// repeated dependency content is stored once.</summary>
    /// <remarks>UPSTREAM-DEVIATION gzip-stream (Decision 1): .NET's zlib writes a different, equally valid stream from Node's,
    /// so pages are compared by the inflated payload.</remarks>
    public static JsonObject Pack(JsonObject bundle) => PackDependencies(Swap(bundle, "html", "htmlGzip", html =>
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, new ZLibCompressionOptions { CompressionLevel = 6 }, leaveOpen: true)) gzip.Write(Encoding.UTF8.GetBytes(html));
        return Convert.ToBase64String(packed.ToArray());
    }));

    /// <summary>unpackPageBundle: packed and older unpacked pages alike. Throws InvalidDataException on a payload that does not
    /// inflate, FormatException on one that is not base64.</summary>
    public static JsonObject Unpack(JsonObject bundle) => UnpackDependencies(Swap(bundle, "htmlGzip", "html", data =>
    {
        using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(data)), CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        gzip.CopyTo(inflated);
        return Encoding.UTF8.GetString(inflated.ToArray());   // toString('utf8'): invalid bytes as U+FFFD
    }));

    // EXPLAINER_EXPORT_OMIT_SELECTOR (page-bundle.mjs:51-68).
    internal const string ExportOmitSelector = "dialog,#toast,.skip-link,.tools,.ask-button,.ask-floating,.walk-bar,.walk-start,.interactive,.diagram-fit-status,.source-card,[data-archify-update-notice],[data-archify-update-notice-style]";

    /// <summary>EXPLAINER_PACKAGED_READER_JS (page-bundle.mjs:129-136): the export contract, then reader.js with CRLF and CR
    /// folded to LF.</summary>
    internal static readonly Lazy<string> PackagedReaderJs = new(() =>
        $"const ARCHIFY_EXPORT_CONTRACT={{\"omitSelector\":\"{ExportOmitSelector}\"}};\n" + Resources.Text("explainer/reader.js").Replace("\r\n", "\n").Replace('\r', '\n'));

    /// <summary>EXPLAINER_READER_WORDS (page-bundle.mjs:70-127) as JSON.stringify prints them. `feedback` is always there,
    /// whatever the colophon shows.</summary>
    internal const string ReaderWordsEn = """{"answer":"Answer","feedback":{"trigger":"Feedback","issue":"Open an issue","issueHint":"Bug report or suggestion","email":"Send email","copyEmail":"Copy email address","starPrompt":"If Archify helped you","star":"Star","starLabel":"Star Archify on GitHub","starTitle":"Support Archify on GitHub","starBody":"Every star helps us keep building and sharing it openly."},"answerMark":"A","scope":"Applies to","sources":"Sources","print":"Print / PDF","image":"Long image","imageHints":["Sharpest","Smallest","Opens anywhere"],"export":"Export","style":"Style","styles":{"clean":"Clean","editorial":"Editorial","product":"Product","swiss":"Swiss"},"auto":"System","light":"Light","dark":"Dark","typical":"Typical value","explore":"Open interactive view","exploreTitle":"Zoom, find nodes, trace paths, upstream and downstream, export images or motion","close":"Close","loading":"Opening diagram…","graph":"Diagram structure","changes":"Structure changes","added":"Added","removed":"Removed","modified":"Modified","copy":"Copy","copied":"Copied","walk":"Step through","walkMessages":"Play messages","walkFlow":"Walk the flow","prev":"Back","next":"Next","end":"Done","ask":"Ask","askQuote":"Ask about this","askPlaceholder":"What is unclear, or what should this part cover?","askCopy":"Copy question","askCopied":"Copied. Paste it to your agent.","askCancel":"Cancel","askChips":["I do not follow this part","Go deeper","Give an example","What is this based on?"],"askPage":"Page","askFile":"File","askWhere":"Where","askQuoteLabel":"Quote","askQuestion":"Question","askNote":"Copies the page, the panel and its ID, so your agent can revise just this part.","askPatch":"Revise only this panel with Archify panel replacement (patch explainer), keeping its ID.","tagline":"Turn anything you want to understand, plan, or share into an interactive visual."}""";
    internal const string ReaderWordsZh = """{"answer":"结论","feedback":{"trigger":"反馈","issue":"提交 Issue","issueHint":"反馈问题或功能建议","email":"发邮件反馈","copyEmail":"复制邮箱地址","starPrompt":"如果 Archify 帮到了你","star":"点个 Star","starLabel":"在 GitHub 给 Archify 点 Star","starTitle":"在 GitHub 支持 Archify","starBody":"你的每一颗 Star，都是我们持续开源打磨的最大动力。"},"answerMark":"答","scope":"适用于","sources":"来源","print":"打印 / PDF","image":"长图","imageHints":["最清晰","体积最小","兼容最好"],"export":"导出","style":"样式","styles":{"clean":"简洁","editorial":"杂志","product":"产品","swiss":"网格"},"auto":"系统","light":"浅色","dark":"深色","typical":"典型值","explore":"打开交互图","exploreTitle":"缩放、搜索节点、追踪路径和上下游，导出图片或动画","close":"关闭","loading":"正在打开交互图…","graph":"图的结构","changes":"结构改动","added":"新增","removed":"删除","modified":"修改","copy":"复制","copied":"已复制","walk":"逐步看","walkMessages":"逐条看消息","walkFlow":"沿流程看","prev":"上一步","next":"下一步","end":"结束","ask":"追问","askQuote":"追问这段","askPlaceholder":"哪里没看懂，或者希望这块补充什么？","askCopy":"复制追问","askCopied":"已复制，粘贴给 agent 即可","askCancel":"取消","askChips":["没看懂这块","展开讲讲","举个例子","依据是什么？"],"askPage":"页面","askFile":"文件","askWhere":"位置","askQuoteLabel":"引用","askQuestion":"问题","askNote":"会一并复制页面、面板位置和 ID，agent 可以只改这一块。","askPatch":"请用 Archify 的面板替换（patch explainer）只更新这个面板，保留它的 ID。","tagline":"把你想理解、规划或分享的事，变成可以互动的可视化作品。"}""";
}
