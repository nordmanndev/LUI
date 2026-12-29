# Benchmarks

> The measured numbers behind the performance targets of the repository. Every
> number here comes from a run on a stated machine; a number without a machine
> is a rumour.
>
> The **targets** live in one file —
> [`tests/Nordmann.LUI.Testing/Budgets/budgets.json`](../tests/Nordmann.LUI.Testing/Budgets/budgets.json)
> (ADR-0056). The tables below show them beside the numbers that were measured
> against them; a test holds the two together.
>
> This page is **the picture of today**: the targets and what was last measured against them, the rules, the
> corpora, the machine, the lane, and the tables of the last benchmark run. **The records by issue** — every run
> with its day, its machine and its numbers — are in [`benchmarks-history.md`](./benchmarks-history.md).

## Status

**Every target of ADR-0020 is met by what was measured** — the latency targets in the scenario of the entries the word list has (1,908,798,
not the three million of the scenario, #176) ([PR-009](./benchmarks-history.md#results-the-budgets-of-adr-0020-pr-009),
ADR-0020) — three of them as draft 2 set them, five as the owner
stated them anew after the measurement (2026-11-04, ADR-0010, ADR-0020). The table is the output of
`BudgetPerformance`, which asserts every row. The allocation was lowered to its target (ADR-0032) and measured again
on 2026-11-06: 46 / 51 KB. The benchmark project (`benchmarks/Nordmann.LUI.Benchmarks/`) measures the code on the same
corpus.

