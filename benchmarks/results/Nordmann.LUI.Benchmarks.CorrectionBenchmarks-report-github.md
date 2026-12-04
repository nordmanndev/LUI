```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
.NET SDK 10.0.403
  [Host]     : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4


  [Run]      : 2026-12-03, the measurements per case: 47–97
  [Machine]  : Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
  [Journal]  : wal
  [Disk]     : ext4, local — /tmp/lui-bench.dCNJ0e/tmp
```
| Method | Corpus | Entries | Input | Candidates | Order | Similarity | Correction | Source | Mean | CI 99.9 % | StdDev | Median | Allocated | Hits |
|------- |------- |-------- |--------- |----------- |---------- |------------ |----------- |--------- |-----------:|---------:|---------:|-----------:|----------:|---:|
| Search | words | 200000 | bahmhof | 500 | Start/Sim | JaroWinkler | True | Embedded | 421.0 μs | 11.35 μs | 32.94 μs | 411.5 μs | 26 KB | 99 |
| Search | words | 200000 | fusbal | 500 | Start/Sim | JaroWinkler | True | Embedded | 889.8 μs | 27.38 μs | 78.57 μs | 874.7 μs | 28.45 KB | 118 |
| Search | words | 200000 | kartofel | 500 | Start/Sim | JaroWinkler | True | Embedded | 848.2 μs | 18.79 μs | 54.22 μs | 848.5 μs | 24.18 KB | 72 |
| Search | words | 200000 | strasee | 500 | Start/Sim | JaroWinkler | True | Embedded | 1,859.3 μs | 37.07 μs | 72.30 μs | 1,856.6 μs | 43.37 KB | 402 |
