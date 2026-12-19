# PORT-038, round 2 (implementation), decisions

Mistral Vibe, 13 minutes. BLOCKING 0, SHOULD-FIX 3, ACCEPTED-RISK 4.

1. **No time limit on the git queries: named, not fixed.** `GitRunner` has none anywhere in the port, so `prepare` waits for the same git
   before a question is asked. Line in `docs/deviations.md`.
2. **A location without `endLine` crashes `--verify`: fixed.** Only a hand-edited task file has one; it is now `changed`, as upstream.
3. **No case repeats a finding id: accepted.** New case `change/repeated-finding`.
4. **`--entry` with backslashes: kept and named.** Upstream finds no facts for `app\Store.cs`, which is what a Windows shell completes. The
   end-to-end test in `CodeAnalysisCSharpTests` asks that way.
5. **`--out` can overwrite an analysis file outside question mode: dismissed.** The same as upstream, so not a deviation.
6. **A call in an attribute argument gets the method as its caller: dismissed.** Attribute arguments are constants; C# allows no call there
   (`nameof` is not recorded).
7. **Binding in parallel over one compilation: dismissed.** A Roslyn compilation is immutable and made for concurrent use; its own
   analyzers run that way.

The two small remarks on `function-analysis.md` (where `status` is, no `--function` for an interface method) are worked in.
