# PORT-027 round 2 (implementation): decisions

- **Reviewer:** Mistral Vibe (mistral-large-4-0), session `f9c3b480-c572-c5a2-26b1-3f6e2b17eb79`.
- **Run:** wall time 7.9 minutes, 34 steps. Input 1,916,590 tokens (1,818,624 of them cached), output 36,569.
  Cost: not priced by the tool.
- **Scope:** diff `ddec50d..59c20c4 -- src tests`, realistic input only (pragmatic mode, Martin 2026-12-16).
- **Counts:** B 0 / S 0 / A 1. Nothing to change.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| A1 the class report's `routedOverlapProbes` / `boxSeparationPairs` are a constant 0 | ACCEPTED-RISK, noted on PORT-032 | `--layout-json` never runs the probes upstream either (0/0, byte-identical); only `--with-layout` on a class input whose render runs repair probes could differ, which is the C14 repair gap | `ClassRenderer.cs`, `ponytail: C14` |

No Fable final review (Martin 2026-12-16: token budget).
