using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// archify 3.5.0 explainer/revision.mjs (the authored-content identity) and explainer/page-bundle.mjs (the page's packed native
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

    /// <summary>computeExplainerRevision (revision.mjs:5-21) over {document, sourceText, source, preparedSources, preparedDiagrams,
    /// dependencies}, a prepared bundle being one such object. A trimmed page has no draft, only its hash in `source`.</summary>
    public static string Revision(JsonObject args) =>
        Revision(args["document"], args.Str("sourceText"), args.Obj("preparedSources"), args.Obj("preparedDiagrams"), args["dependencies"],
            (args["source"] as JsonObject).Str("sha256"));

    internal static string Revision(JsonNode? document, string? sourceText, JsonObject? preparedSources, JsonObject? preparedDiagrams, JsonNode? dependencies,
        string? sourceSha256 = null)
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
            ["version"] = 1, ["sourceSha256"] = sourceSha256 ?? Hash(sourceText ?? Js.Stringify(document)), ["documentSha256"] = Hash(Js.Stringify(Stable(document))),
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
    internal const string ExportOmitSelector = "dialog,#toast,.skip-link,.tools,.ask-button,.ask-floating,.walk-bar,.walk-start,.interactive,.diagram-fit-status,.source-card,[data-archify-update-notice],[data-archify-update-notice-style],[data-follow-up-ui]";

    /// <summary>EXPLAINER_READER_CHUNK_NAMES (page-bundle.mjs): the parts of the reader a page takes only when it needs them, in page
    /// order.</summary>
    internal static readonly string[] ReaderChunkNames = ["export", "viewer", "walks", "follow-ups", "sources"];

    static string Script(string name) => Resources.Text(name).Replace("\r\n", "\n").Replace('\r', '\n');
    static readonly Lazy<string> CoreReaderJs = new(() => Script("explainer/reader.js"));
    static readonly Lazy<Dictionary<string, string>> ReaderChunks = new(() => ReaderChunkNames.ToDictionary(name => name, name => Script($"explainer/chunks/chunk-{name}.js")));

    /// <summary>renderExplainerReaderScripts (page-bundle.mjs): the core reader, which starts with the names of the chunks that follow
    /// it (and with the export contract when `export` is one of them), then one script per chunk.</summary>
    internal static string ReaderScripts(IReadOnlyList<string> chunks) =>
        "<script id=\"explainer-reader\">" + (chunks.Contains("export") ? $"const ARCHIFY_EXPORT_CONTRACT={{\"omitSelector\":\"{ExportOmitSelector}\"}};\n" : "")
        + $"const ARCHIFY_READER_CHUNKS=[{string.Join(',', chunks.Select(name => $"\"{name}\""))}];\n{CoreReaderJs.Value}</script>"
        + string.Concat(chunks.Select(name => $"<script data-explainer-chunk=\"{name}\">{ReaderChunks.Value[name]}</script>"));

    /// <summary>explainerLocaleKey (page-bundle.mjs): the language of the page controls, "en", "zh" or "zh-TW".</summary>
    internal static string LocaleKey(string? locale)
    {
        var tag = Js.ToLowerCase(Js.Trim(locale ?? ""));
        return tag is "zh-tw" or "zh-hant" or "zh-hk" or "zh-mo" || tag.StartsWith("zh-hant-", StringComparison.Ordinal) ? "zh-TW"
            : tag.StartsWith("zh", StringComparison.Ordinal) ? "zh" : "en";
    }

    /// <summary>EXPLAINER_READER_WORDS (page-bundle.mjs) as JSON.stringify prints them. `feedback` is always there,
    /// whatever the colophon shows.</summary>
    internal static string ReaderWords(string localeKey) => localeKey switch { "en" => ReaderWordsEn, "zh-TW" => ReaderWordsZhTw, _ => ReaderWordsZh };
    internal const string ReaderWordsEn = """{"answer":"Answer","feedback":{"trigger":"Feedback","issue":"Open an issue","issueHint":"Bug report or suggestion","email":"Send email","copyEmail":"Copy email address","starPrompt":"If Archify helped you","star":"Star","starLabel":"Star Archify on GitHub","starTitle":"Support Archify on GitHub","starBody":"Every star helps us keep building and sharing it openly."},"answerMark":"A","scope":"Applies to","sources":"Sources","print":"Print / PDF","image":"Long image","imageHints":["Sharpest","Smallest","Opens anywhere"],"export":"Export","style":"Style","styles":{"clean":"Clean","editorial":"Editorial","product":"Product","swiss":"Swiss"},"auto":"System","light":"Light","dark":"Dark","typical":"Typical value","explore":"Open interactive view","exploreTitle":"Zoom, find nodes, trace paths, upstream and downstream, export images or motion","close":"Close","loading":"Opening diagram…","graph":"Diagram structure","changes":"Structure changes","added":"Added","removed":"Removed","modified":"Modified","copy":"Copy","copied":"Copied","walk":"Step through","walkMessages":"Play messages","walkFlow":"Walk the flow","prev":"Back","next":"Next","end":"Done","ask":"Ask","askQuote":"Ask about this","askPlaceholder":"What is unclear, or what should this part cover?","askCopy":"Copy question","askCopied":"Copied. Paste it to your agent.","askCancel":"Cancel","askChips":["I do not follow this part","Go deeper","Give an example","What is this based on?"],"askPage":"Page","askFile":"File","askWhere":"Where","askQuoteLabel":"Quote","askQuestion":"Question","askNote":"Copies the page, the panel and its ID, so your agent can revise just this part.","askPatch":"Revise only this panel with Archify panel replacement (patch explainer), keeping its ID.","messages":{"diagramScroll":"Scroll the diagram sideways, or focus it and use the arrow keys. Open the interactive view for the full diagram.","diagramTooSmall":"This diagram cannot fit this page width with readable text. Open the interactive view to inspect it.","diagramTargetUnavailable":"Diagram target unavailable.","diagramOpenFailed":"This diagram could not be opened.","locationChanged":"Original text location changed","temporaryStorage":"This page only. Lost on reload or close.","noFollowUps":"No saved follow-ups.","followUpConflict":"Changed in another tab.","followUpDeleted":"Follow-up deleted.","followUpDeleteFailed":"Could not delete.","emptyQuestion":"Enter a question.","followUpSaved":"Follow-up saved.","draftConflict":"Changed in another tab. Draft kept.","draftSaveFailed":"Could not save. Draft kept.","snippetCopyFailed":"Copy failed. Select the code and copy it manually.","sourceDetails":"Source details","readParagraph":"Read this paragraph","sourcePinned":"Pinned at","openSource":"Open source","exportSubstituted":"This browser cannot save {0}; saved as PNG.","exportFailed":"This browser cannot export the page as an image. Use Print / PDF instead.","panelTitle":"Panel {0} · {1}","followUpCopiedOne":"Copied {0} follow-up.","followUpsCopied":"Copied {0} follow-ups.","patchPanels":"Use Archify panel replacement (patch explainer), keeping numbered panel IDs."},"tagline":"Turn anything you want to understand, plan, or share into an interactive visual."}""";
    internal const string ReaderWordsZh = """{"answer":"结论","feedback":{"trigger":"反馈","issue":"提交 Issue","issueHint":"反馈问题或功能建议","email":"发邮件反馈","copyEmail":"复制邮箱地址","starPrompt":"如果 Archify 帮到了你","star":"点个 Star","starLabel":"在 GitHub 给 Archify 点 Star","starTitle":"在 GitHub 支持 Archify","starBody":"你的每一颗 Star，都是我们持续开源打磨的最大动力。"},"answerMark":"答","scope":"适用于","sources":"来源","print":"打印 / PDF","image":"长图","imageHints":["最清晰","体积最小","兼容最好"],"export":"导出","style":"样式","styles":{"clean":"简洁","editorial":"杂志","product":"产品","swiss":"网格"},"auto":"系统","light":"浅色","dark":"深色","typical":"典型值","explore":"打开交互图","exploreTitle":"缩放、搜索节点、追踪路径和上下游，导出图片或动画","close":"关闭","loading":"正在打开交互图…","graph":"图的结构","changes":"结构改动","added":"新增","removed":"删除","modified":"修改","copy":"复制","copied":"已复制","walk":"逐步看","walkMessages":"逐条看消息","walkFlow":"沿流程看","prev":"上一步","next":"下一步","end":"结束","ask":"追问","askQuote":"追问这段","askPlaceholder":"哪里没看懂，或者希望这块补充什么？","askCopy":"复制追问","askCopied":"已复制，粘贴给 agent 即可","askCancel":"取消","askChips":["没看懂这块","展开讲讲","举个例子","依据是什么？"],"askPage":"页面","askFile":"文件","askWhere":"位置","askQuoteLabel":"引用","askQuestion":"问题","askNote":"会一并复制页面、面板位置和 ID，agent 可以只改这一块。","askPatch":"请用 Archify 的面板替换（patch explainer）只更新这个面板，保留它的 ID。","messages":{"diagramScroll":"左右滑动查看图表；也可聚焦图框后按方向键。打开交互图可查看全图。","diagramTooSmall":"此图在当前页宽下放不下且文字会太小，请打开交互图查看。","diagramTargetUnavailable":"图中目标不可用。","diagramOpenFailed":"无法打开此交互图。","locationChanged":"原文位置已变化","temporaryStorage":"仅暂存在本页，刷新或关闭会丢失。","noFollowUps":"还没有保存的追问。","followUpConflict":"追问已在其他标签页更改。","followUpDeleted":"已删除追问。","followUpDeleteFailed":"无法删除。","emptyQuestion":"请输入问题。","followUpSaved":"已保存追问。","draftConflict":"这条追问已在其他标签页更改，已保留草稿。","draftSaveFailed":"无法保存，已保留输入。","snippetCopyFailed":"复制失败，请选中代码后手动复制。","sourceDetails":"来源详情","readParagraph":"阅读这段","sourcePinned":"固定在","openSource":"打开原文","exportSubstituted":"当前浏览器不支持导出 {0}，已改存为 PNG。","exportFailed":"当前浏览器无法导出长图，请用{0}。","panelTitle":"面板 {0} · {1}","followUpCopiedOne":"已复制 {0} 条追问。","followUpsCopied":"已复制 {0} 条追问。","patchPanels":"需要修改编号面板时，请用 Archify 的面板替换（patch explainer），保留这些面板的 ID。"},"tagline":"把你想理解、规划或分享的事，变成可以互动的可视化作品。"}""";
    internal const string ReaderWordsZhTw = """{"answer":"結論","feedback":{"trigger":"回饋","issue":"提交 Issue","issueHint":"回報問題或功能建議","email":"寄信回饋","copyEmail":"複製信箱地址","starPrompt":"如果 Archify 幫到了你","star":"按個 Star","starLabel":"在 GitHub 給 Archify 按 Star","starTitle":"在 GitHub 支持 Archify","starBody":"你的每一顆 Star，都是我們持續開源打磨的最大動力。"},"answerMark":"答","scope":"適用於","sources":"來源","print":"列印 / PDF","image":"長圖","imageHints":["最清晰","體積最小","相容最好"],"export":"匯出","style":"樣式","styles":{"clean":"簡潔","editorial":"雜誌","product":"產品","swiss":"網格"},"auto":"系統","light":"淺色","dark":"深色","typical":"典型值","explore":"開啟互動圖","exploreTitle":"縮放、搜尋節點、追蹤路徑和上下游，匯出圖片或動畫","close":"關閉","loading":"正在開啟互動圖…","graph":"圖的結構","changes":"結構變更","added":"新增","removed":"刪除","modified":"修改","copy":"複製","copied":"已複製","walk":"逐步看","walkMessages":"逐條看訊息","walkFlow":"沿流程看","prev":"上一步","next":"下一步","end":"結束","ask":"追問","askQuote":"追問這段","askPlaceholder":"哪裡沒看懂，或者希望這塊補充什麼？","askCopy":"複製追問","askCopied":"已複製，貼給 agent 即可","askCancel":"取消","askChips":["沒看懂這塊","展開講講","舉個例子","依據是什麼？"],"askPage":"頁面","askFile":"檔案","askWhere":"位置","askQuoteLabel":"引用","askQuestion":"問題","askNote":"會一併複製頁面、面板位置和 ID，agent 可以只改這一塊。","askPatch":"請用 Archify 的面板替換（patch explainer）只更新這個面板，保留它的 ID。","messages":{"diagramScroll":"左右滑動檢視圖表；也可聚焦圖框後按方向鍵。開啟互動圖可檢視全圖。","diagramTooSmall":"此圖在目前頁寬下放不下且文字會太小，請開啟互動圖檢視。","diagramTargetUnavailable":"圖中目標無法使用。","diagramOpenFailed":"無法開啟此互動圖。","locationChanged":"原文位置已變化","temporaryStorage":"僅暫存在本頁，重新整理或關閉會遺失。","noFollowUps":"還沒有儲存的追問。","followUpConflict":"追問已在其他分頁變更。","followUpDeleted":"已刪除追問。","followUpDeleteFailed":"無法刪除。","emptyQuestion":"請輸入問題。","followUpSaved":"已儲存追問。","draftConflict":"這條追問已在其他分頁變更，已保留草稿。","draftSaveFailed":"無法儲存，已保留輸入。","snippetCopyFailed":"複製失敗，請選取程式碼後手動複製。","sourceDetails":"來源詳情","readParagraph":"閱讀這段","sourcePinned":"固定於","openSource":"開啟原文","exportSubstituted":"目前瀏覽器不支援匯出 {0}，已改存為 PNG。","exportFailed":"目前瀏覽器無法匯出長圖，請改用{0}。","panelTitle":"面板 {0} · {1}","followUpCopiedOne":"已複製 {0} 條追問。","followUpsCopied":"已複製 {0} 條追問。","patchPanels":"需要修改編號面板時，請用 Archify 的面板替換（patch explainer），保留這些面板的 ID。"},"tagline":"把你想理解、規劃或分享的事，變成可以互動的視覺化作品。"}""";
}