| Target | Measured at the scenario | Limit |
|---|---:|---:|
| query p50 | 0.87 ms (the lane of 2026-11-19, run 9) | ≤ 2 ms |
| query p95, 1–4 characters | ≤ 1.7 ms (2026-11-19) | ≤ 5 ms |
| query p95, 5–8 characters | ≤ 4.5 ms (2026-11-19) | ≤ 20 ms |
| query with correction p95 | 8.4 ms (2026-11-19) | ≤ 35 ms |
| allocation p50 / p95 | 20 / 44 KB (2026-11-19) | ≤ 60 / ≤ 100 KB |
| single write p95 | 0.51–0.78 ms (2026-11-05) | ≤ 1 ms |
| build of 3 M | 120.4 s on the machine of the record, 165.1–172.9 s on the machine of the report (1,908,798 entries — the whole corpus of the repository); at 3 M on 2026-11-04: 172.5–174.2 s on one container, 194.9–205.9 s on the next (`Sync`, batches of 1,000,000) | ≤ 180 s (#32) |
| typo dictionary of 685,739 words (corpus `words.txt`) | 194 MB, 4.0–5.2 s (2026-11-19, the container of the round) | ≤ 200 MB, ≤ 10 s |
| typo dictionary of two errors, 685,739 words (corpus `words.txt`) | 388 MB (2026-11-19) | ≤ 420 MB |
| file of 1 M titles | 243 MB (2026-11-19) | ≤ 500 MB |

The lane of 2026-11-19 ran on a hosted runner (Ubuntu 24.04, 4 cores, .NET 10.0.15) with the scenario `other`: the sizes are
asserted, the times are reported. The earlier numbers of this table (the CI machine, 1.34–1.71 ms and so on) stand in the
older records in [the history](./benchmarks-history.md).

**The older records of [the history](./benchmarks-history.md) were measured on the corpus that was generated.** Since ADR-0059 the corpus is a file in the
repository, and the corpora have their own sizes: the words corpus has 1,908,798 entries, so the **scenario of three
million entries does not exist** in it. A budget below its scenario is **reported, not asserted** — except the allocation of a
query, which is asserted at every number of entries since #456. The numbers of the
table are the ones of the runs of 2026-11-04 to 2026-11-12, and **the counts of the budgets of ADR-0020 are re-decided
against the measured corpora in the next round**. Nothing here is quietly lowered: the file of the budgets still names
3,000,000 entries, and the run says that it did not reach them.

The dictionary of two errors is the one the **distance `TwoErrors`** builds (ADR-0054): the promise of 200 MB belongs to
the dictionary of one error, and the two-error dictionary measures **388 MB** — 188 MB more than the target of ADR-0020 allows
(≤ 200 MB). That is a **miss of the old promise** — it is written down as one, in the ADR of the typo distance and in
[`docs/typo-dictionary.md`](typo-dictionary.md). The limit of the file was first set to the 240 MB measured on the list of `tools/fetch-wordlist.sh`, then to 260 MB
(owner, 2026-11-14, issue #175). The first measurement against it (issue #242, 2026-11-19) gave **388 MB** — and the same
code gives 194 MB for one error, not the 138 MB of the record. The owner set the limit to the measurement, **420 MB** (+ 8 %),
and the record to 194 and 388 MB. **Issue #246 found why:** the budgets are measured on the corpus `words.txt` (since #123),
the records of 2026-11-12 on the list of `tools/fetch-wordlist.sh` — another German word list, with shorter words. On that list
the same code gives 138 MB and 241 MB today, on the corpus 194 MB and 388 MB; neither the runtime, the GC nor the machine changes
them ([the typo dictionary](typo-dictionary.md#2-what-every-distance-costs)). The older records in [the history](./benchmarks-history.md) keep the numbers of their day.

## The targets

These are the goals of the file of the budgets, in the order of the file. They are written down here as well, so that
the measurement has something to contradict.

| Measurement | Scenario | Target |
|---|---|---|
| Query without correction | 3 M entries, inputs of 1–8 characters | p50 ≤ 2 ms; p95 ≤ 5 ms for 1–4 characters, ≤ 20 ms for 5–8 |
| Query with typo correction | 3 M entries, a beginning with one typo | p95 ≤ 35 ms |
| Allocation per query | 3 M entries, inputs of 1–8 characters, the candidate budget of 500 | p50 ≤ 60 KB, p95 ≤ 100 KB |
| `Upsert` / `UpdateWeight` / `Remove` | one at a time, own transaction | p95 ≤ 1 ms |
| Build-up | 3 M entries, `Embedded`, a first load by `Sync` | ≤ 3 min |
| Typo dictionary | 685,739 distinct words | ≤ 200 MB, build ≤ 10 s |
| Typo dictionary, two errors | 685,739 distinct words | ≤ 420 MB |
| File size | 1 M titles of 36 characters on average, `MultiWord` | ≤ 500 MB including the content table |

The query p95, the correction, the allocation, the file size and the build were stated anew by the owner on 2026-11-04
after they were measured (ADR-0010, ADR-0020): a **loosening**, written down as such. The targets of draft 2 were p95
≤ 5 ms for every length, the correction ≤ 10 ms, ≤ 250 KB, ≤ 300 MB, ≤ 3 min.

## The rules for a number in this file and in the history

1. **The machine is named.** CPU, cores, RAM, OS, .NET version, SQLite version.
2. **The corpus is named — and it names itself.** The corpus is a file in the
   repository (ADR-0059); its header names the source, the licence, the snapshot
   date, the number of entries, the format and the kind. A corpus that is
   generated is not named: it is a different one on every run.
3. **Old and new are measured alternately**, and the **median** is taken. One
   machine, one load budget — a single run tells you more about the weather
   than about the code.
4. **Hits and misses are counted separately.** A p95 over a corpus where
   nothing matches measures a different thing than a p95 over a corpus where
   everything matches.
5. **A target that is missed gets written down as missed**, with the reason.
   The target is not quietly lowered.

## The corpora

The corpus of a measurement is a **file in the repository** (ADR-0059), not something that is generated at the
start of a run. The file name is the identity; there is no manifest. Two files, gzip-compressed, in
[`tests/TestData/corpora/`](../tests/TestData/corpora):

| File | Entries | Format | Kind | Source | Licence | Snapshot |
|---|---:|---|---|---|---|---|
| [`words.txt.gz`](../tests/TestData/corpora/words.txt.gz) | 1,908,798 | `text⇥weight` | single words | [`kkrypt0nn/wordlists`](https://github.com/kkrypt0nn/wordlists), `wordlists/languages/german.txt` | none stated by the repository for the lists it gathers itself — the owner accepted that | 2026-11-12 |
| [`wiki-titles.tsv.gz`](../tests/TestData/corpora/wiki-titles.tsv.gz) | 1,000,000 (the first of the 5,167,623 of the source) | `text⇥weight` | titles | [`dumps.wikimedia.org`](https://dumps.wikimedia.org/dewiki/latest/dewiki-latest-all-titles.gz) | **CC BY-SA 4.0** + GFDL | 2026-11-12 |

Three rules hold for every corpus:

- **The header is a block of comment lines at the top of the file, ended by an empty line.** It names the source, the
  licence, the snapshot date, the number of entries, the format and the kind. **A `#` inside an entry is data**: a film
  title that begins with `#` is a title. The **format** is machine-readable — the list of the columns of an entry, the
  meaning of the weight stands in a `note:` — and **the reader checks it**: a file whose header names a format that does
  not fit its entries, or a format nobody knows, is refused.
- **The order of the entries is the SHA-256 of their text.** A **prefix is therefore always a representative sample**,
  never the alphabetically first *n* — that was the bug of the old generator, whose prefix of 200,000 entries held
  nothing but the letters a to f.
- **The weight belongs to the file.** Both files carry the derived weight of their text,
  `1 + floor(9999 · (1 − u)³)` with `u` the first four bytes of the SHA-256, computed in exact integer arithmetic. The
  format also allows a weight of the file's own and, in a third column, a context that is not indexed — no file of the
  repository uses it today.

The **budgets** name the corpus of each target
([`tests/Nordmann.LUI.Testing/Budgets/budgets.json`](../tests/Nordmann.LUI.Testing/Budgets/budgets.json),
ADR-0056), and a measurement takes the corpus of the budget whose target it measures. The scenario of the run
(`tests/Nordmann.LUI.Performance.Tests/performance.scenario.json`) carries the prefix length, the batch, the minimum
weight and the machine — and no corpus: the corpus is not named twice.

**What is not in the repository, and why.** The books of the Amazon scrape (1,601 titles), the German names (27,273)
and the Cologne first names (9,620): below the floor of 100,000 entries. The street addresses (5,858,056 measured): a
street address is a *lookup*, not a string somebody types into an autocomplete — a corpus is made of search strings. The
list of all `.de` domains: DENIC hands out no zone files to third parties. The raw rows of the names dataset
(6,040,701 German rows, one per person): personal data of identifiable people (C-413/23). **The line is the name
level:** *Müller is rank 1 in Germany* says nothing about a person and is published; *Sven Liebscher, M, DE* is a person
and is not.

**Two corpora, not four** (issue #457). The places of GeoNames (5,779,011) and the film titles of IMDb (652,001) were
in the repository until 2026-12-29: one unit test read each of them and no budget, benchmark or measurement did, for
90 MB of every checkout. The titles of the Wikipedia are cut to their first million in the order of the hash — the
budget of the file size reads a million, the benchmarks 200,000, and a prefix of the whole file and the cut file are
the same entries. The checkout carries 26 MB of corpora instead of 162 MB; the files of before are in the history of
the repository.

**Rebuild them.** [`tools/make-corpora.py`](../tools/make-corpora.py) writes the two files: it fetches the sources
if they are missing, sorts the entries by the hash of their text, and writes the header of each file. The count in the
header is the count of the file — the builder counts the entries while it streams them.

```bash
python3 tools/make-corpora.py /tmp/corpora-src tests/TestData/corpora --snapshot 2026-11-12
```

## The measurement machine

The reference measurements were taken on 2026-11-01 on an Intel Xeon
2.1 GHz, 4 cores, 16 GB RAM, Ubuntu 24.04, .NET 10.0.14, SQLite 3.53.3, with
the database in the page cache.

The numbers this repository publishes come from the machine the CI ran on —
which is a smaller one. The difference is stated, not hidden.

The seven reports of `benchmarks/results/` are from the run of **2026-12-03** (issue #275, see the end of [The budget of 0.4.0](./benchmarks-history.md#the-budget-of-040-issue-275)):
one run on one machine, an Intel Xeon 2.1 GHz, 4 cores, Ubuntu 24.04, .NET 10.0.14 (SDK 10.0.403). Before them, the five reports of the
round of 0.3.0 were measured on **2026-11-19** in one run on one machine (a test requires it): the container of that round
(0.3.0) — an Intel Xeon 2.3 GHz, 4 cores, Ubuntu 24.04, .NET 10.0.14 — **not** the machine
of the earlier reports. Those five differed from the older ones in three things at once: the machine, the code of the round (#173, #174, #170),
and the fixture, which has the typo tolerance since #179 (the lines of the correction found nothing before: `Hits = 0`, the
uncorrected path). A line of the new reports is not a comparison with a line of the old ones. The corrected query of the
older runs in [the history](./benchmarks-history.md#the-benchmarks) (97 / 257 / 481 / 117 µs) is from the days of 2026-11-04, when the correction was measured on another
fixture.

**What the column "CI 99.9 %" is.** BenchmarkDotNet calls it "Error"; its legend says "Half of 99.9% confidence interval". It is
the half width of the confidence interval of the **mean** — how well the mean of this run is known — and **not** a spread of
the single measurements and not a percentile (a `Mean` of 300 µs with `CI 99.9 %` 12 µs is "the mean of this run lies between
288 and 312 µs with 99.9 % confidence", not "a query takes 300 ± 12 µs"). It says nothing about the next run: the performance audit of
2026-11-13/14 (issue #168) found two runs of the same benchmark class on the same class of machine that differed by a factor
of 1.55–1.66 in the latency, with the allocation equal to the byte (that is its finding — the reports of this repository
do not hold both runs). A latency line is therefore quoted with its run — the report names the date, the number of
measurements per case, the machine, the journal mode and the disk, and the number is quoted with them.

Every report names the **disk** its databases lived on (`[Disk]`, since #178): a write waits for the disk — the write
benchmark measured 1.85 ms per entry on a network file system and 0.225 ms on a local disk — and a test fails on a report
that was measured on a network disk. `tools/benchmarks.sh` puts the databases on a local disk (and copies the whole
repository there first, if it is on a network file system).

## The lane

The targets of ADR-0020 run on a schedule of their own
(`.github/workflows/performance.yml`, ADR-0041): **every week** — Monday at 03:17 UTC — and by hand when
somebody wants to see it. A number that changes every night is a number nobody reads twice; the schedule runs on the
default branch, so the number of the week is the stable line of `main`, and a branch is measured by hand (issue #124,
ADR-0060). The lane writes the scenario of the run into
`tests/Nordmann.LUI.Performance.Tests/performance.scenario.json` and then runs the budgets of the
measurement layer (ADR-0058). It fetches nothing: the corpora are files in the repository (ADR-0059), so the lane
measures the files that are checked in. The word list of the parity is a different thing — the lane of the CI fetches
it, and the fetch is the guard that fails loudly when the list is not the one of 685,829 lines.

**The lane leaves its numbers behind** (issue #177). The step summary of a run is gone after the run, and the last record of
the repository was the one of 2026-11-12 — nobody noticed. Now `tools/perf-record.sh` makes a file of the `[perf]` lines of
the run, with the **date**, the **iteration** (the number of the run and its attempt), the commit, the machine of the scenario
and the **disk**, and a job of its own, `record`, puts it in `docs/benchmarks-latest.md` on the branch **`perf/latest`** — a
branch for a person to look at, not `main` or the branch of a Feature. The job that runs the code of the repository
can only read; the job that can write runs none of it and takes the text of the run through the environment. A run without a
single `[perf]` line writes no record (the old one stays), and a test holds all of this. The file is the record of the
**last** run; the history of the lane is the history of that branch. `docs/benchmarks.md` stays the record of what the numbers
mean; `docs/benchmarks-latest.md` is the number of the week.

The lane runs on a shared runner — not on the machine of the record. That changes what a target means there:

| Kind of target | On the machine of the record | On the lane |
|---|---|---|
| a **size** — bytes: the allocation, the memory of the dictionary, the file | asserted | **asserted** — the bytes are the bytes |
| a **time** — the query, the write, the build | asserted | **reported** — a time belongs to the machine it was measured on |

The machine of a run is a member of the scenario file: `"machine": "measurement"` is the machine of the record and
asserts everything, as before, `"machine": "other"` is another one. The lane writes `"other"` on purpose, and the
summary of its run says which machine it was. A size that is missed fails the lane; a time that is missed in the
lane stands in the log with the machine named.

The numbers of the lane are **not** the numbers of this file: a runner is smaller and louder than the machine of the
record. What the lane decides is whether the sizes still hold.

**The first run** (2026-11-09, `7ea9e77`, a hosted `ubuntu-24.04` with 4 cores, 15 GB and 85 GB of free disk; issue #99):
every target that applies was met, the times as reported numbers. The query p50 was 0.87 ms, the p95 for 5–8
characters 9.04 ms, the corrected p95 20.64 ms. The allocation p50 was 45.6 KB and p95 51.0 KB. The build of 3 M
entries took 148.5 s, and the typo dictionary of the whole list took 1.95 s and 138 MB. The tests took 8.3 minutes;
the lane is sized by that: a timeout of 30 minutes, a hang timeout of 20.

The one red was the lane's, not the library's. The target of one million titles built three million, because
The `entries` of 3,000,000 of the single-word index also enlarged the titles scenario. Its file of 1,309 MB is
≈ 436 MB per million, under the 500 MB of the target. A run now never builds more than the scenario of its target.

## The tables of the run

The tables of the BenchmarkDotNet run are **generated** from BenchmarkDotNet's own reports in
[`benchmarks/results/`](../benchmarks/results/). They stand here, between two markers, and a test
(`BenchmarkTablesTests`) fails when the tables and the reports differ: a number here always has a run behind it. The
README links to this section (the tables stood in it from 2026-11-06 to 2026-12-29, ADR-0039). **Every line names the
number of hits its query found** — a line without it can measure nothing and look healthy (the input `ka` found nothing
in the report of the day), and a line that measures no query says so with a dash (issue #124). Run them again with
`tools/benchmarks.sh`. What the columns of a report mean is written down where they were decided
([the report of the run](./benchmarks-history.md#the-report-of-the-run-issue-124-adr-0060)).

<!-- benchmarks:begin -->
<!-- generated by BenchmarkTablesTests from benchmarks/results/ — do not edit by hand -->

```text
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

#### A query

One query through the whole pipeline: the prefix path for one and two characters, FTS5 from three — Entries = 200000, Candidates = 500, Order = Start/Sim, Similarity = JaroWinkler, Correction = False. `QueryBenchmarks`.

| Method | Corpus | Input | Source | Mean | CI 99.9 % | Allocated | Hits |
|---|---|---|---|---:|---:|---:|---:|
| Search | titles | apfelkuc | Embedded | 117.4 μs | 2.34 μs | 4.58 KB | 0 |
| Search | titles | apfelkuc | Linked | 139.6 μs | 2.71 μs | 4.7 KB | 0 |
| Search | titles | b | Embedded | 203.1 μs | 2.58 μs | 15.35 KB | 500 |
| Search | titles | b | Linked | 503.4 μs | 9.83 μs | 43.77 KB | 500 |
| Search | titles | haus | Embedded | 711.3 μs | 14.20 μs | 51.5 KB | 500 |
| Search | titles | haus | Linked | 866.7 μs | 17.08 μs | 114.3 KB | 500 |
| Search | titles | ka | Embedded | 202.1 μs | 3.45 μs | 15.2 KB | 500 |
| Search | titles | ka | Linked | 534.5 μs | 10.61 μs | 43.19 KB | 500 |
| Search | words | apfelkuc | Embedded | 166.4 μs | 3.08 μs | 5.96 KB | 1 |
| Search | words | apfelkuc | Linked | 177.1 μs | 3.51 μs | 6.08 KB | 1 |
| Search | words | b | Embedded | 200.4 μs | 3.98 μs | 15.1 KB | 500 |
| Search | words | b | Linked | 454.4 μs | 8.81 μs | 40.16 KB | 500 |
| Search | words | haus | Embedded | 807.3 μs | 15.94 μs | 41.96 KB | 500 |
| Search | words | haus | Linked | 774.8 μs | 14.91 μs | 42.13 KB | 500 |
| Search | words | ka | Embedded | 197.7 μs | 2.88 μs | 15.04 KB | 500 |
| Search | words | ka | Linked | 474.1 μs | 9.38 μs | 40.23 KB | 500 |

#### A query with a payload

One query of twenty hits on two indexes of the same entries, one without a payload type and one whose payload is a record of five fields, about 200 bytes of JSON (ADR-0074); the baseline is the query without payload, so the ratio of the report is the cost of the payload — Entries = 200000, Candidates = 500, Order = Start/Sim, Similarity = JaroWinkler, Correction = False, Source = Embedded. `PayloadQueryBenchmarks`.

| Method | Corpus | Input | Mean | CI 99.9 % | Allocated | Hits |
|---|---|---|---:|---:|---:|---:|
| Search_without_payload | titles | haus | 727.5 μs | 15.60 μs | 51.52 KB | 500 |
| Search_with_payload | titles | haus | 840.3 μs | 41.77 μs | 66.52 KB | 500 |
| Search_without_payload | titles | ka | 199.7 μs | 1.77 μs | 15.2 KB | 500 |
| Search_with_payload | titles | ka | 227.5 μs | 3.81 μs | 30.32 KB | 500 |
| Search_without_payload | words | haus | 968.9 μs | 44.63 μs | 41.98 KB | 500 |
| Search_with_payload | words | haus | 936.7 μs | 32.86 μs | 56.76 KB | 500 |
| Search_without_payload | words | ka | 207.8 μs | 4.13 μs | 15.05 KB | 500 |
| Search_with_payload | words | ka | 227.5 μs | 3.24 μs | 30.05 KB | 500 |

#### The settings of a query

The budget of the candidates, the order of the ranking, the measure of the similarity and the correction on and off — each of them is measured, not described — Corpus = words, Entries = 200000, Input = haus, Source = Embedded. `SettingsBenchmarks`.

| Method | Candidates | Order | Similarity | Correction | Mean | CI 99.9 % | Allocated | Hits |
|---|---|---|---|---|---:|---:|---:|---:|
| Search | 500 | Start/Sim | JaroWinkler | False | 850.6 μs | 19.98 μs | 41.96 KB | 500 |
| Search | 500 | Start/Sim | JaroWinkler | True | 808.1 μs | 13.11 μs | 41.96 KB | 500 |
| Search | 500 | Start/Sim | Levenshtein | False | 864.7 μs | 17.19 μs | 41.96 KB | 500 |
| Search | 500 | Start/Sim | Levenshtein | True | 885.6 μs | 16.80 μs | 41.96 KB | 500 |
| Search | 500 | WeightOnly | JaroWinkler | False | 651.8 μs | 6.54 μs | 41.22 KB | 500 |
| Search | 500 | WeightOnly | JaroWinkler | True | 787.9 μs | 15.53 μs | 41.22 KB | 500 |
| Search | 500 | WeightOnly | Levenshtein | False | 644.3 μs | 2.94 μs | 41.22 KB | 500 |
| Search | 500 | WeightOnly | Levenshtein | True | 778.0 μs | 14.99 μs | 41.22 KB | 500 |
| Search | 2000 | Start/Sim | JaroWinkler | False | 1,846.0 μs | 34.19 μs | 185.15 KB | 1090 |
| Search | 2000 | Start/Sim | JaroWinkler | True | 1,924.4 μs | 36.55 μs | 185.15 KB | 1090 |
| Search | 2000 | Start/Sim | Levenshtein | False | 1,874.6 μs | 29.67 μs | 185.15 KB | 1090 |
| Search | 2000 | Start/Sim | Levenshtein | True | 2,019.7 μs | 38.94 μs | 185.15 KB | 1090 |
| Search | 2000 | WeightOnly | JaroWinkler | False | 1,503.2 μs | 29.77 μs | 184.29 KB | 1090 |
| Search | 2000 | WeightOnly | JaroWinkler | True | 1,832.7 μs | 35.99 μs | 184.29 KB | 1090 |
| Search | 2000 | WeightOnly | Levenshtein | False | 1,508.3 μs | 30.00 μs | 184.29 KB | 1090 |
| Search | 2000 | WeightOnly | Levenshtein | True | 1,750.3 μs | 13.89 μs | 184.29 KB | 1090 |

#### A query with a typo correction

A single-word index with typo tolerance, the dictionary built; the input has one typo — Corpus = words, Entries = 200000, Candidates = 500, Order = Start/Sim, Similarity = JaroWinkler, Correction = True, Source = Embedded. `CorrectionBenchmarks`.

| Method | Input | Mean | CI 99.9 % | Allocated | Hits |
|---|---|---:|---:|---:|---:|
| Search | bahmhof | 421.0 μs | 11.35 μs | 26 KB | 99 |
| Search | fusbal | 889.8 μs | 27.38 μs | 28.45 KB | 118 |
| Search | kartofel | 848.2 μs | 18.79 μs | 24.18 KB | 72 |
| Search | strasee | 1,859.3 μs | 37.07 μs | 43.37 KB | 402 |

#### A single write

One write in a transaction of its own — Entries = 200000. `WriteBenchmarks`.

| Method | Mean | CI 99.9 % | Allocated | Hits |
|---|---:|---:|---:|---:|
| UpdateWeight | 459.9 μs | 15.63 μs | 3.25 KB | — |
| UpsertTheSame | 194.6 μs | 3.88 μs | 4.51 KB | — |
| UpsertAnotherText | 494.9 μs | 11.82 μs | 4.51 KB | — |

#### Opening an index

What a request pays before its query (ADR-0075): `catalog.Index(definition)` after the first call, a query through a handle taken per request and the same query through a handle that is held — Entries = 20000, Input = ka. `OpenBenchmarks`.

| Method | Mean | CI 99.9 % | Allocated | Hits |
|---|---:|---:|---:|---:|
| Index_of_a_definition | 11.09 ns | 0.291 ns | - | — |
| Query_with_a_handle_per_request | 126,733.19 ns | 2,513.107 ns | 15088 B | — |
| Query_with_a_held_handle | 132,294.32 ns | 2,629.299 ns | 15088 B | — |

#### The search form and the similarity

Per text, no database: the normalisation of ADR-0005 and two similarity measures against `apfelku`; BenchmarkDotNet shortens a long text — `Gedec(...)useln [35]` is „Gedeckter Apfelkuchen mit Streuseln", `Größe(...)nahme [23]` „Größenänderungsmaßnahme". `TextBenchmarks`.

| Method | Text | Mean | CI 99.9 % | Allocated | Hits |
|---|---|---:|---:|---:|---:|
| SearchForm | Apfelkuchen | 60.16 ns | 1.279 ns | 144 B | — |
| JaroWinkler | Apfelkuchen | 58.32 ns | 1.151 ns | - | — |
| NgramDice | Apfelkuchen | 131.69 ns | 2.363 ns | - | — |
| SearchForm | Gedec(...)useln [35] | 149.05 ns | 2.535 ns | 240 B | — |
| JaroWinkler | Gedec(...)useln [35] | 106.05 ns | 2.126 ns | - | — |
| NgramDice | Gedec(...)useln [35] | 340.37 ns | 6.345 ns | - | — |
| SearchForm | Größe(...)nahme [23] | 132.21 ns | 1.388 ns | 320 B | — |
| JaroWinkler | Größe(...)nahme [23] | 95.70 ns | 1.959 ns | - | — |
| NgramDice | Größe(...)nahme [23] | 230.90 ns | 4.614 ns | - | — |

<!-- benchmarks:end -->

**Reading.** These are 200,000 entries on one thread, in the page cache — the code, not the scenario of ADR-0020. A query
takes 24 µs (two letters, the prefix path of a single-word index) to 1.1 ms (`haus` in titles: many candidates to
rank); its allocation follows the candidates it reads (#30). A correction costs one more search per correction tried.
A single write is a commit of its own; load a stock with `UpsertMany` or `Sync` instead.

---

```text
tools/fetch-wordlist.sh   # once: the full word list
tools/benchmarks.sh       # runs everything, copies the reports, renders the tables, runs the guard
```
