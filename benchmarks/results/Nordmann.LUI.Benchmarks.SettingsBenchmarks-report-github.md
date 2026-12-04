```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
.NET SDK 10.0.403
  [Host]     : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4


  [Run]      : 2026-12-03, the measurements per case: 12–98
  [Machine]  : Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
  [Journal]  : wal
  [Disk]     : ext4, local — /tmp/lui-bench.dCNJ0e/tmp
```
| Method | Corpus | Entries | Input | Candidates | Order | Similarity | Correction | Source | Mean | CI 99.9 % | StdDev | Median | Allocated | Hits |
|------- |------- |-------- |------ |----------- |----------- |------------ |----------- |--------- |-----------:|---------:|---------:|-----------:|----------:|---:|
| Search | words | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Embedded | 850.6 μs | 19.98 μs | 58.28 μs | 833.0 μs | 41.96 KB | 500 |
| Search | words | 200000 | haus | 500 | Start/Sim | JaroWinkler | True | Embedded | 808.1 μs | 13.11 μs | 10.24 μs | 808.8 μs | 41.96 KB | 500 |
| Search | words | 200000 | haus | 500 | Start/Sim | Levenshtein | False | Embedded | 864.7 μs | 17.19 μs | 34.33 μs | 852.7 μs | 41.96 KB | 500 |
| Search | words | 200000 | haus | 500 | Start/Sim | Levenshtein | True | Embedded | 885.6 μs | 16.80 μs | 42.14 μs | 877.0 μs | 41.96 KB | 500 |
| Search | words | 200000 | haus | 500 | WeightOnly | JaroWinkler | False | Embedded | 651.8 μs | 6.54 μs | 5.46 μs | 652.1 μs | 41.22 KB | 500 |
| Search | words | 200000 | haus | 500 | WeightOnly | JaroWinkler | True | Embedded | 787.9 μs | 15.53 μs | 35.36 μs | 780.7 μs | 41.22 KB | 500 |
| Search | words | 200000 | haus | 500 | WeightOnly | Levenshtein | False | Embedded | 644.3 μs | 2.94 μs | 2.46 μs | 644.7 μs | 41.22 KB | 500 |
| Search | words | 200000 | haus | 500 | WeightOnly | Levenshtein | True | Embedded | 778.0 μs | 14.99 μs | 27.41 μs | 775.0 μs | 41.22 KB | 500 |
| Search | words | 200000 | haus | 2000 | Start/Sim | JaroWinkler | False | Embedded | 1,846.0 μs | 34.19 μs | 68.29 μs | 1,836.5 μs | 185.15 KB | 1090 |
| Search | words | 200000 | haus | 2000 | Start/Sim | JaroWinkler | True | Embedded | 1,924.4 μs | 36.55 μs | 86.87 μs | 1,899.8 μs | 185.15 KB | 1090 |
| Search | words | 200000 | haus | 2000 | Start/Sim | Levenshtein | False | Embedded | 1,874.6 μs | 29.67 μs | 30.47 μs | 1,874.4 μs | 185.15 KB | 1090 |
| Search | words | 200000 | haus | 2000 | Start/Sim | Levenshtein | True | Embedded | 2,019.7 μs | 38.94 μs | 51.98 μs | 2,018.9 μs | 185.15 KB | 1090 |
| Search | words | 200000 | haus | 2000 | WeightOnly | JaroWinkler | False | Embedded | 1,503.2 μs | 29.77 μs | 60.14 μs | 1,488.5 μs | 184.29 KB | 1090 |
| Search | words | 200000 | haus | 2000 | WeightOnly | JaroWinkler | True | Embedded | 1,832.7 μs | 35.99 μs | 74.33 μs | 1,830.8 μs | 184.29 KB | 1090 |
| Search | words | 200000 | haus | 2000 | WeightOnly | Levenshtein | False | Embedded | 1,508.3 μs | 30.00 μs | 57.08 μs | 1,492.7 μs | 184.29 KB | 1090 |
| Search | words | 200000 | haus | 2000 | WeightOnly | Levenshtein | True | Embedded | 1,750.3 μs | 13.89 μs | 11.60 μs | 1,752.5 μs | 184.29 KB | 1090 |
