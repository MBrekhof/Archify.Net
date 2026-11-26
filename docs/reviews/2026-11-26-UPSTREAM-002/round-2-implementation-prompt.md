REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json.

# What is reviewed

Card UPSTREAM-002 in the repo C:\Projects\Archify.Net (a C# port of the Node tool archify, pinned to upstream v3.2.0). Branch
upstream-002-namespace-receipts, staged and not yet committed, against master d603770.

- The diff: docs/reviews/2026-11-26-UPSTREAM-002/round-2-implementation-diff.patch (everything except the 20 fixture files).
- The upstream change that is being ported: docs/reviews/2026-11-26-UPSTREAM-002/upstream-cd62d505.patch (upstream commit
  cd62d505, on upstream's dev branch, after v3.2.0; it includes upstream's own test).
- Key files in the live tree:
  - src/Archify.Net.Cli/Delivery/DeliveryStore.cs (InspectProvenance, Gate, VerifyUnchanged, SystemCode)
  - src/Archify.Net.Cli/Browser/BrowserEvidence.cs (Persist, PersistFailure, SidecarPaths, TargetSidecarNamespace, WriteFailure, RunAsync, Inspect)
  - src/Archify.Net.Cli/Commands/BrowserCheck.cs (ExecuteAsync, Run) and src/Archify.Net.Cli/Commands/Check.cs
  - src/Archify.Net.Cli/Commands/Finalize.cs (the third caller of InspectProvenance)
  - src/Archify.Net.Cli/Browser/BrowserReceipt.cs (Summarize)
  - src/Archify.Net.Cli/Paths/SidecarPath.cs (SidecarNamespaceException) and Paths/PathSemantics.cs (SidecarNamespaceComponentKey)
  - tests/Archify.Net.Cli.Tests/BrowserCommandTests.cs (An_indeterminate_sidecar_namespace_is_a_failed_receipt) and CliTestHost.cs
  - tests/fixtures/cli/sidecar-failure/*.json (21 fixtures: Node output of upstream at cd62d505)
  - tools/capture-sidecar-failure-fixtures.mjs (mints them) and tools/capture-cli-fixtures.mjs (its wipe now keeps that group)
  - docs/deviations.md (the new entry under CLI, Diagnostics and messages)

# The design

Upstream v3.2.0 ends check, browser-check and visual-check in a stack trace when the sidecar namespace of the artifact cannot be
established: (1) an artifact name with upper-case letters in a directory where the case probe file cannot be created
(sidecar-case-semantics-indeterminate), (2) browser-check or visual-check with --out-dir naming a regular file
(sidecar-parent-not-directory). The port had the same crash. Upstream fixed it in cd62d505 by two catches of the typed namespace
error only: in inspectArtifactDeliveryProvenance (returns ok false, status unknown, diagnostic delivery/provenance-unknown) and in
persistBrowserEvidenceFailure (returns the failure unwritten, with a viewer/evidence-write diagnostic and sidecars.files empty, and
does not pick another write path).

Decision by the repo owner (2026-11-09): port the cd62d505 behaviour as is, so that the row becomes parity at the next re-pin. The
receipts are pinned by Node fixtures minted from cd62d505, with a real Windows ACL (icacls deny WD,AD for Everyone) where upstream's
own test stubs fs.openSync. The C# test replays each fixture and compares exit code, stdout, stderr, the directory entries
afterwards and the bytes of seeded files. This section overrides anything else you read about the intended behaviour.

# Earlier rounds (round 1)

Round 1: docs/reviews/2026-11-26-UPSTREAM-002/round-1-implementation-out.md and round-1-implementation-decisions.md. Read both. Since round 1: the catch in BrowserEvidence.Persist uses PathSemantics.DirName, the fixture sidecar-failure/browser-check-root-artifact-json was added (21 fixtures now), the mint script gained that row, and the totals in README, docs/status.md and docs/deviations.md went up by one.

# Assumption register

This repo has none. Treat every assumption as open.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- The four upstream examples that fail upstream's own gates (card UPSTREAM-001).
- The engine-level fixture tests/fixtures/cli/browser-engine/browser-check-out-dir-file.json still records a throw: the engine
  entry (runBrowserCheck / BrowserEvidence.RunAsync) still throws at cd62d505; only the CLI wrapper turns it into a receipt.
- The atomic-output cuts documented in the header comments of BrowserEvidence.cs and DeliveryStore.cs (card PORT-005 rulings).
- Fixtures and the ACL test are Windows-only.

# Scope

Correctness of the port of cd62d505: the same receipts as upstream for the same inputs, no new crash path, nothing written, no
behaviour change for inputs that worked before. Not wanted: style, naming, features deferred to later cards.

# Questions

1. For each finding of earlier rounds: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). Is that test real and does it exercise that path?
2. Did the round-1 fix introduce any new divergence (PathSemantics.DirName against path.dirname for UNC roots, drive-relative paths, trailing separators)? And, as in round 1: do the two C# catches cover exactly what the two upstream catches cover? Name any path where upstream at cd62d505 returns a
   receipt and the port still throws, or the reverse. Look at every caller of InspectProvenance and of Persist / PersistFailure,
   including Finalize and VerifyUnchanged.
3. Is the JSON key order of the unwritten failure receipt in BrowserEvidence.Persist the order upstream's object spread gives
   ({...failure, ok, status, error, sidecars, diagnostics}) for every failure object the callers pass (the provenance failure
   receipt, the viewer/command-input failure, and the failures built inside RunAsync and Inspect)? A key the failure already has
   keeps its position in JavaScript.
4. The directory in the evidence-write error is path.resolve(outDir || path.dirname(artifactPath)) upstream. Is
   Path.GetFullPath(outDir ?? Path.GetDirectoryName(artifactPath)) the same for every value the callers can pass (a relative
   artifact path, an empty outDir, a root-level artifact)?
5. Can the new catch in InspectProvenance hide a SidecarNamespaceException that upstream would still let escape, for example one
   thrown outside upstream's try block (canonicalExistingDeliveryOutput) or one that a caller relied on catching itself
   (Deliver.cs, DeliveryStore.Acquire)?
6. Does BrowserReceipt.Summarize handle the unwritten receipt (no containment, no captures, sidecars with only files) without
   throwing, for both commands? The summary fixtures cover two shapes; name any shape they miss.
7. Does the test really exercise both entry paths of Persist (the provenance refusal and the engine input failure) and both
   namespace reasons? Is any of the 20 fixtures unable to fail, that is, would it pass against the code before this change?
8. tools/capture-cli-fixtures.mjs: does the changed wipe keep the sidecar-failure group in a full run and still clear only the
   explainer group with --only explainer?
9. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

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
