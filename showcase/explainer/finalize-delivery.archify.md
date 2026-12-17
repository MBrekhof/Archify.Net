# Why is `finalize` the key to a safe release? {#finalize-modules}

The worst thing in a release is "the swap dies halfway and leaves the site in a mess". The design rule of `finalize` is **"never damage what is already there"**. It uses "three gates plus an atomic swap": lay the new tiles in an isolated area, check them, then swap them in at once. A release either succeeds completely or leaves everything as it was. It is a trade-off: for that safety, atomic staging takes more disk space.

@answer scope="Archify @ 82c47ca · delivery safety guide"
@meta locale=en repo_url=https://github.com/tt-a1i/archify repo_revision=82c47ca31d83749020ff30d6b1172248e71d255d
@source finalize-mjs title="runFinalize orchestrator" path=archify/bin/finalize.mjs lines=722:1050

## Why split it into three gates? {#why-gates}

If we overwrote the original file directly, one render error would break the live site. The three gates make each responsibility clear and make a failure easier to locate. `deliver` stages, `check` verifies integrity, and finally `finalize` swaps atomically, which keeps the system robust.

## What if the swap fails? {#failure-and-recovery}

The worst case is a power cut during the swap. Then there is a backup (`previous-output`) and a `recoveryRequired` receipt. All you do is run the recovery tool, which uses the backup to restore everything to the moment before the release. It is a trade-off: staging takes more disk space, but in return a failed release can be "undone", with less risk of manual repair.

## Why does this leave several files on disk? {#sidecars}

These files (such as `.delivery.json`) exist for traceability. If a release fails midway, the `receiptId` and check data must be recorded so that nothing is overwritten blindly and no data is lost; this is a key part of managing the risk.

@workflow id=finalize-gates title="The three safeguards of a delivery"
| lane orch | Orchestration |
| lane del | Delivery |
| lane ver | Verification |
| cli | Precompile dependencies | frontend | orch |
| snap | Snapshot state | frontend | orch |
| del | Lock and render | backend | del |
| swap | Atomic swap | backend | del |
| chk | Strict recheck | security | ver |
| brw | Browser test | security | ver |
| rec | Collect receipts | frontend | orch |
