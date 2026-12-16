# PORT-030 round 2 (implementation) decisions

Reviewer: Mistral Vibe, 7.1 minutes. Result: BLOCKING 1, SHOULD-FIX 0, ACCEPTED-RISK 0. All five round-1 findings
FIXED.

## F-1 (BLOCKING): patch loses the shorthand side tables. TAKEN, reproduced, fixed

`ExplainerPatch.FrozenDiagramInput` deep-copied each changed block, so the copy's spec missed
`ExplainerShorthand`'s `ConditionalWeakTable`s. The fix rebinds the copy's spec (as `ExplainerParser` does for its copy).
On a profile change, the diagram document's blocks are now built from the original blocks, not from an already-cloned
document, so the rebind finds them.

Reproduced with the new seed `patch/md-replacement-shorthand-render-error`: an inline `@architecture` shorthand in the
replacement panel whose label overlaps a component.
- Before the fix the port reports `line 5`, `path /blocks/1/spec/connections/0`, `column 1`.
- After the fix it reports Node's `line 8`, `path /blocks/1`.
- Every field matches Node except the message. Node adds architecture's measured label hint
  (`measureLabelObstacleFix`, C14 / PORT-032).
- The row stays red until C14, like `prepare/dia-render-error`.

Two more seeds, both green before and after the fix: `md-replacement-shorthand-native-error` (a schema error found at
parse) and `md-replacement-shorthand-render` (a patched page with an inline shorthand diagram).

Manifestation (b), a cyclic shorthand workflow that needs the automatic alternative during patch, goes through the same
rebind. It has no seed (pragmatic mode).
