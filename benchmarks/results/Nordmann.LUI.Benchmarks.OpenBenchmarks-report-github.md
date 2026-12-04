```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
.NET SDK 10.0.403
  [Host]     : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4


  [Run]      : 2026-12-03, the measurements per case: 15–69
  [Machine]  : Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
  [Journal]  : wal
  [Disk]     : ext4, local — /tmp/lui-bench.dCNJ0e/tmp
```
| Method | Entries | Input | Mean | CI 99.9 % | StdDev | Allocated | Hits |
|-------------------------------- |-------- |------ |--------------:|-------------:|-------------:|----------:|---:|
| Index_of_a_definition | 20000 | ka | 11.09 ns | 0.291 ns | 0.311 ns | - | — |
| Query_with_a_handle_per_request | 20000 | ka | 126,733.19 ns | 2,513.107 ns | 2,350.762 ns | 15088 B | — |
| Query_with_a_held_handle | 20000 | ka | 132,294.32 ns | 2,629.299 ns | 6,350.052 ns | 15088 B | — |
