# The latest run of the lane

Written by the lane of the schedule ([ADR-0041](./adr/0041-the-budgets-of-16-run-on-a-schedule.md)); not by a person.
A number of this file is the number of **this** run — its date, its iteration and its disk stand below.

| | |
|---|---|
| Date | 2026-12-28 (UTC) |
| Iteration | run 15, attempt 1 |
| Disk | ext2/ext3, local |
| Machine of the scenario | other |
| Scenario | prefixLength 3000000 |
| Run | https://github.com/nordmanndev/LUI/actions/runs/52283497553 |
| Commit | fb33e676b97886ec2c224d48e99635ae4e09b5de (refs/heads/main) |
| Budgets | passed |

```text
scenario: words.txt (685,739 entries, prefix 685,739), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
typo dictionary of 685,739 words: 3.9 s, 194 MB
scenario: words.txt (685,739 entries, prefix 685,739), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
typo dictionary of two errors, 685,739 words: 8.1 s, 388 MB
scenario: words.txt (1,908,798 entries, prefix 3,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
build: 1,908,798 entries by Sync (batches of 1,000,000) in 69.4 s, file 321 MB
  alloc, budget of candidates spent (1,247 queries): p50 40 KB, p95 43 KB; the rest (753): p50 15 KB, p95 36 KB
query: p50 0.76 ms, p95 2.68 ms, max 7.8 ms; alloc p50 19 KB, p95 43 KB
  1 chars: p50 0.14 ms, p95 0.16 ms (251 queries)
  2 chars: p50 0.14 ms, p95 0.18 ms (256 queries)
  3 chars: p50 0.58 ms, p95 0.88 ms (248 queries)
  4 chars: p50 0.84 ms, p95 1.42 ms (254 queries)
  5 chars: p50 1.05 ms, p95 2.26 ms (248 queries)
  6 chars: p50 1.22 ms, p95 3.23 ms (250 queries)
  7 chars: p50 1.47 ms, p95 3.72 ms (259 queries)
  8 chars: p50 1.53 ms, p95 3.61 ms (234 queries)
typo dictionary of 1,908,798 entries: 7.2 s
  alloc, budget of candidates spent (328 queries): p50 54 KB, p95 111 KB; the rest (672): p50 22 KB, p95 54 KB
corrected query: p50 2.45 ms, p95 7.57 ms, max 23.1 ms; alloc p50 30 KB, p95 87 KB; 874 of 1,000 corrected
  4 chars: p50 1.07 ms, p95 3.81 ms (50 queries)
  5 chars: p50 2.60 ms, p95 5.86 ms (139 queries)
  6 chars: p50 2.40 ms, p95 7.45 ms (211 queries)
  7 chars: p50 2.24 ms, p95 8.28 ms (215 queries)
  8 chars: p50 2.54 ms, p95 8.70 ms (193 queries)
  9 chars: p50 2.70 ms, p95 8.36 ms (146 queries)
  10 chars: p50 2.30 ms, p95 6.29 ms (46 queries)
scenario: wiki-titles.tsv (1,000,000 entries, prefix 1,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
titles: 1,000,000 by Sync in 50.8 s, file 192 MB
scenario: words.txt (1,908,798 entries, prefix 3,000,000), 3000000 entries of the corpus, batch 1,000,000, minimum weight 0, machine Other
  4 cores, .NET 10.0.16
build: baseline 70.7 s, with a log of 100,000 pages 70.8 s, baseline again 70.1 s
the log of the file: 180 MB without the lever, 395 MB with it
```
