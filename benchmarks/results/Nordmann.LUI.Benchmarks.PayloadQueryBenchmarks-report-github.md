```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
.NET SDK 10.0.403
  [Host]     : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4


  [Run]      : 2026-12-03, the measurements per case: 13–96
  [Machine]  : Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
  [Journal]  : wal
  [Disk]     : ext4, local — /tmp/lui-bench.dCNJ0e/tmp
```
| Method | Corpus | Entries | Input | Candidates | Order | Similarity | Correction | Source | Mean | CI 99.9 % | StdDev | Median | Ratio | RatioSD | Allocated | Alloc Ratio | Hits |
|----------------------- |------- |-------- |------ |----------- |---------- |------------ |----------- |--------- |---------:|---------:|----------:|---------:|------:|--------:|----------:|------------:|---:|
| Search_without_payload | titles | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Embedded | 727.5 μs | 15.60 μs | 45.00 μs | 713.6 μs | 1.00 | 0.09 | 51.52 KB | 1.00 | 500 |
| Search_with_payload | titles | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Embedded | 840.3 μs | 41.77 μs | 120.51 μs | 782.1 μs | 1.16 | 0.18 | 66.52 KB | 1.29 | 500 |
| Search_without_payload | titles | 200000 | ka | 500 | Start/Sim | JaroWinkler | False | Embedded | 199.7 μs | 1.77 μs | 1.48 μs | 199.9 μs | 1.00 | 0.01 | 15.2 KB | 1.00 | 500 |
| Search_with_payload | titles | 200000 | ka | 500 | Start/Sim | JaroWinkler | False | Embedded | 227.5 μs | 3.81 μs | 3.74 μs | 226.8 μs | 1.14 | 0.02 | 30.32 KB | 1.99 | 500 |
| Search_without_payload | words | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Embedded | 968.9 μs | 44.63 μs | 127.34 μs | 940.6 μs | 1.02 | 0.18 | 41.98 KB | 1.00 | 500 |
| Search_with_payload | words | 200000 | haus | 500 | Start/Sim | JaroWinkler | False | Embedded | 936.7 μs | 32.86 μs | 92.68 μs | 903.6 μs | 0.98 | 0.15 | 56.76 KB | 1.35 | 500 |
| Search_without_payload | words | 200000 | ka | 500 | Start/Sim | JaroWinkler | False | Embedded | 207.8 μs | 4.13 μs | 10.67 μs | 203.2 μs | 1.00 | 0.07 | 15.05 KB | 1.00 | 500 |
| Search_with_payload | words | 200000 | ka | 500 | Start/Sim | JaroWinkler | False | Embedded | 227.5 μs | 3.24 μs | 2.87 μs | 228.0 μs | 1.10 | 0.06 | 30.05 KB | 2.00 | 500 |
