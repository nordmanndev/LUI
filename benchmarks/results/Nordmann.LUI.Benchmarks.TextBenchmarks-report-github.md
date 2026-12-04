```

BenchmarkDotNet v0.15.8, Linux Ubuntu 24.04.5 LTS (Noble Numbat)
Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
.NET SDK 10.0.403
  [Host]     : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4
  DefaultJob : .NET 10.0.14 (10.0.14, 10.0.1426.52326), X64 RyuJIT x86-64-v4


  [Run]      : 2026-12-03, the measurements per case: 13–73
  [Machine]  : Intel Xeon Processor 2.10GHz, 1 CPU, 4 logical and 4 physical cores
  [Journal]  : wal
  [Disk]     : ext4, local — /tmp/lui-bench.dCNJ0e/tmp
```
| Method | Text | Mean | CI 99.9 % | StdDev | Median | Gen0 | Allocated | Hits |
|------------ |--------------------- |----------:|---------:|---------:|----------:|-------:|----------:|---:|
| SearchForm | Apfelkuchen | 60.16 ns | 1.279 ns | 1.571 ns | 59.96 ns | 0.0010 | 144 B | — |
| JaroWinkler | Apfelkuchen | 58.32 ns | 1.151 ns | 2.867 ns | 57.28 ns | - | - | — |
| NgramDice | Apfelkuchen | 131.69 ns | 2.363 ns | 2.321 ns | 131.88 ns | - | - | — |
| SearchForm | Gedec(...)useln [35] | 149.05 ns | 2.535 ns | 2.117 ns | 148.73 ns | 0.0017 | 240 B | — |
| JaroWinkler | Gedec(...)useln [35] | 106.05 ns | 2.126 ns | 2.611 ns | 104.99 ns | - | - | — |
| NgramDice | Gedec(...)useln [35] | 340.37 ns | 6.345 ns | 6.232 ns | 339.75 ns | - | - | — |
| SearchForm | Größe(...)nahme [23] | 132.21 ns | 1.388 ns | 1.159 ns | 131.68 ns | 0.0021 | 320 B | — |
| JaroWinkler | Größe(...)nahme [23] | 95.70 ns | 1.959 ns | 3.533 ns | 94.50 ns | - | - | — |
| NgramDice | Größe(...)nahme [23] | 230.90 ns | 4.614 ns | 6.763 ns | 227.67 ns | - | - | — |
