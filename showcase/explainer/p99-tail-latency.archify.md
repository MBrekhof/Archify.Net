# P99 rose from 80 ms to 600 ms: why did the mean barely move? {#p99-tail}

Because **only the slowest 1–2% of requests got worse, up to 600 ms**, while the other 98% stayed at 80 ms. That mass of normal requests flattens the mean. The problem is usually not the whole endpoint getting slower but queueing and contention, one bad instance, an occasional downstream stall or a few slow paths. Triage from the traces of slow requests; do not stare at the global mean.

- The mean barely reacts to the tail: 15 of 1000 requests rising to 600 ms raise the mean by only 7.8 ms.
- A tail spike means the slow requests share something local, usually a node, a downstream or a request parameter.
- The order: confirm the metric and sample slow traces first, then slice by dimension, then check changes and resources.

@answer scope="Illustrative numbers · typical web and microservice endpoints · P99 is the 990th of 1000 values"
@meta locale=en

## Why does the mean not show a slower tail? {#why-mean-flat}

```mermaid title="Endpoint latency before and after (ms)"
xychart-beta
  x-axis ["Mean", "P50", "P99"]
  y-axis "ms" 0 --> 700
  bar "Before" [80, 80, 80]
  bar "After" [88, 80, 600]
```

Of 1000 requests, 985 take 80 ms and 15 take 600 ms: the mean is `(985×80 + 15×600) / 1000 = 87.8` ms, only 7.8 ms more.

But sorted from fast to slow, the 990th request (P99) lands among those last 15 slow requests and jumps straight to 600 ms. The mean flattens a few stalls, so production alerts must watch P95 and P99.

## In what order is triage fastest? {#triage-order}

@workflow id=p99-triage title="Triage order for a P99 spike"
| role frontend | Confirm and sample |
| role backend | Slice to narrow down |
| role security | Compare changes and resources |
| lane locate | Find where it is slow |
| lane split | Narrow the scope |
| lane fix | Find the root cause |
| confirm | Confirm the metric | frontend | locate |
| trace | Sample slow traces | frontend | locate |
| dim | Slice by instance and parameter | backend | split |
| change | Compare releases and config | security | fix |
| res | Check resources and locks | security | fix |
| confirm > trace | |
| trace > dim | |
| dim > change | |
| change > res | |

@steps id=triage-steps
| s1 | Confirm the metric | First check whether P50 and P95 rose too, and rule out a change in the aggregation window or sampling rules. | p99-triage | confirm |
| s2 | Sample slow traces | Pull at least 10 traces of 500 ms or more; see whether the time goes to queueing, downstream calls or local logic. | p99-triage | trace |
| s3 | Slice by instance and parameter | Are the slow requests on one machine, one downstream, or do they share an endpoint parameter or a large body? | p99-triage | dim |
| s4 | Compare releases and config | Line the spike's start up with deploys, config pushes, feature flags and dependency upgrades. | p99-triage | change |
| s5 | Check resources and locks | Look at connection pool waits, thread pool queue backlog, GC pauses, container CPU throttling and hot-lock contention. | p99-triage | res |

## How do you tell the common causes apart? {#causes}

| Candidate cause | Typical sign | How to confirm |
| --- | --- | --- |
| Queueing and contention | Waiting dominates the slow traces; latency moves with traffic | Check connection and thread pool wait times and queue depth {caution:Most common} |
| One bad instance | Slow requests sit on one or two nodes | Group P99 by instance and find the outlier |
| Slow downstream tail | One downstream span takes over 80% of a slow trace | Check slow database queries, row-lock waits or cache penetration |
| Slow path or large request | Slow requests share a parameter, a tenant or an oversized payload | Cluster the slow samples by route, parameter and response size |
| GC or runtime pauses | Spikes come periodically and line up with the GC log | Line stop-the-world pause times up with the latency spikes |
| Timeout retry amplification | Request volume suddenly multiplies after occasional downstream timeouts | Compare downstream inbound QPS with the retry count curve |

## What do you check first, right now? {#checklist}

- [ ] Pull the last hour's slow request traces of 500 ms or more, at least 10
- [ ] Slice the share of slow requests by instance, downstream service and key request parameters
- [ ] Line the spike's start up with deploys, config changes and flag records
- [ ] Check connection pool waits, thread pool queues, GC pauses and container CPU throttling metrics
- [ ] Compare the P50 and P95 curves to confirm a local tail got worse, not a change in how the metric is counted
