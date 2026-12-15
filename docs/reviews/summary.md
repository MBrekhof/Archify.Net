# External review summary

One row per card whose reviews ended. B/S/A = BLOCKING / SHOULD-FIX / ACCEPTED-RISK. The process is in
`~/.claude/docs/external-review.md`; each card's prompts, outputs and decisions are in its folder here.

| Card | Rounds | Findings per round (B/S/A) | Taken | Rejected | Wall time | Tokens | Blind round found anything | Most valuable catch |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| UPSTREAM-002 | 2 implementation (Mistral Vibe) | 0/1/0, 0/0/3 | 1 (3 accepted as risk, 2 of them parked on PORT-015) | 0 | 18.8 min | 3,372,027 (3,069,440 of the input cached) | no blind round (not a security card) | A drive root as the artifact still crashed inside the new catch, where upstream returns a receipt. |
| PORT-013 | 1 implementation (Mistral Vibe) | 0/0/1 | 0 (1 accepted as risk) | 0 | 18.5 min | 2,674,937 (2,522,112 of the input cached) | no blind round (not a security card) | Confirmed independently that the P1 dismissal holds (both sides build temp paths from the unresolved temp variable) and caught a wrong character count in the prompt. |
| PORT-014 | 1 plan, 2 implementation (Mistral Vibe), 3 implementation (Fable subagent, not anchored on round 2) | 2/8/1, 0/0/1, 0/4/0 | 15 (1 accepted as risk) | 0 | 24.6 min Vibe; Fable not timed | 20,193,751 Vibe (19,479,040 of the input cached); Fable not metered | no blind round (not a security card) | The plan round moved class relationships behind the architecture router (C5) and put the non-auto callers of the auto-layout files into C4. The Fable round found a v3.2.0 architecture fault receipt that kept a test green and four new fixtures no test read. |
