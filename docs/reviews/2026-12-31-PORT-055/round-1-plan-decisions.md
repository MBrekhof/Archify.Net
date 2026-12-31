# PORT-055, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), session `31cf9a41-aef0-4e49-8596-92373297d215`, 11.4 minutes, one run. Tokens: 660,810 input, 10,415,846
cache read, 79,594 output. Cost: not priced by the tool. BLOCKING 5, SHOULD-FIX 2, ACCEPTED-RISK 0.

The code was written while the review ran, from upstream's diff and not from the plan's table. Each finding was then looked up in the code.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 A caption widens in steps of 1.25, not once | Already so in the code; the table is corrected | The method calls itself with the wider limit until 320. | `MeasureCaption` |
| 2 Corner clamp and connector markers have no row | Already so in the code; added to the table | Both in the clearance check, the drawing and the definitions. | `DrawnTransition`, `RenderTransition`, `RenderSvg` |
| 3 `layout`: loops above, frame clearance, neighbours without room, marker avoidance, frames in the content height; "24px per round" does not exist | Already so in the code; the table is corrected | All five are ported. The wrong phrase stood only in the plan. | `LayoutScene` |
| 4 Label clearance 7 and the horizontal runs in reflow modes | Already so in the code; added to the table | As upstream. | `PlaceLabels` |
| 5 `exposeReturnRails` also runs in the retry with loop lanes | Already so in the code; added to the table | Called before the scene is drawn there. | `LayoutLoopLanes` |
| 6 Text sizes, tag baseline, margins, fixed 10/8/7 in `state-text-too-long`, attributes of the root element | Already so in the code; added to the table | The comparison covers each: 1,920 documents drawn or refused as by Node. | `LifecycleRenderer.cs` |
| 7 Four C# traps: ASCII word characters, `Infinity` as a limit, restoring geometry and viewBox, comparison by reference | Already so in the code; added to "Points to get right" | `Path` tests ASCII, limits are `double`, labels and frames are classes. | `Wrap`, `MeasureCaption`, `LayoutLoopLanes`, `ExposeReturnRails` |

The answer to question 8 (code that no fixture reaches) is the start of the seed list.
