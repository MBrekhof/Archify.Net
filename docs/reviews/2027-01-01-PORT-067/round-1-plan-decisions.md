# PORT-067, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 11.2 minutes. Tokens: 582,908 input, 7,567,929 cache read, 66,398 output. Cost: not priced by the tool.
BLOCKING 4, SHOULD-FIX 3, ACCEPTED-RISK 1. The code was written while the review ran; every finding was checked against it.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The receipt of `patch` names the revision of the untrimmed bundle | Taken | A real gap: on a page with a chart from a data file the receipt and the page disagreed. | `Patch.cs`, `ExplainerPipeline.DeliveredRevision`; test `Patched_page_does_not_embed_the_temp_draft` |
| 2 `generator` must say 3.5.0 now | Taken | In the code already: the version is read from the native template, not from `Directory.Build.props`. | `ExplainerRender.Generator` |
| 3 The forward slashes break the checks on the corrected goldens | Taken | The check of the core goldens now knows the slash edit. The check in `capture-cli-fixtures.mjs` stays: no CLI draft has a path with a folder, and the capture fails when one is added. | `Fixed_goldens_differ_only_by_the_decided_fixes` |
| 4 Four tests and the showcase pages break | Taken | The tests now state the new behaviour (a second patch needs the draft beside the page: UPSTREAM-028, reproduced on upstream); the pages were rendered again. | `ExplainerCommandTests`, `McpTemplateAndInlineTests`, `showcase/explainer` |
| 5 `data-follow-up-ui` is missing in the export view of the checker | Taken | In the code already. | `ExplainerCheck` |
| 6 Do not sort the folder listing | Taken | In the code already: the order of the file system, names compared with case. | `ExplainerPatch.RecoverDraft` |
| 7 Fields and limits of the keyboard walk | Taken | In the code already; a test with a fake browser covers the four ways a walk ends. | `ExplainerBrowser.KeyboardTraversalAsync`, `Keyboard_walk_passes_stops_without_a_control` |
| 8 A page written into `C:\Users` or `C:\` keeps the user name; an iframe ends the walk early | Parked | Nobody delivers a page there, and explainers have no iframes. As upstream. | |
