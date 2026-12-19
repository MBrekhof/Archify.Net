# PORT-043, round 1 (plan): decisions

Reviewer: Mistral Vibe, 10.3 minutes, 1 blocking / 7 should-fix / 3 accepted risk. Output: `round-1-plan-out.md`.

| # | Finding | Decision |
|---|---|---|
| 1 | `internal-leak` advises an entry file, which C# does not have | Taken. The rule is off for `csharp` and declared languages, as upstream has it for Java, C and C++. Changes chain decision 8; in `docs/deviations.md`. |
| 2 | One compilation merges projects: duplicate names, leaked global usings | No per-project compilations. Measured on five repositories (134 to 1026 files): 0 to 10 ambiguous or unbound in-tree references each, against 737 to 17,631 resolved. Named as a limitation. |
| 3 | `using static` and aliases not covered | Covered in the code: the directive itself is the dependency. Tested. |
| 4 | Generic and reduced extension symbols need unwrapping | Covered in the code (`OriginalDefinition`, `ReducedFrom`). An extension call whose receiver is a NuGet type may stay unbound: named as a limitation. |
| 5 | `build/` and `dist/` are excluded by default | No change: upstream's default list, whose digest is in the output. Named in `docs/deviations.md`; a custom `exclude` reads them. |
| 6 | A folder called `Tests` counts as source | Taken: `**/{Test,Tests}/**`. Tested. |
| 7 | The plan does not spell out the whole document shape | Covered in the code; the schema check runs on every extraction. |
| 8 | `&&=` and `\|\|=` missing from complexity | Wrong: C# has no such operators. `??=` is counted. |
| 9 | Two classes that refer to each other fail the default gate | Accepted: upstream's Java behaviour. Named in `docs/deviations.md`. |
| 10 | `var`, `new()`, NuGet types, generators and Razor are not seen | Accepted, named. |
| 11 | Accessor names not defined | Covered in the code: `Type.Property.get`. Tested. |

Found while measuring, not by the review: NUnit's `[Test]` counted as a reference to a class `Test` of the tree (721 times in one repository);
fixed and tested. File-based apps (`#:package`) are parsed.
