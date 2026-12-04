```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
.NET SDK 10.0.403
  [Host]     : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4


  [Run]      : 2026-12-03, the measurements per case: 74–98
  [Machine]  : Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
  [Journal]  : wal
  [Disk]     : ext4, local — /tmp/lui-bench.dCNJ0e/tmp
```
| Method | Entries | Mean | CI 99.9 % | StdDev | Allocated | Hits |
|------------------ |-------- |---------:|---------:|---------:|----------:|---:|
| UpdateWeight | 200000 | 459.9 μs | 15.63 μs | 45.09 μs | 3.25 KB | — |
| UpsertTheSame | 200000 | 194.6 μs | 3.88 μs | 9.72 μs | 4.51 KB | — |
| UpsertAnotherText | 200000 | 494.9 μs | 11.82 μs | 34.48 μs | 4.51 KB | — |
