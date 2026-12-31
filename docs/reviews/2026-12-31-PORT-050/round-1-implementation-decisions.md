# PORT-050, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`), session `83895894-dfa6-457e-bde0-3e44511cc7a0`, 8.8 minutes, one run. Tokens: 416,542 input, 4,097,902
cache read, 60,168 output. Cost: not priced by the tool. BLOCKING 0, SHOULD-FIX 6, ACCEPTED-RISK 1.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The return-link check always passes | TAKEN | `overview` is in upstream's template. The check now reads the button's tag, the timeline exemption is gone and the citation's file is checked. | `tools/capture-fixtures.mjs` |
| 2 A fault in a seed's setup becomes a golden | TAKEN | Only `replaceOnce` and the draft comparison ended the run. Now everything before the call under test does. Both oracles run again: the 2,208 goldens are unchanged, so none held such an error. | `tools/explainer-seeds/run.mjs` |
| 3 `src\router.js` in the explainer goldens | DEFERRED to PORT-066 | It is upstream's output on Windows, and the card already asks whether the port follows it or fixes it. The seed's edit text (`check.json`) changes with that choice; the card says so. | CARD-3809 |
| 4 No self-message that renders; three moved seeds lost their branch | TAKEN, wider | The cause is general: the seed pick counted a function as covered when only a failing document reached it, and a failing document leaves no drawing. Measured again over all types: 32 functions were in that position although a rendering document reaches them. Eleven seeds from upstream's test suite cover them, self-messages in both directions included. The README named two functions as unreachable that slow documents do reach; corrected. The 11 new rows are red, as they should be. For `simplify-accepted` and `spread-rejected-verifier` no replacement is known: listed under "Not covered". `compact1` is still reached by `first-draft.joint-label-routing`. | `tools/v350-seeds/` |
| 5 `DispatchTests` expects the old end of the usage text | TAKEN | Hidden behind the assertion before it. | `DispatchTests.cs` |
| 6 Red list: grid and auto rows under C7, a test over all types under C8 | TAKEN | The rows print a shortened path, so the classifier took the default. `Validate_passes_every_architecture_target…` runs over every type: now under PORT-065, which depends on all renderer cards. | `red-list.md`, cards |
| 7 The capture runs on Windows only and names one browser build | ACCEPTED | The fixtures are minted on this machine only; the pin is deliberate. | none |
