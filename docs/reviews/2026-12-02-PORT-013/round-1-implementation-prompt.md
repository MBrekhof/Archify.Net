REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json.

# What is reviewed

Card PORT-013 in the repo C:\Projects\Archify.Net (a C# port of the Node tool archify, pinned to upstream v3.2.0, whose
checkout is C:\projects\archify, skill root C:\projects\archify\archify). Working tree on master, not yet committed, against
master 3a8819d.

- The diff: docs/reviews/2026-12-02-PORT-013/round-1-implementation-diff.patch (all of it, new files included).
- Key files in the live tree:
  - tools/explainer-seeds/README.md (how seeds, goldens and tokens work), run.mjs (the seed runner), fixes.mjs (new)
  - tools/explainer-seeds/validate.json, check.json, prepare.json (one new seed each)
  - tests/goldens/explainer/{validate,check,prepare}/ (the three new goldens; Node v24.12.0 wrote them through run.mjs)
  - tests/Archify.Net.Core.Tests/ExplainerParityTests.cs (KnownDeviations, Matches_node, the new fact
    Image_header_with_high_bit_bytes_is_refused)
  - tools/capture-cli-fixtures.mjs (now imports FIXES)
  - src/Archify.Net.Core/Shared/SchemaValidator.cs and Shared/PortablePath.cs (P4), src/Archify.Net.Core/Explainer/ExplainerSources.cs
    ImageMime (P5), src/Archify.Net.Core/Explainer/ExplainerCheck.cs (the content-revision catch, P12)
  - upstream: archify/explainer/{validate,sources,check,revision,page-bundle}.mjs
  - docs/deviations.md (new entry "Image header with high-bit bytes"), docs/status.md (totals)

# The design

PORT-013 is a parking card of review leftovers from PORT-009 (its items P1 to P23 are in the card text, quoted below where they
matter). The repo owner's rule: contrived-input findings stay parked; test, tooling and documentation minors get done. This change
does four of them:

- P4: "no validate seed reaches the portablePath check on meta.output, because ../answer.html is already caught by the schema's
  not pattern. Find an input that passes the schema but fails portablePath, or show that none exists, and seed it." Input: an
  output segment of 100 CJK characters plus .html (105 code points, under the schema's 256 code-point limit, 305 UTF-8 bytes, over
  validatePortablePath's 255-byte component limit). Seed validate/portable-output-component-bytes.
- P5: "ExplainerSources.ImageMime reads the header as Latin-1, while Node's toString('ascii') clears the high bit. A corrupted
  header with high-bit IHDR/GIF8xa/RIFF/WEBP bytes is accepted by Node and refused by the port. Record it as a deviation." Seed
  prepare/src-image-high-bit-header (a 1x1 PNG with bytes 12-15 OR 0x80), listed as a known deviation; the fact asserts Node's
  golden accepts it as image/png and the port's output equals Node's golden for src-image-not-image (asset-format).
- P12: "the content-revision 'cannot be computed' branch (check.mjs:111) has no seed; reachable only through a resigned bundle
  whose child html is not a string, or a null entry." Seed check/revision-child-html-number: resign adds a child {"html":1}
  beside the real one. A null child was tried and dropped: Node throws a TypeError outside that try (its golden is a thrown row),
  which is the parked non-object-payload family.
- P15: "tools/capture-cli-fixtures.mjs FIXES repeats the Decision 2/3 source edits of tools/explainer-seeds/run.mjs; share one
  table so they cannot drift." Now tools/explainer-seeds/fixes.mjs, imported by both. A scratch script deep-compared the module with
  both tables at HEAD: equal.

Not changed, with the reason (challenge these if you think the reason is wrong):

- P1 (Tokenise matches only Path.GetTempPath, the Node runner also the realpath of the temp root): the port's own temp paths are
  built from Path.GetTempPath() verbatim (ExplainerCheck.cs:289, ExplainerDiagrams.cs:195), so the tokeniser and the producer share
  one spelling. Run: ExplainerParityTests with TEMP and TMP pointing through a junction, 1049/1049 passed. 8.3 names are disabled on
  this volume, so the 8.3 case was not run.
- P20 (the patched-binding mask accepts absolute paths): capture-cli-fixtures.mjs already uses (?:\.\.\\\\)*; the C# side has no
  mask since UPSTREAM-016.
- P16 (maskValue masks native artifact identities too): harmless, native suites pin those bytes; narrowing it means re-minting every
  CLI fixture. Stays parked.
- P2, P3, P13: done earlier. The rest (P6-P11, P14, P17-P19, P21-P23) are contrived inputs and stay parked.

Verification run: every other golden of the validate, check, prepare and shorthand groups re-minted byte-identical with both
oracles (node and fixed); Archify.Net.Core.Tests 6390 passed, 0 failed (was 6387).

This section overrides anything else you read about the intended behaviour.

# Earlier rounds

None; this is round 1.

# Assumption register

This repo has none. Treat every assumption as open.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Every item listed in docs/deviations.md "Known leftovers (PORT-013)" and "Known leftovers (PORT-012)".
- The four upstream examples that fail upstream's own gates (card UPSTREAM-001).
- Contrived-input findings in general: tag them "park" instead of SHOULD-FIX.

# Scope

Do the three seeds reach the branch each claims, are the goldens Node's real output, is the deviation stated accurately, is the
shared FIXES table identical to both old copies, and does anything that ran before (the capture scripts, the parity suite) break.
Not wanted: style, naming, features deferred to later cards.

# Questions

1. For each finding of earlier rounds: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). Is that test real and does it exercise that path? (No earlier rounds: answer "none".)
2. P4: does validate/portable-output-component-bytes pass every schema keyword and fail only in the synthetic portablePath step
   (upstream validate.mjs and the port's SchemaValidator.cs:74-85)? Is the component-too-long reason the one that fires? Is there an
   input class besides "over 255 UTF-8 bytes or UTF-16 units under 256 code points" that also passes the schema and fails
   portablePath, which the seed misses?
3. P12: does check/revision-child-html-number reach check.mjs:111's catch (and ExplainerCheck's equivalent), and not some other
   issue path that happens to print the same message? Do the other two issues in that golden (native-count, native-hash) come from
   the added child, as expected?
4. P5: is the deviation text in docs/deviations.md accurate for all four formats (PNG, GIF, WebP, and JPEG which compares bytes,
   not text)? Does the fact Image_header_with_high_bit_bytes_is_refused fail if the port started masking the high bit like Node?
5. P15: does capture-cli-fixtures.mjs still apply the edits with the same exactly-once check, and does run.mjs? Does the relative
   import path resolve from both scripts' locations?
6. P1: is the dismissal sound? Name a temp spelling where Path.GetTempPath and the port's output still differ, if one exists.
7. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

# Finding format

For each finding:
- a severity: BLOCKING (a leak, data loss, more open than the spec, injection, or a wrong claim the design rests on), SHOULD-FIX
  or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

End with this line exactly, with the counts filled in:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
