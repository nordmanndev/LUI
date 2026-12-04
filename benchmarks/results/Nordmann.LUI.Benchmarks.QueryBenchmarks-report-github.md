```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
.NET SDK 10.0.403
  [Host]     : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4


  [Run]      : 2026-12-03, the measurements per case: 12–79
  [Machine]  : Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
  [Journal]  : wal
  [Disk]     : ext4, local — /tmp/lui-bench.dCNJ0e/tmp
```
| Method | Corpus | Entries | Input | Candidates | Order | Similarity | Correction | Source | Mean | CI 99.9 % | StdDev | Median | Allocated | Hits |
|------- |------- |-------- |--------- |----------- |---------- |------------ |----------- |--------- |---------:|---------:|---------:|---------:|----------:|---:|
| Search | titles | 200000 | apfelkuc | 500 | Start/Sim | JaroWinkler | False | Embedded | 117.4 μs | 2.34 μs | 2.60 μs | 116.4 μs | 4.58 KB | 0 |
| Search | titles | 200000 | apfelkuc | 500 | Start/Sim | JaroWinkler | False | Linked | 139.6 μs | 2.71 μs | 5.61 μs | 137.7 μs | 4.7 KB | 0 |
| Search | titles | 200000 | b | 500 | Start/Sim | JaroWinkler | False | Embedded | 203.1 μs | 2.58 μs | 2.16 μs | 203.2 μs | 15.35 KB | 500 |
| Search | titles | 200000 | b | 500 | Start/Sim | JaroWinkler | False | Linked | 503.4 μs | 9.83 μs | 19.63 μs | 495.9 μs | 43.77 KB | 500 |
| Search | titles | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Embedded | 711.3 μs | 14.20 μs | 25.61 μs | 713.0 μs | 51.5 KB | 500 |
| Search | titles | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Linked | 866.7 μs | 17.08 μs | 37.49 μs | 862.3 μs | 114.3 KB | 500 |
| Search | titles | 200000 | ka | 500 | Start/Sim | JaroWinkler | False | Embedded | 202.1 μs | 3.45 μs | 3.06 μs | 201.1 μs | 15.2 KB | 500 |
| Search | titles | 200000 | ka | 500 | Start/Sim | JaroWinkler | False | Linked | 534.5 μs | 10.61 μs | 26.42 μs | 529.4 μs | 43.19 KB | 500 |
| Search | words | 200000 | apfelkuc | 500 | Start/Sim | JaroWinkler | False | Embedded | 166.4 μs | 3.08 μs | 5.39 μs | 163.9 μs | 5.96 KB | 1 |
| Search | words | 200000 | apfelkuc | 500 | Start/Sim | JaroWinkler | False | Linked | 177.1 μs | 3.51 μs | 7.16 μs | 173.7 μs | 6.08 KB | 1 |
| Search | words | 200000 | b | 500 | Start/Sim | JaroWinkler | False | Embedded | 200.4 μs | 3.98 μs | 3.33 μs | 200.8 μs | 15.1 KB | 500 |
| Search | words | 200000 | b | 500 | Start/Sim | JaroWinkler | False | Linked | 454.4 μs | 8.81 μs | 18.78 μs | 448.7 μs | 40.16 KB | 500 |
| Search | words | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Embedded | 807.3 μs | 15.94 μs | 12.44 μs | 805.7 μs | 41.96 KB | 500 |
| Search | words | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Linked | 774.8 μs | 14.91 μs | 38.76 μs | 761.0 μs | 42.13 KB | 500 |
| Search | words | 200000 | ka | 500 | Start/Sim | JaroWinkler | False | Embedded | 197.7 μs | 2.88 μs | 2.41 μs | 196.5 μs | 15.04 KB | 500 |
| Search | words | 200000 | ka | 500 | Start/Sim | JaroWinkler | False | Linked | 474.1 μs | 9.38 μs | 22.84 μs | 463.8 μs | 40.23 KB | 500 |
