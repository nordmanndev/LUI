# The latest run of the lane

Written by the lane of the schedule ([ADR-0041](../.agents/adr/0041-the-budgets-of-16-run-on-a-schedule.md)); not by a person.
A number of this file is the number of **this** run — its date, its iteration and its disk stand below.

| | |
|---|---|
| Date | 2026-12-07 (UTC) |
| Iteration | run 12, attempt 1 |
| Disk | ext2/ext3, local |
| Machine of the scenario | other |
| Scenario | prefixLength 3000000 |
| Run | https://github.com/nordmanndev/LUI/actions/runs/47827580545 |
| Commit | bc536ccba901b25035aa5d45da8ede5b8f691712 (refs/heads/main) |
| Budgets | passed |

```text
scenario: words.txt (685,739 entries, prefix 685,739), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.15
typo dictionary of 685,739 words: 4.0 s, 194 MB
scenario: words.txt (685,739 entries, prefix 685,739), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.15
typo dictionary of two errors, 685,739 words: 9.4 s, 388 MB
scenario: words.txt (1,908,798 entries, prefix 3,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.15
build: 1,908,798 entries by Sync (batches of 1,000,000) in 67.7 s, file 415 MB
  alloc, budget of candidates spent (1,247 queries): p50 41 KB, p95 45 KB; the rest (753): p50 17 KB, p95 37 KB
query: p50 0.95 ms, p95 3.19 ms, max 13.1 ms; alloc p50 21 KB, p95 45 KB
  1 chars: p50 0.16 ms, p95 0.21 ms (251 queries)
  2 chars: p50 0.16 ms, p95 0.22 ms (256 queries)
  3 chars: p50 0.74 ms, p95 1.13 ms (248 queries)
  4 chars: p50 1.07 ms, p95 1.88 ms (254 queries)
  5 chars: p50 1.35 ms, p95 2.65 ms (248 queries)
  6 chars: p50 1.46 ms, p95 3.60 ms (250 queries)
  7 chars: p50 1.76 ms, p95 4.34 ms (259 queries)
  8 chars: p50 1.84 ms, p95 4.20 ms (234 queries)
typo dictionary of 1,908,798 entries: 7.6 s
  alloc, budget of candidates spent (328 queries): p50 56 KB, p95 112 KB; the rest (672): p50 23 KB, p95 55 KB
corrected query: p50 2.80 ms, p95 8.66 ms, max 23.1 ms; alloc p50 32 KB, p95 89 KB; 874 of 1,000 corrected
  4 chars: p50 1.23 ms, p95 4.75 ms (50 queries)
  5 chars: p50 3.13 ms, p95 7.09 ms (139 queries)
  6 chars: p50 2.68 ms, p95 7.68 ms (211 queries)
  7 chars: p50 2.60 ms, p95 8.77 ms (215 queries)
  8 chars: p50 3.05 ms, p95 9.54 ms (193 queries)
  9 chars: p50 3.20 ms, p95 9.74 ms (146 queries)
  10 chars: p50 2.62 ms, p95 7.40 ms (46 queries)
scenario: wiki-titles.tsv (1,000,000 entries, prefix 1,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.15
titles: 1,000,000 by Sync in 51.9 s, file 243 MB
scenario: words.txt (1,908,798 entries, prefix 3,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.15
build: baseline 66.6 s, with a log of 100,000 pages 68.7 s, baseline again 67.5 s
the log of the file: 229 MB without the lever, 424 MB with it
```
