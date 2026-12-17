# PORT-025 round 1 (plan): decisions

- **Reviewer:** Mistral Vibe 3.1.4 (mistral-large-4-0), session `8f97b88b-22c4-bb1b-d4d6-018ddae6170e`.
- **Run:** wall time 9.7 minutes, 41 steps. Input 4,638,927 tokens (4,461,568 of them cached), output 47,967. Cost: not
  priced by the tool.
- **Counts:** B 0 / S 4 / A 2. All taken into the plan.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1 hitting `maxSearchStates` always throws `dataflow/stage-row-search-limit` | TAKEN | It is a gate target, not a render target | Task 1 |
| F2 decision 3 omitted `eligibleSpread` and the `visibleLegend` condition | TAKEN | Without them the port would accept a spread that upstream never tries | Decision 3 |
| F3 A4 understated what differs between a probe build and a full build | TAKEN | The decision log must record the label move and a `null` verdict, or a probe fault looks like a bypass fault | A4 |
| F4 the CLI path prints repair-augmented diagnostics; the capture should run both paths as C6's does | TAKEN | The capture records the delta and allows only repair content; C14 inherits the list | Task 1 |
| F5 the port's checker can disagree with v3.3.5's on dense or label-heavy spread candidates | ACCEPTED-RISK | A3 already moves such a seed to C11; the fallback need not wait | Decision 3 |
| F6 the decision did not say what a probe shares with its baseline by reference | TAKEN as text | Routes' point arrays and `sides` objects are shared; label rects and the viewBox are copied | Decision 1 |
