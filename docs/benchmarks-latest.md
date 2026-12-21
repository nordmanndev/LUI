# The latest run of the lane

Written by the lane of the schedule ([ADR-0041](./adr/0041-the-budgets-of-16-run-on-a-schedule.md)); not by a person.
A number of this file is the number of **this** run — its date, its iteration and its disk stand below.

| | |
|---|---|
| Date | 2026-12-21 (UTC) |
| Iteration | run 14, attempt 1 |
| Disk | ext2/ext3, local |
| Machine of the scenario | other |
| Scenario | prefixLength 3000000 |
| Run | https://github.com/nordmanndev/LUI/actions/runs/50780048529 |
| Commit | 825911cb0b86de69a43509d6db18bad1802f90e9 (refs/heads/main) |
| Budgets | passed |

```text
scenario: words.txt (685,739 entries, prefix 685,739), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
typo dictionary of 685,739 words: 4.3 s, 194 MB
scenario: words.txt (685,739 entries, prefix 685,739), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
typo dictionary of two errors, 685,739 words: 10.0 s, 388 MB
scenario: words.txt (1,908,798 entries, prefix 3,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
build: 1,908,798 entries by Sync (batches of 1,000,000) in 105.7 s, file 321 MB
  alloc, budget of candidates spent (1,247 queries): p50 40 KB, p95 43 KB; the rest (753): p50 15 KB, p95 36 KB
query: p50 1.08 ms, p95 4.05 ms, max 10.8 ms; alloc p50 19 KB, p95 43 KB
  1 chars: p50 0.22 ms, p95 0.26 ms (251 queries)
  2 chars: p50 0.23 ms, p95 0.38 ms (256 queries)
  3 chars: p50 0.82 ms, p95 1.20 ms (248 queries)
  4 chars: p50 1.16 ms, p95 1.95 ms (254 queries)
  5 chars: p50 1.46 ms, p95 3.41 ms (248 queries)
  6 chars: p50 1.74 ms, p95 4.63 ms (250 queries)
  7 chars: p50 2.22 ms, p95 5.49 ms (259 queries)
  8 chars: p50 2.26 ms, p95 5.42 ms (234 queries)
typo dictionary of 1,908,798 entries: 9.3 s
  alloc, budget of candidates spent (328 queries): p50 54 KB, p95 111 KB; the rest (672): p50 22 KB, p95 54 KB
corrected query: p50 3.47 ms, p95 11.07 ms, max 31.1 ms; alloc p50 30 KB, p95 87 KB; 874 of 1,000 corrected
  4 chars: p50 1.34 ms, p95 5.14 ms (50 queries)
  5 chars: p50 3.53 ms, p95 8.48 ms (139 queries)
  6 chars: p50 3.18 ms, p95 9.70 ms (211 queries)
  7 chars: p50 3.10 ms, p95 11.22 ms (215 queries)
  8 chars: p50 3.93 ms, p95 12.46 ms (193 queries)
  9 chars: p50 4.02 ms, p95 13.54 ms (146 queries)
  10 chars: p50 3.49 ms, p95 10.24 ms (46 queries)
scenario: wiki-titles.tsv (1,000,000 entries, prefix 1,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
titles: 1,000,000 by Sync in 78.5 s, file 191 MB
scenario: words.txt (1,908,798 entries, prefix 3,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
build: baseline 105.4 s, with a log of 100,000 pages 105.1 s, baseline again 105.1 s
the log of the file: 180 MB without the lever, 443 MB with it
```
