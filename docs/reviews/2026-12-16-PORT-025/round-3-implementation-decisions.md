# PORT-025 round 3 (final implementation review, Fable subagent): decisions

- **Reviewer:** Fable subagent, in session. It ran after round 2 and its prompt said not to repeat Vibe's reasoning.
- **Run:** about 23.5 minutes, 87 tool calls, not metered.
- **Counts:** B 1 / S 0 / A 0, reported. Settled as 0 taken, 1 parked on a card.
- **Method:** differential testing of 7,470 generated and mutated dataflow inputs. Each ran through upstream (the CLI
  path, or one compile with the verifier at `discoverFixes: false`) and through the port.
  - 27 differences: 22 are the stated dictionary-wrap deviation, 5 are F1.
  - Coverage over the bypass search:
    - 638 candidates, 265 adopted;
    - threshold rejections width 5, height 2, stretch 2, budget 6;
    - 1,285 stage-row calls;
    - the spread fallback accepted about 67 times and rejected 16 times.
- **The report** came back as the agent's hand-back (not a file). Its scratch harness and findings are in
  `C:\Users\marti\AppData\Local\Temp\claude\s\873902888032\scratchpad\c7\fable\`; the minimal inputs and the fix are
  copied to `.superpowers/sdd/2026-12-16-port025/` (git-ignored).

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1 `Js.Sort` (stable `OrderBy`) orders a NaN comparator result differently from V8 (run detection and binary insertion under 32 elements). A dataflow node with `row` 6 (schema-valid, since `row` has no maximum) gives NaN in `automaticPortSpread` (`geometry.mjs:1751-1758`; `Geometry.cs` around :1815). Both sides reject with the same leading diagnostics; the trailing `composition/label-route-clearance` ones differ | PARKED on PORT-035 (CARD-3592, Backlog) | This family was already accepted as a risk in PORT-023 R4-1 (ERD, an entity with no position). It is fails-late: the input is rejected either way, and only the diagnostics after the first differ. The park-contrived rule applies. PORT-035 is the umbrella card: port V8's sort under 32 elements into `Js.Sort`, with Fable's patch (`patch4.py`) and the full suites, since every renderer sorts through it | `Js.cs:174-181` |
| Dictionary wrap: 22 differences on Han flow labels that wrap (数据同步/与校验 against 数据同/步与校验) | Not a finding | The stated deviation (`JsText.cs:23`). Noted on WB-001 (CARD-3587): it reaches any wrapping Han label, not only the pinned row | WB-001 |

Not fully read by Fable: the tail of the `JointLabelRouting.cs` diff, `LabelCapacity.cs`, and the body of
`DataflowModelRecorder.cs`. These are covered by the differential runs and by Vibe's round 2, focus point 6.
