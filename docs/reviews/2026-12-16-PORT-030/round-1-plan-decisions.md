# PORT-030 round 1 (plan): decisions

- Reviewer: Mistral Vibe 3.1.4, session `227e5512-1027-26a6-def2-6ee7268a8cd7`.
- Wall time: 10.8 minutes, 54 steps.
- Tokens: 5,307,523 input (5,138,944 cached), 52,484 output. Cost: not priced by the tool.
- Counts: 0/4/1. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 item 31 delivery evidence has no owner between E and F | TAKEN-DIFFERENTLY | Verified: the port builds `explainer.preparedSha256` in `Cli/Commands/Deliver.cs:206` already, and upstream's `explainerDeliveryEvidence` (`prepare.mjs:209`) is called only from `bin/`. Task F owns it, in the Cli, from the bundle; E adds no API for it. | plan, "Changes after the plan review" 1 |
| 2 reserved `colophon-star-tip` has no owner and must use the raw meta value | TAKEN | Verified `validate.mjs:81` (`document.meta?.feedback_links!==false`); `ExplainerValidator.cs:137` has no such condition. Task B owns it, on the raw value, not on the seam. | plan, change 2 |
| 3 decision-8 tests have no file | TAKEN | Task C puts them in `tests/Archify.Net.Core.Tests/UpstreamDefaults.cs` beside `FeedbackLinksDefaultTests`; B alone edits `ExplainerParityTests.cs` in wave 1. | plan, change 3 |
| 4 decision 2's ported list omits asset / source binding | TAKEN | `check.mjs:2085-2157` read; the list was meant as examples. It now says the whole of `checkExplainerHtml` is ported apart from the named skips. | plan, change 4 |
| 5 lone CR line counting | TAKEN (one line) | Cheap to state: the scanner counts `\r\n`, `\r` and `\n` as one break each, on the raw source. | plan, change 5 |
