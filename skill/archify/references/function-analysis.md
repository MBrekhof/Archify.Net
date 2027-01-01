# Explain a function or feature

Use this workflow when the user asks what a C# function or feature does, how its inputs reach its outputs, who calls it, or whether it
needs improvement. It takes a question and an entry file, with an optional function; a finding is not required.

```
archify code-analysis check <repo-root> --out <analysis-dir>
archify code-analysis task <analysis-dir> --question "What does saving do?" --entry src/Store.cs --function "Store.Save(Order)" --root <repo-root> --format json
```

`check` exits with `1` when it has findings at or above its gate; the directory is complete then too. `--entry` is relative to
`<repo-root>`. `--function` takes a name, or a qualname from `raw-facts.json` when the name is not unique; without it the whole file is
the subject. Supported are C# and the saved facts of a language Archify.Net does not know itself (not `ts`, `py`, `java`, `kotlin`, `go`, `rust`, `c`, `cpp`). Comparing two checkouts in one command (upstream's `--base-root`) is not
available: ask the question on each checkout and compare with `git diff`.

1. **Scope.** Record the question, the entry and what is out of scope. For a code change, pin the revisions of both sides and keep the
   author's stated intent apart from what the source shows. The brief is an orientation, not the analysis.
2. **Locate.** Read the entry from the current source. Use the recorded range only when `entry.factsStatus` is `valid` and
   `entry.parseErrors` is empty; otherwise run `check --out` again first. The command then exits with `1`.
3. **Trace.** Follow the path the question needs: callers, inputs, branches, helpers, configuration, outputs.
   - `calls` lists the method calls in the selected range with the declaration each binds to, `callers` the calls bound to the selected
     function (or to anything in the file), `importers` the files that refer to this one, `imports` each type the file refers to, once.
   - Every list holds 40 records at most: compare `total`, `included` and `omitted`, and read the rest in `raw-facts.json` (`factIndex`).
   - Use a location only when the `status` of its `navigation` or `targetNavigation` is `valid`. The source of the others has changed.
   - `coverage` other than `available` means unknown, not zero.
   - `csharp-bodyless-method` is a call through an interface or an abstract method. The implementations are not listed: search for them.
     For the callers of an implementing method, ask about the interface's file too, without `--function`. A virtual call names the declared method, not an
     override.
   - Constructors, operators, property accessors and methods passed without calling them are not recorded. A call that involves a NuGet
     type can stay unresolved (`csharp-unbound`, `csharp-ambiguous`). Calls from Razor and XAML, by reflection or through dependency
     injection are not seen. Search the source before saying that nothing calls a method.
4. **Check.** Pick the few claims that matter, write down the expected outcome, then run a bounded probe or the project's tests. Read the
   files again before delivering if they may have changed.
5. **Deliver.** Write the analysis with source links: what it is responsible for, inputs and outputs, main flow, key dependencies,
   failure exits, and what stayed unknown. Keep what the tool recorded, what you conclude and what you saw running apart. Propose a change
   only for an observed problem, with the smallest fix and a way to check it; otherwise say that none is needed. Explaining code does not
   authorize changing it.
