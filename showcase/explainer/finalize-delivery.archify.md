# When Archify finalize fails, is the old HTML still there? {#finalize-modules}

It depends on the step that failed. When rendering fails, the old HTML is still there. When the strict check or the browser check fails, the new HTML is already written, but this delivery did not pass.

- `deliver` renders and validates in a temporary folder. Only when that passes does it write the new HTML and the delivery record to the target.[](source:publish)
- `check` examines the file that was just written. When it passes, a native diagram also runs `browser-check`.[](source:finalize-mjs)
- An explainer stops after `check` by default. Add `--browser-check` to start the browser check as well.[](source:browser-mode)

@answer scope="Archify · 8e9e3c91e · local HTML delivery"
@meta locale=en style=product repo_url=https://github.com/tt-a1i/archify repo_revision=8e9e3c91efa0f5a25b418cbb01fdc9b697cb20a4
@source publish title="Commit the HTML and the delivery record" path=archify/bin/cli/delivery-command.mjs lines=883:894
@source finalize-mjs title="The order of steps in runFinalize" path=archify/bin/finalize.mjs lines=1310:1325
@source browser-mode title="When the browser check is on" path=archify/bin/finalize.mjs lines=1160:1163
@source embedded title="Reuse the validation result of deliver" path=archify/bin/finalize.mjs lines=1429:1447
@source binding title="Check the latest delivery state, hash and byte count" path=archify/bin/cli/delivery-provenance.mjs lines=594:630
@source files title="Write the target files one by one" path=archify/bin/cli/delivery-transaction.mjs lines=587:608
@source rollback title="Try to roll back after confirming who owns the files" path=archify/bin/cli/delivery-transaction.mjs lines=672:694
@source recovery title="Files and diagnostics kept when recovery fails" path=archify/bin/cli/delivery-transaction.mjs lines=97:116

## Where do the four results of a native diagram come from? {#why-gates}

@workflow id=finalize-gates title="A native diagram from staging to the browser check"
| role frontend | Before delivery |
| role backend | Writing files |
| role security | After delivery |
| lane delivery | deliver |
| lane verify | check |
| lane browser | browser-check |
| stage | Stage and validate | frontend | delivery |
| commit | Write new files | backend | delivery |
| check | Strict check | security | verify |
| chrome | Browser check | security | browser |
| stage > commit | Passed |
| commit > check | Delivered | emphasis |
| check > chrome | Passed |

@steps id=gate-steps
| prepare | Stage and validate | `validate` records the validation inside `deliver`, so it needs no separate run. | finalize-gates | stage |
| write | Write new files | `commitDeliveryPair` commits the HTML and its `.delivery.json`. The later checks read this version. | finalize-gates | commit |
| verify | Strict check | `check --require-provenance` reads the delivery record and compares the hash and byte count of the HTML. | finalize-gates | check |
| inspect | Browser check | `browser-check` also requires a matching delivery record, then checks the page layout in Chrome. | finalize-gates | chrome |

## What is left on disk after a failure? {#failure-and-recovery}

| When it failed | How to judge the files |
| --- | --- |
| Rendering or validation | The old HTML was not replaced. If the latest delivery record says failed, the strict check refuses the old file. |
| While writing | The program tries to roll back while it still holds the delivery lock. If it lost the lock or cannot confirm who owns the files, the old file may be lost. |
| A check after delivery | The new HTML is already written. The failed check stops the delivery from passing and does not bring the old version back. |

The HTML and the delivery record are written one after the other, so they may not take effect together. A power cut or a killed process can leave a lock, a journal or backups. After a restart, check the state of the files.

## Which receipts show what happened? {#sidecars}

For the output `job.html`, start with `failedStage` and `diagnostics` in the summary.

| What you want to see | Default file and use |
| --- | --- |
| Summary | `job.finalize-summary.json` names the failed stage and suggests a repair. |
| Delivery record | `job.delivery.json` holds the state of the latest delivery. After a success, compare the file hash with it. |
| Full run | `job.finalize.json` lists the result and the time of each stage. |
| Browser check | `job.browser-check.json` records viewports and themes. Without a browser check, this run has no such receipt. |

## What should you confirm before running again? {#next-steps}

- [ ] Make sure that no delivery process is still writing to the same folder. Keep the lock, the journal and the backups that are there.
- [ ] When you see `recoveryRequired`, use the diagnostics to find out who owns the backups and the target files. Then decide how to recover.
- [ ] After resolving the conflict, run `finalize` again on its own. Deliver the HTML once the new receipt shows that it passed.
