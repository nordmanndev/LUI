# Benchmarks

> The measured numbers behind the performance targets of the repository. Every
> number here comes from a run on a stated machine; a number without a machine
> is a rumour.
>
> The **targets** live in one file —
> [`tests/Nordmann.LUI.Testing/Budgets/budgets.json`](../tests/Nordmann.LUI.Testing/Budgets/budgets.json)
> (ADR-0056). The tables below show them beside the numbers that were measured
> against them; a test holds the two together.

## Status

**Every target of ADR-0020 is met by what was measured** — the latency targets in the scenario of the entries the word list has (1,908,798,
not the three million of the scenario, #176) (PR-009,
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
older records below.

**The numbers below were measured on the corpus that was generated.** Since ADR-0059 the corpus is a file in the
repository, and the corpora have their own sizes: the words corpus has 1,908,798 entries, so the **scenario of three
million entries does not exist** in it. A budget below its scenario is **reported, not asserted** — the numbers of the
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
them ([the typo dictionary](typo-dictionary.md#2-what-every-distance-costs)). The older records below keep the numbers of their day.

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

## The rules for a number in this file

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
start of a run. The file name is the identity; there is no manifest. Four files, gzip-compressed, in
[`tests/TestData/corpora/`](../tests/TestData/corpora):

| File | Entries | Format | Kind | Source | Licence | Snapshot |
|---|---:|---|---|---|---|---|
| [`words.txt.gz`](../tests/TestData/corpora/words.txt.gz) | 1,908,798 | `text⇥weight` | single words | [`kkrypt0nn/wordlists`](https://github.com/kkrypt0nn/wordlists), `wordlists/languages/german.txt` | none stated by the repository for the lists it gathers itself — the owner accepted that | 2026-11-12 |
| [`places.tsv.gz`](../tests/TestData/corpora/places.tsv.gz) | 5,779,011 | `text⇥weight⇥context` | titles | [`download.geonames.org/export/dump/`](https://download.geonames.org/export/dump/) — `allCountries.txt`, `countryInfo.txt`, `admin1CodesASCII.txt`, `admin2Codes.txt` | **CC BY 4.0** | 2026-11-12 |
| [`movies.tsv.gz`](../tests/TestData/corpora/movies.tsv.gz) | 652,001 | `text⇥weight` | titles | [`datasets.imdbws.com`](https://datasets.imdbws.com/#help) — `title.basics.tsv`, `title.ratings.tsv` | the **non-commercial** IMDb datasets | 2026-11-12 |
| [`wiki-titles.tsv.gz`](../tests/TestData/corpora/wiki-titles.tsv.gz) | 5,167,623 | `text⇥weight` | titles | [`dumps.wikimedia.org`](https://dumps.wikimedia.org/dewiki/latest/dewiki-latest-all-titles.gz) | **CC BY-SA 4.0** + GFDL | 2026-11-12 |

Three rules hold for every corpus:

- **The header is a block of comment lines at the top of the file, ended by an empty line.** It names the source, the
  licence, the snapshot date, the number of entries, the format and the kind. **A `#` inside an entry is data**: a film
  title that begins with `#` is a title. The **format** is machine-readable — the list of the columns of an entry, the
  meaning of the weight stands in a `note:` — and **the reader checks it**: a file whose header names a format that does
  not fit its entries, or a format nobody knows, is refused.
- **The order of the entries is the SHA-256 of their text.** A **prefix is therefore always a representative sample**,
  never the alphabetically first *n* — that was the bug of the old generator, whose prefix of 200,000 entries held
  nothing but the letters a to f.
- **The weight belongs to the file.** The places carry their population, the films their votes; the words and the
  Wikipedia titles carry the derived weight of their text, `1 + floor(9999 · (1 − u)³)` with `u` the first four bytes
  of the SHA-256, computed in exact integer arithmetic.

The **budgets** name the corpus of each target
([`tests/Nordmann.LUI.Testing/Budgets/budgets.json`](../tests/Nordmann.LUI.Testing/Budgets/budgets.json),
ADR-0056), and a measurement takes the corpus of the budget whose target it measures. The scenario of the run
(`tests/Nordmann.LUI.Performance.Tests/performance.scenario.json`) carries the prefix length, the batch, the minimum
weight, the optimization, the machine and the database — and no corpus: the corpus is not named twice.

**What is not in the repository, and why.** The books of the Amazon scrape (1,601 titles), the German names (27,273)
and the Cologne first names (9,620): below the floor of 100,000 entries. The street addresses (5,858,056 measured): a
street address is a *lookup*, not a string somebody types into an autocomplete — a corpus is made of search strings. The
list of all `.de` domains: DENIC hands out no zone files to third parties. The raw rows of the names dataset
(6,040,701 German rows, one per person): personal data of identifiable people (C-413/23). **The line is the name
level:** *Müller is rank 1 in Germany* says nothing about a person and is published; *Sven Liebscher, M, DE* is a person
and is not.

**Rebuild them.** [`tools/make-corpora.py`](../tools/make-corpora.py) writes the four files: it fetches the sources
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

The seven reports of `benchmarks/results/` are from the run of **2026-12-03** (issue #275, see the end of "The budget of 0.4.0"):
one run on one machine, an Intel Xeon 2.1 GHz, 4 cores, Ubuntu 24.04, .NET 10.0.14 (SDK 10.0.403). Before them, the five reports of the
round of 0.3.0 were measured on **2026-11-19** in one run on one machine (a test requires it): the container of that round
(0.3.0) — an Intel Xeon 2.3 GHz, 4 cores, Ubuntu 24.04, .NET 10.0.14 — **not** the machine
of the earlier reports. Those five differed from the older ones in three things at once: the machine, the code of the round (#173, #174, #170),
and the fixture, which has the typo tolerance since #179 (the lines of the correction found nothing before: `Hits = 0`, the
uncorrected path). A line of the new reports is not a comparison with a line of the old ones. The corrected query of the
older runs below (97 / 257 / 481 / 117 µs) is from the days of 2026-11-04, when the correction was measured on another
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

---

## Results: the single-word index (PR-003)

Run on **2026-11-02**. Machine: Intel Xeon @ 2.80 GHz, **4 cores**, 15 GB RAM,
Ubuntu 24.04, .NET 10.0.14 (SDK 10.0.114), SQLite 3.53.3
(`Microsoft.Data.Sqlite` 10.0.14), the database on a local disk and in the
page cache. This is a cloud VM; the reference machine of the measurements
above is a 2.1 GHz Xeon with the same core count, so the two are comparable.

**Corpus.** The 685,829 words of the German word list (CC0,
`tools/fetch-wordlist.sh`), then compounds of two random words — the first
capitalised — up to the number of entries. Weights: a long tail
(`1 + 10⁶·u³`, `u` uniform), seed 42. The compound corpus is **dense in
trigrams**: 3 M entries from 685 k words means 2.3 M compounds.

**Queries.** 2,000 inputs per run, seed 7: two thirds the *beginning* of a
random entry, one third a piece from its *middle*, 1–8 characters (about 250
per length), warmed with 500 queries first. Default options: 20 hits, 500
candidates, `WordStartThenSimilarity`, Jaro-Winkler. One query is
`index.Query(input).Execute()`, measured in-process on one thread.

**Reproduce.**

```bash
# the corpus is in the repository (ADR-0059): there is nothing to fetch
# the scenario of the run is a file: set "prefixLength" to 3000000 in it, then
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter QueryPerformance \
  --logger "console;verbosity=detailed"
# the member "database" keeps the database, so that the next run skips the build
```

### The query

| Entries | p50 | p95 | max | allocation p50 / p95 |
|---:|---:|---:|---:|---:|
| 200,000 | **0.86 ms** | **2.2 ms** | 4.0 ms | 58 KB / 235 KB |
| 1,000,000 | 2.02 ms | 7.4 ms | 25 ms | 63 KB / 267 KB |
| 3,000,000 | 3.57 ms | 26.5 ms | 120 ms | 79 KB / 290 KB |
| *target (ADR-0020), 3,000,000* | *≤ 2 ms* | *≤ 5 ms* | | *≤ 250 KB* |

**After the join was moved to the primary key** (`doc_id = f.rowid & 4294967295`
instead of a seek on `s_rowid`, ADR-0006),
same index, same queries: 200,000 entries p50 **0.82 ms**, p95 **1.8 ms**;
1,000,000 entries p50 **1.39 ms**, p95 **6.1 ms**. The 3,000,000 row above was
measured before and has not been repeated.

By length of the input (p50 / p95, ms), before that change:

| Chars | 200 k | 1 M | 3 M |
|---:|---:|---:|---:|
| 1 | 0.96 / 1.5 | 1.15 / 1.7 | 1.41 / 2.1 |
| 2 | 0.79 / 1.4 | 1.01 / 1.9 | 1.34 / 2.2 |
| 3 | 1.44 / 2.4 | 1.99 / 3.0 | 2.34 / 3.5 |
| 4 | 1.40 / 2.4 | 2.44 / 4.4 | 3.29 / 7.7 |
| 5 | 0.73 / 2.4 | 2.72 / 6.4 | 4.85 / 14.2 |
| 6 | 0.61 / 2.0 | 2.52 / 9.0 | 7.83 / 25.8 |
| 7 | 0.68 / 2.2 | 3.09 / 10.6 | 10.62 / 33.6 |
| 8 | 0.81 / 1.9 | 3.75 / 10.9 | 14.42 / 48.8 |

**Reading.** The prefix path (1–2 characters) is a range scan and stays at
≈ 1.4 ms / 2.2 ms even at 3 M. From three characters the time is FTS5's: the
slowest queries spend 99.5 % of their time in the candidate statement (ranking
0.4 ms, payload 0.3 ms). A phrase made of frequent trigrams with few matches
walks the posting lists to the end — see ADR-0010 for the mechanism and the
measured alternatives (no join, `AND` of trigrams: no change).

**The target is missed at 3 M** — p50 by a factor of 1.8, p95 by a factor of 5 —
**and held at 200 k.** At 1 M the median is on the line and the p95 is 1.5×
over. The allocation target holds at the median at every size.

**What was checked afterwards** (ADR-0010, "Follow-up measurement"): the
plan, the indexes and the ordering follow ADR-0008. The same texts
loaded in rowid order are 3× faster to query (warm) and 8× faster to build than
the row-by-row index measured above; whether that carries over to the cold p95
is shown in ADR-0010: **bulk-built and merged, the 3 M index answers at p50
1.3–1.8 ms and p95 13.5 ms, and builds in about 100 s** (the targets: ≤ 2 ms,
≤ 5 ms, ≤ 3 min). SQLite settings (memory map, cache, page size, FTS5 `pgsz`,
journal mode) change nothing.

#### A query that the weight alone orders (issue #344)

`LuiRankingOrder.WeightOnly` without a typo correction uses no text of a candidate: the rowid of a candidate is its rank. An
embedded index reads the search index alone for such a query — the rowids, without a look into the content table — and the
text of the hits with the hits. The count of the candidates (`CandidatesConsidered`, `Truncated`) is a field of the result, so
the candidates are still read up to the budget; what goes is their text. A linked index checks every candidate against its
text as it is now and is unchanged.

200,000 entries of the German word list, embedded, `long` keys, the defaults (500 candidates, 20 hits); the multi-word index
holds two words per entry. `haus` 2,000 times, and 400 inputs of 3 to 6 characters (the beginnings of random words) 5 times
each. `main` and the branch alternating, two runs each, one session, the container of this round, 4 cores, Release;
microseconds, base / head, both runs:

| Query | Candidates | p50, base | p50, head | p95, base | p95, head | Allocated, base | Allocated, head |
|---|---:|---:|---:|---:|---:|---:|---:|
| single-word, `haus`, weight alone | 268 | 513 / 540 | 389 / 405 | 810 / 683 | 451 / 474 | 25.0 KB | 13.5 KB |
| single-word, 400 inputs, weight alone | 238 | 443 / 483 | 208 / 215 | 890 / 1,018 | 444 / 459 | 23.4 KB | 12.7 KB |
| multi-word, `haus`, weight alone | 500 | 1,336 / 1,359 | 512 / 520 | 1,430 / 1,543 | 628 / 608 | 48.3 KB | 14.2 KB |
| multi-word, 400 inputs, weight alone | 292 | 734 / 762 | 321 / 316 | 1,318 / 1,390 | 863 / 835 | 33.8 KB | 13.9 KB |
| single-word, 400 inputs, the default order | 238 | 583 / 638 | 587 / 605 | 1,065 / 1,224 | 1,090 / 1,148 | 24.1 KB | 24.1 KB |
| multi-word, 400 inputs, the default order | 292 | 996 / 1,025 | 1,019 / 1,064 | 1,666 / 1,713 | 1,671 / 1,817 | 34.5 KB | 34.5 KB |

The query by the weight alone takes a quarter less to less than half the time — about half over the 400 inputs — and
allocates about half the memory (the multi-word one less than a third for an input with 500 candidates); the default order is
the same statement as before, and takes what it took.

### The write

One call, own transaction (a connection from the pool of the provider, ADR-0070: before it the catalog held a writer connection — a single `Upsert` was about 2,5 times faster then, a batch and a sync the same), over the
index above; 500 calls, a third each `UpdateWeight`, `Upsert` of an existing
key and `UpdatePriority`:

| Entries | p50 | p95 | target p95 |
|---:|---:|---:|---:|
| 200,000 | 0.18 ms | **1.0 ms** | ≤ 1 ms |
| 1,000,000 | 0.26 ms | 5.7 ms | ≤ 1 ms |
| 3,000,000 | 0.28 ms | 2.6 ms | ≤ 1 ms |

The median is a fifth of a millisecond at every size; the p95 is the FTS5
segment merges that a write now and then triggers. **Missed at 1 M and 3 M.**

#### Many weights in one call (issue #339)

`UpdateWeightMany` against a call of `UpdateWeight` for each change (ADR-0094): 200,000 entries of the German word list,
single-word, `long` keys; the container of this round, 4 cores, Release, two runs each. The log is what was written into it —
a reader held a snapshot for the length of the run, so it could not be reset (a run of its own, not the timed one).

| Changes | `UpdateWeight` each | `UpdateWeightMany` | Log, each | Log, many | Segments after, each | Segments after, many |
|---:|---:|---:|---:|---:|---:|---:|
| 1,000 (random keys) | 0.31 / 0.31 s | 0.12 / 0.13 s | 49.6 MB | 8.8 MB | 21 | 21 |
| 100,000 (every second key) | 26.5 / 27.6 s | 6.7 / 8.5 s | 4,777 MB | 46.0 MB | 18 | 18 |

The batch saves the transaction of each change — it is 2.5 to 4 times as fast, with a sixth to a hundredth of the log — and
not the work in the search index: every weight change takes the entry out under its old rowid and puts it in under the new
one, and FTS5 writes up to two segments for it (500 changes that raise a weight: 1,000 segments, in one transaction as in
500; no order of the pairs changes that) and merges them as they come. The log of a batch is one piece until the batch is done: 46 MB
for 100,000 changes, where the single calls keep the file at 4 to 6 MB. A form that takes the rows out and puts them in again
in the order of their rowids was tried and not taken (ADR-0094): 3.9 to 4.6 s for 100,000 changes, nothing gained for 1,000.
Two forms from the review of the pull request gain more for large batches — one statement for all rows (4.4 s), and two
passes in the order of the rowids with the trigger off (2.0 s) — and are not taken either; the ADR says what each would cost.

### The linked index

A `Linked` index over a table of the application (ADR-0015):
a contentless FTS5 table and LUI's table without text; the text comes from the application's table by its primary
key. Against an `Embedded` index of the same entries, single-word, the whole word list:

| | 200,000 rows | 1,000,000 rows |
|---|---:|---:|
| `Sync` of the table | 3.5–3.9 s | 26.7 s |
| `UpsertMany` of the same entries into `Embedded` | 8.2 s | 50.8 s |
| query p50 / p95, linked | 0.52 / 1.11–1.17 ms | 1.10 / 3.43 ms |
| query p50 / p95, embedded | 0.59–0.61 / 1.25–1.33 ms | 1.41 / 4.72 ms |
| `Refresh` of one row, p50 / p95 | 0.31–0.33 / 0.51–0.58 ms | 0.94 / 1.67 ms |
| size of the index (spike) | 36 MB (embedded: 45 MB) | — |

`Sync` writes the search index sorted and merges it; `UpsertMany` builds it row by row and does not merge — the
difference is the bulk path of ADR-0010, not the source. Many single refreshes leave deletion marks: p95 1.78 ms
after 3,000 changes at 200,000 rows, 0.82 ms after `Optimize()`.

```text
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter LinkedPerformance --logger "console;verbosity=detailed"
```

The spike of the layout (`LinkedLayoutExperiment`) is gone from the tree (issue #76); its numbers are in ADR-0015, its
code in the history — `git show 0cbc02f:tests/Nordmann.LUI.Integration.Tests/LinkedLayoutExperiment.cs`.

### Text keys of a linked index

A linked index over a table whose key is a text (#267, [ADR-0080](adr/0080-a-linked-index-reads-a-table-with-a-text-key-by-its-key.md)):
the same rows, the same texts and weights (the word list), once with an `INTEGER PRIMARY KEY` and four times with a text key — a
ULID (26 characters, in the order the rows are written) and a UUID (36 characters, in random order), each in a table with a rowid
and in one without. The rows are written in a shuffled order (a fixed seed), so neither the number nor the ULID runs in the order
of the weights: a candidate list in rank order is scattered over the keys for every variant, as it is in an application whose
popular rows are not its oldest ones. Every variant finds the same number of hits for every input (asserted). The container of
this round, 4 cores, .NET 10.0.14, one run each; 2,000 queries of 1–8 characters (an input shorter than 3 characters after the
normalisation goes through the prefix path, the others through FTS5), 500 refreshes of one row after a write of its weight:

| 1,000,000 rows | first sync | second sync | size of the index | prefix p50 / p95 | FTS p50 / p95 | refresh p50 / p95 | rows without a key |
|---|---:|---:|---:|---:|---:|---:|---:|
| `long` | 48.3 s | 89.9 s | 217.7 MB | 1.00 / 1.45 ms | 1.28 / 2.85 ms | 0.73 / 1.70 ms | — |
| ULID, rowid | 44.0 s | 89.7 s | 272.7 MB | 2.71 / 3.65 ms | 2.69 / 4.47 ms | 0.86 / 1.61 ms | 1.8 ms |
| ULID, without rowid | 43.3 s | 88.5 s | 272.7 MB | 2.07 / 3.00 ms | 2.17 / 3.75 ms | 0.83 / 2.69 ms | 0.4 ms |
| UUID, rowid | 49.4 s | 94.8 s | 293.6 MB | 2.89 / 4.08 ms | 2.87 / 4.75 ms | 0.98 / 1.93 ms | 0.4 ms |
| UUID, without rowid | 43.2 s | 89.8 s | 293.6 MB | 2.18 / 3.23 ms | 2.22 / 3.89 ms | 0.94 / 1.79 ms | 0.3 ms |

| 200,000 rows | first sync | second sync | size of the index | prefix p50 / p95 | FTS p50 / p95 | refresh p50 / p95 | rows without a key |
|---|---:|---:|---:|---:|---:|---:|---:|
| `long` | 3.9 s | 8.0 s | 43.1 MB | 0.78 / 1.00 ms | 0.66 / 1.37 ms | 0.52 / 0.85 ms | — |
| ULID, rowid | 4.0 s | 7.0 s | 54.1 MB | 2.11 / 2.68 ms | 0.87 / 2.78 ms | 0.52 / 0.93 ms | 0.1 ms |
| ULID, without rowid | 4.0 s | 7.0 s | 54.1 MB | 1.56 / 2.05 ms | 0.77 / 2.18 ms | 0.44 / 0.74 ms | 0.1 ms |
| UUID, rowid | 4.6 s | 7.9 s | 58.2 MB | 2.25 / 2.88 ms | 0.89 / 2.96 ms | 0.46 / 0.73 ms | 0.0 ms |
| UUID, without rowid | 4.2 s | 7.1 s | 58.2 MB | 1.62 / 2.08 ms | 0.79 / 2.26 ms | 0.46 / 1.06 ms | 0.0 ms |

What it says (the medians at a million rows, unless a line says otherwise):

- **A query costs about twice to three times as much with a text key.** Every candidate is read by its document id: with a
  number that is one seek (the index of the rank covers the key); with a text it is a seek in LUI's table of the keys and then
  one in the table of the application by its text key — two seeks without a rowid, three with one (the index of the key, then
  the row). The prefix path reads the most candidates per query and pays the most: 1.00 ms with a number, 2.07–2.89 ms with a
  text (2.1× to 2.9×); FTS5 1.28 ms against 2.17–2.87 ms (1.7× to 2.2×). At 200,000 rows the prefix path shows the same
  (0.78 ms against 1.56–2.25 ms).
- **The kind of text key hardly matters, the shape of the table does.** A UUID costs at most 7 % more than a ULID in a query: the
  candidates come in the order of the rank, not of the keys, so the order of the keys does not save a page. A table without a
  rowid is the cheaper text table — one seek less per candidate, 19 % to 25 % less time in a query.
- **The sync costs the same for every key** (43–49 s the first, 88–95 s the second, one run each): with the rows in random order
  of the weights, the writes into the indexes of the rank and into FTS5 are scattered for every variant, and the upsert of the
  keys into LUI's table does not show beside them. The second sync updates every entry in place and uses up no document id.
- **The index is larger by the keys it maps**: +25 % with a ULID, +35 % with a UUID (+26 % and +35 % at 200,000 rows).
- **A refresh costs 14 % to 34 % more at a million rows** (0.73 ms against 0.83–0.98 ms) — the seek by key in each of the two
  tables. At 200,000 rows no difference shows (0.44–0.52 ms against 0.52 ms); one run each.
- **Counting the rows without a key costs nothing that shows** (0.3–1.8 ms, one run each): in a table with a rowid it is a seek in
  the index of the key; in a table without one SQLite skips the `NULL` part, because such a key cannot be `NULL`.

There is no budget for the text path yet (the owner's decision in #267): these are the numbers it will be set against.

```text
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter LinkedTextKeyPerformance --logger "console;verbosity=detailed"
```

The number of rows is the `prefixLength` of `performance.scenario.json` (200,000 as it is checked in; the million was a run with
1,000,000 in the file, not committed).

#### The outbox step of a batch (issue #321)

The last statement of a batch takes the keys that the batch brought in step out of the outbox. With text keys it went through the
index on the generation, which holds LUI's number of an entry and not its key: every batch read every entry that the sync had
reached so far, so the statement got slower with every batch. It now starts from the keys of the outbox in the range of the batch
and looks each one up by its key. A table of 1,000,000 rows with a text key (`k0000001` …), single-word, batch 10,000 (100
batches), the triggers created; the time of the statement is taken around its execution. One session, the container of this
round, 4 cores, Release, two runs each (before / after):

| Sync | Keys in the outbox | Sync, before | Sync, after | The statement over all batches, before | The statement, after | Its first · middle · last batch, before | Its batches, after |
|---|---:|---:|---:|---:|---:|---:|---:|
| first | 1,000,000 | 20.4 / 21.0 s | 16.8 / 17.3 s | 4.7 / 5.1 s | 1.0 / 1.1 s | 9 · 44 · 74 ms | 9 · 10 · 9 ms |
| nothing changed | 0 | 8.8 / 9.2 s | 4.5 / 4.5 s | 4.3 / 4.5 s | 0.005 / 0.005 s | 4 · 39 · 78 ms | 0.05 · 0.08 · 0.04 ms |
| 1,000 weights changed | 1,000 | 9.0 / 9.8 s | 5.5 / 5.0 s | 4.1 / 4.5 s | 0.009 / 0.008 s | 5 · 40 · 79 ms | 0.07 · 0.10 · 0.07 ms |
| 10,000 texts changed | 10,000 | 10.2 / 10.4 s | 6.3 / 5.7 s | 4.2 / 4.3 s | 0.035 / 0.031 s | 5 · 42 · 76 ms | 0.29 · 0.30 · 0.42 ms |
| every row written, nothing changed | 1,000,000 | 38.9 / 36.8 s | 34.8 / 40.2 s | 4.8 / 4.6 s | 1.1 / 1.1 s | 10 · 44 · 79 ms | 10 · 10 · 10 ms |

(The three batch times are of the first run.) Before, the statement cost 4 to 5 s of every sync, whatever the outbox held — an
empty outbox did not spare it — and its time grew from batch to batch. After, it costs what the outbox holds: 1 to 4 µs for
each of its keys, and its time is the same in every batch. The last row's sync times differ by more between two runs of one side
than between the sides; the statement itself is 3.5 s shorter there too.

#### The entries a refresh wrote beside the sync (issue #430)

The first two statements of a batch drop the entries of its range that a `Refresh` or `ApplyPending` wrote beside the running
sync and whose row is gone since. Such an entry carries the generation of the sync, negative — until the batch of its range
comes, or to the end of the sync when its range was done already. With text keys the two statements went through the index on
the generation, which holds LUI's number of an entry and not its key: every batch read every entry that still carried that
mark. A batch now counts those entries first (up to its size) and chooses: none — it runs neither statement; fewer than the
batch has rows — the two statements as they were; otherwise two statements that read the entries of the range of the batch by
their key. It reads whichever is fewer entries.

A table of 1,000,000 rows with a text key (`k0000001` …), single-word, batch 10,000 (100 batches), nothing changed in the
table; after the first transaction of the sync, rows spread evenly over the whole table are refreshed (`RefreshMany`, 10,000 a
call). The time is taken around the count and the two statements; the time of the refreshes themselves is not in the time of
the sync. One session, the container of this round, 4 cores, Release, two runs each (before / after):

| Rows refreshed beside the sync | Sync, before | Sync, after | The drop of all batches, before | The drop, after | First · middle · last batch, before | Batches, after |
|---:|---:|---:|---:|---:|---:|---:|
| 0 | 4.1 / 4.7 s | 4.1 / 4.6 s | 0.013 / 0.014 s | 0.004 / 0.005 s | 0.4 · 0.1 · 0.1 ms | 0.05 · 0.08 · 0.04 ms |
| 1 | 5.0 / 5.3 s | 4.8 / 5.1 s | 0.013 / 0.014 s | 0.004 / 0.004 s | 0.1 · 0.1 · 0.1 ms | 0.14 · 0.03 · 0.04 ms |
| 100 | 4.8 / 5.7 s | 5.2 / 5.4 s | 0.027 / 0.034 s | 0.033 / 0.032 s | 0.4 · 0.3 · 0.2 ms | 0.6 · 0.3 · 0.2 ms |
| 1,000 | 4.9 / 5.6 s | 5.5 / 5.6 s | 0.17 / 0.19 s | 0.20 / 0.19 s | 3.4 · 1.8 · 0.2 ms | 4.1 · 1.8 · 0.3 ms |
| 10,000 | 6.2 / 7.0 s | 7.2 / 7.0 s | 1.4 / 1.5 s | 1.6 / 1.5 s | 29 · 13 · 0.5 ms | 3.8 · 19 · 0.9 ms |
| 100,000 | 9.7 / 9.9 s | 6.2 / 5.5 s | 4.2 / 4.3 s | 0.46 / 0.41 s | 74 · 38 · 2.1 ms | 3.6 · 4.2 · 3.0 ms |
| 300,000 | 13.7 / 14.6 s | 6.8 / 5.9 s | 8.5 / 9.1 s | 0.82 / 0.71 s | 181 · 81 · 5.4 ms | 7.7 · 6.9 · 6.6 ms |

(The three batch times are of the first run.) Before, the time grew with the rows refreshed beside the sync without a bound —
at 300,000 it was more than half of the sync. After, a batch reads fewer entries written beside the sync than it has rows, or the entries of its own range: beside up to a batch
of refreshed rows nothing changes (the rows to 10,000; beside none, the two statements do not run), beside more the time stays
at 3 to 8 ms a batch. The row of 10,000 is the worst case that is left: one batch reads by the key, the others find a few
fewer than their size and read them all, 1.5 s as before. Read by the key, that row took 0.25 s in an earlier form of this
change — which read the range of every batch as soon as one row was refreshed, 2 ms a batch, where the statements by the
generation take 0.1 ms.

That earlier form is also why the choice is by the number of entries and not lower: the entries of a range lie together in the
file only when the index was written by a sync, in the order of the keys. The same table with keys that have no order
(32 hexadecimal digits of a hash) and an index built by `RefreshMany` in the order of the rows — one run each, the sync itself
takes 35 to 59 s there and varies by more than the drop:

| Rows refreshed beside the sync | The drop of all batches, before | The drop, after | First · middle · last batch, before | Batches, after |
|---:|---:|---:|---:|---:|
| 0 | 0.018 s | 0.008 s | 0.5 · 0.2 · 0.2 ms | 0.07 · 0.11 · 0.07 ms |
| 1 | 0.018 s | 0.015 s | 0.2 · 0.2 · 0.2 ms | 0.19 · 0.07 · 0.06 ms |
| 1,000 | 0.20 s | 0.21 s | 3.5 · 2.2 · 0.3 ms | 3.6 · 2.2 · 0.3 ms |
| 5,000 | 0.84 s | 0.89 s | 22 · 8.1 · 0.8 ms | 15 · 8.5 · 0.7 ms |
| 10,000 | 1.6 s | 1.8 s | 28 · 15 · 1.0 ms | 35 · 15 · 1.7 ms |
| 100,000 | 7.6 s | 4.1 s | 101 · 76 · 8.1 ms | 48 · 48 · 10 ms |

There a batch read by the key takes 35 to 48 ms, as much as 10,000 entries read by the generation: the two ways meet where the
choice is. Tables with whole-number keys are not affected: their index on the generation ends with the key, the plan reads the
range of the batch only, and the two statements run as they did.

### The batch

`UpsertMany` (ADR-0013) against a loop of single `Upsert`s,
each in a transaction of its own, 100,000 single-word entries:

| | Time | Rate |
|---|---:|---:|
| 100,000 × `Upsert` | 16.9 s | 5,913/s |
| one `UpsertMany` | **3.8 s** | 26,052/s — **4.4×** |

```text
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter BatchPerformance --logger "console;verbosity=detailed"
```

### The build

200,000 entries in 13.8 s (14,500/s); 1,000,000 in 87 s (11,500/s);
**3,000,000 in 334 s (9,000/s) — the target is 3 minutes, missed.** The file is
913 MB at 3 M. The build is `Upsert` inside one transaction of the application
on a connection with a 512 MB cache. What moved it:

| Per entry | |
|---|---:|
| `Upsert` through a fresh command (first version) | 184 µs |
| `Upsert` through a prepared statement (this version, ADR-0009) | 59 µs at 50 k |
| the same without the three triggers (content table, generated columns, four indexes) | 11 µs |

The rest is the search index, whose segments are merged as it grows. The bulk
path — rowid-ordered loading, one merge at the end — belongs to `Sync` and
`Rebuild` (PR-007) and is measured below.

### The sync, the check and the rebuild (PR-007)

ADR-0016. Single-word, the whole word list, 1,000,000 entries in random order,
cache 512 MB. First the experiment that decided the bulk path (`EmbeddedBulkExperiment`, batches of 10,000 unless said —
a spike, gone from the tree since issue #76: `git show 0cbc02f:tests/Nordmann.LUI.Integration.Tests/EmbeddedBulkExperiment.cs`):

| Load | Time | query p95 before / after the merge |
|---|---:|---:|
| row order | 73.4 s | 5.73 / 2.91 ms |
| each batch sorted by its rowid | 64.2 s | 4.47 / 3.04 ms |
| sorted, `automerge` off | 61.9 s | 5.83 / 3.19 ms |
| sorted, `automerge` off, batches of 100,000 | **42.9 s** | — / 1.00 ms p50 |
| content table without triggers, then FTS5 `rebuild` | 48.3 s | 5.22 / 3.24 ms |

The merge decides the query; the number of commits decides the load more than the order does. Then the
implementation (`SyncPerformance`):

| | batch 10,000 | batch 100,000 |
|---|---:|---:|
| `Sync` into an empty index | 77.8 s | 54.9 s |
| the same `Sync` again (nothing changes) | 15.2 s | 13.2 s |
| a `Sync` that changes half, cancelled halfway · run again | 44.3 · 54.7 s | 27.5 · 35.2 s |
| a `Sync` of 100 changes and 100 removals | 15.8 s | 14.5 s |
| `Check(source)` · `Check()` · `Rebuild()` | 10.0 · 2.4 · 16.2 s | 10.4 · 1.7 · 16.2 s |
| `UpsertMany` of the same entries, one transaction | 52.5 s | 53.8 s |
| query p50 / p95 after `Sync` · after `UpsertMany` | 1.22 / 3.86 · 1.68 / 5.39 ms | 1.11 / 3.36 · 1.73 / 5.55 ms |

The ADR-0020 build target (3 M in ≤ 3 min) is measured with the benchmarks (PR-009).

**A delta sync beside a built typo dictionary** (ADR-0021,
`SyncPerformance.A_delta_sync_with_a_built_typo_dictionary`, 300,000 words of the German list, two runs): a sync of 100
changes and 100 removals took **4.4 / 4.8 s** while it rebuilt the dictionary at its end, and takes **2.6 / 2.6 s** now
that it marks it stale; the rebuild on its own is 2.0 / 2.3 s.

```text
dotnet test tests/Nordmann.LUI.Performance.Tests --filter SyncPerformance --logger "console;verbosity=detailed"
dotnet test tests/Nordmann.LUI.Performance.Tests --filter SyncPerformance --logger "console;verbosity=detailed"
dotnet test tests/Nordmann.LUI.Performance.Tests --filter A_delta_sync_with_a_built_typo_dictionary --logger "console;verbosity=detailed"
```

#### The table of the run stores a key once (issue #338)

An embedded sync notes the keys of the index in a temporary table and crosses off each one the source has. Two things were
measured, each against `main` in one session (the container of this round, 4 cores, Release; the two sides alternating, two
runs each): the German word list, repeated from 685,829 entries on, single-word, `long` keys, batch 10,000.

**The table without a rowid** (`WITHOUT ROWID`): with a rowid SQLite stored every key twice, in the table and in the index of
its primary key. A million keys of a `long` take 30 MB with a rowid and 12 MB without, a million keys of 36 characters 95 MB
and 46 MB (the same statements on a file, by its size). Seconds, base / head, both runs:

| Sync | 200,000, base | 200,000, head | 1,000,000, base | 1,000,000, head |
|---|---:|---:|---:|---:|
| first, into an empty index | 7.46 / 7.82 | 7.16 / 7.27 | 38.0 / 44.1 | 37.4 / 38.8 |
| the same source again | 1.22 / 1.15 | 0.92 / 0.90 | 5.99 / 7.06 | 5.04 / 4.94 |
| the same source a third time | 1.12 / 1.25 | 1.03 / 1.03 | 5.97 / 6.74 | 5.14 / 5.03 |
| 1 % of the weights changed | 1.57 / 1.59 | 1.33 / 1.35 | 7.80 / 8.20 | 6.89 / 6.68 |
| 1 % of the entries gone | 1.33 / 1.33 | 1.20 / 1.18 | 7.72 / 7.64 | 6.22 / 6.05 |
| half of the entries gone | 3.86 / 3.89 | 3.69 / 3.65 | 22.2 / 23.2 | 20.8 / 20.5 |
| every entry gone | 2.92 / 3.00 | 2.99 / 2.91 | 16.7 / 17.0 | 15.7 / 15.8 |

A sync that changes little is 10 to 20 per cent faster — about a second of six at a million entries —, and none is slower
beyond the difference between two runs of one side. The first sync does not gain: its table is empty.

The table was measured before the removal learned to take the keys of a batch out of the table of the run (one more statement
per batch of the removal; the review of the pull request). The three rows with a removal were measured again with it, in a
later session of the same container that was louder (the first sync took 38 to 53 s there): at a million entries half of
the entries gone 26.6 / 28.8 s on `main` and 25.9 / 26.6 s on the branch, every entry gone 19.6 / 22.2 s and 19.7 / 19.2 s,
1 % gone 11.0 / 9.3 s and 7.3 / 8.4 s. The removal is not slower than on `main`.

**Compare and cross off in one statement** — `DELETE FROM <table> WHERE key = $key RETURNING (<the compare as a subquery>)`,
with the compare alone for a key that was not in the table — **saves nothing and is not taken.** With it, beside the table
without a rowid, the same source again took 1.16–1.44 s at 200,000 and 6.00–6.43 s at a million (four runs each): no faster
than `main`, and a second slower at a million than the table without a rowid alone. The time of an unchanged entry is not the
round trip: of the 1.2 s at 200,000, the compare is 0.6 s and the cross-off 0.4 s (measured around each statement), and one
statement that does both does the work of both. Why it is slower than the two was not looked into.

### Opening a catalog

`LuiCatalog.Open` probes the folding of the loaded SQLite once per process
(ADR-0007): **110 ms**
cold (JIT included), **37 ms** warm, 2,466 code points. Every further `Open` in
the process skips it.

---

## Results: the multi-word index (PR-004)

Same machine, SQLite and method as above. **Corpus:** titles of two to four words, each from the German word
list (average 36 characters — a recipe title is nearer 25), weights as above. **Inputs** (2,000): two thirds the
beginning of a title or a piece of it, 1–8 characters; one third the first two words of a title, 3–5 letters of
each, in either order. Row-by-row build through the triggers.

```bash
# the corpus of the budget is the titles (wiki-titles.tsv, ADR-0059);
# the scenario file names the prefix length, then
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter BudgetPerformance \
  --logger "console;verbosity=detailed"
```

**The query over the multi-word index is not measured any more.** The corpus of the titles exists
([`wiki-titles.tsv.gz`](../tests/TestData/corpora/wiki-titles.tsv.gz)), but no budget names it, and a measurement that
asserts nothing is a measurement that cannot fail. The file of the titles is still measured — by the file size of the
budget `file-size-1m` — and the promise that measures the query over it is decided in the ADR-0020 round.

| Entries | index | build | file | query p50 / p95 | alloc p50 / p95 | write p50 / p95 |
|---:|---|---:|---:|---:|---:|---:|
| 200,000 | `s_compact` only, `s_norm` virtual (this PR) | 30 s | 91 MB | 1.26 / 3.4 ms | 47 / 263 KB | 0.24 / 1.5 ms |
| 1,000,000 | `s_compact` only, `s_norm` virtual (this PR) | 157 s | 445 MB | 3.16 / 14.1 ms | 83 / 273 KB | 0.32 / 5.7 ms |
| 200,000 | two columns (first version) | 33 s | 126 MB | 1.64 / 4.9 ms | 46 / 263 KB | 0.31 / 1.9 ms |
| 1,000,000 | two columns (first version) | 180 s | 619 MB | 4.16 / 21.0 ms | 83 / 273 KB | 0.35 / 4.8 ms |
| *target (ADR-0020)* | | *3 M ≤ 3 min* | *1 M ≤ 300 MB* | *3 M ≤ 2 / 5 ms* | *≤ 250 KB* | *≤ 1 ms p95* |

- **Allocation.** With `F23`'s Dice the 95th percentile was **3,651 KB** (a dictionary per comparison, 500
  comparisons); with the allocation-free Dice of this PR it is 263 KB (ADR-0011).
- **Missed:** the query at 1 M (p50 3.2 ms, p95 14.1 ms — the two-word inputs of frequent trigrams, `Rent Schwe` 54 ms
  for 38 candidates; the mechanism of ADR-0010), the file size (1.5× the target; long titles), the 3 M build
  (extrapolated: about eight minutes). Held: the query at 200 k (p50 1.3 ms, p95 3.4 ms), the allocation, the write p95
  at 200 k (1.3 ms against 1 ms: just over).
- **One indexed column instead of two** is built (ADR-0011): −36 % file, −40 % build, −30 % query latency in the
  500 k experiment (`MultiWordLayoutExperiment`, gone from the tree since issue #76 — `git show 0cbc02f:tests/Nordmann.LUI.Integration.Tests/MultiWordLayoutExperiment.cs`), −28 % file, −13 % build, −24 % to −33 % latency in the table above (two indexed columns → one, `s_norm` virtual).

---

## Results: the typo tolerance (PR-005)

Same machine, SQLite and method as above. **Corpus:** the whole German word list as a `SingleWord` index — 685,739 words, weights
random, built row by row. **Cases:** 400 words per length; the beginning of the word typed right, and typed with one typo of the four
kinds (a letter left out, one too many, one wrong, two swapped) after the first letter. Hit@20 = the meant word is among the best 20.

```bash
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter TypoPerformance --logger "console;verbosity=detailed"
```

| | Result | Target (ADR-0020) |
|---|---:|---:|
| Dictionary build (first correction) | **4.2 s** | ≤ 10 s |
| Dictionary memory | **138 MB** | ≤ 200 MB |
| Corrected query p50 / p95 | 2.7 / **8.7 ms** | p95 ≤ 10 ms |
| Corrected query allocation p50 / p95 | 91 / 408 KB | ≤ 250 KB (p50 holds) |

| Beginning | Hit@20 right | Hit@20 with a typo | the reference measurement: right / typo |
|---:|---:|---:|---:|
| 4 letters | 30 % | 8 % | 13 % / 9 % |
| 5 letters | 53 % | 28 % | 42 % / 29 % |
| 6 letters | 68 % | 46 % | 64 % / 55 % |
| 7 letters | 86 % | 70 % | 75 % / 69 % |

- **Held:** the dictionary (time and memory), the p95 of a corrected query (8.7 ms against 10 ms, at 685 k entries built row by row; untested
  at 3 M), the allocation at the median, the absolute quality (like the reference measurement).
- **Missed, written down:** the allocation at p95 (408 KB: up to three more candidate lists and their unions) and the ratios of the reference measurement
  (69 / 69 / 86 / 92 %) which are not reached (25 / 53 / 69 / 82 %) because the cases are drawn uniformly here and by popularity there; the
  absolute figures agree. Details in ADR-0012.

### Single writes beside corrected queries (issues #341, #436)

A single write (`Upsert`) of a typo-tolerant index adds the word beginnings of its text to the dictionary, alone under the
lock that the corrected queries share. Measured on 2026-12-27: the 685,829 words of the German word list, one error, a Linux
container of four cores, .NET 10, Release, the workstation collector of the runtime as it comes (its youngest
generation is collected after about 250 MB here). Two measurements, the second by the review of the pull request, on a
machine that was busier.

**The dictionary alone**, words added one after the other, nothing else running. The words are **strings of random letters**
(8 to 14), so that every beginning is new — the worst case; the second column builds the dictionary from five sixths of the
list and adds the other 114,304 words, most of whose beginnings are there already. Where a cell has two values or a range,
they are the two measurements, each one quiet run; the second column is one run of the second measurement:

| | 120,000 random strings | 114,304 words of the list |
|---|---:|---:|
| new beginnings a write | 6.5 | 0.36 |
| allocated a write | about 10 KB | about 2.2 KB |
| a call, mean / median / p99.9 | 23–29 µs / 14–15 µs / 60–91 µs | 5.1 µs / 4.1 µs / 37.5 µs |
| calls over 3 ms | 5 and 6 | none (the longest 1.3 ms) |
| — a table of the dictionary grows to twice its size | 3 (after about 3,400, 32,100 and 114,100 words): 16 ms, 32–33 ms, 38–42 ms | none: the dictionary of five sixths has room for them (below) |
| — a collection of the runtime falls into the call | 2 and 3: 298 to 652 ms | none |

Two more runs of the random strings while the machine was busy: mean 30 and 36 µs, median 18 and 19 µs, 32 and 6 calls over
3 ms — 26 of the 32 about 4 ms with neither a growth nor a collection in them —, growths of up to 55 ms, a collection of 727 ms.
The long call is the package's call that makes the entry (`CreateDictionaryEntry`), unless a collection falls into another
part of the hold; the lookup before it took 0.01 ms in each.

**Beside three threads of corrected queries**, 1,000 single writes of random strings a second for 20 to 30 seconds, with the
addition to the dictionary and with it switched off (the first measurement; the second in brackets, eight runs each way):

| | with the addition | without |
|---|---:|---:|
| corrected queries, p99.9 | 26.6 / 26.0 / 32.7 / 35.2 ms (36–83 ms) | 25.8 / 27.0 / 26.2 ms (35–67 ms) |
| corrected queries over 50 ms in a run | 6 to 9 (8–40) | 3 to 7 (4–34) |
| collections in a run, and their pauses together | 2 to 5, 400 to 800 ms (2–4, 398–1,302 ms) | 2, 190 to 400 ms (1–3, 185–546 ms) |
| a call of the addition, median / mean / p99 | 24–29 µs / 30–46 µs / 69–89 µs (23–29 µs / 39–74 µs / 108–264 µs) | — |
| calls of the addition over 20 ms in a run | 1 to 3: one growth of a table (33 to 44 ms), the others a collection (161 to 308 ms) (0 to 4: a growth of 24 to 47 ms, collections of 134 to 514 ms) | — |

- **The long holds are a collection, or a table that grows.** Beside the queries every call over 50 ms had a collection of
  the runtime in it, and the time of the call was the pause of that collection (once a growth and a collection fell into one
  call: 514 ms for a pause of 470 ms). A collection stops every thread, whoever holds the lock: the queries wait for it with
  the addition and without (an index without typo tolerance had them too: a pause of about 120 ms in two runs of three). On a
  busy machine a third kind shows, of 4 to 17 ms with neither in it: most likely the writer loses its core while it holds the lock.
- **What the addition adds:** what it allocates stays — the dictionary keeps it —, so the collections have more to move.
  Their pauses together were about twice as long with the addition, and vary widely from run to run (the first run of a
  process has more of them, whatever it does). That is the cost to an application whose requests arrive by themselves: the
  share of the time in which the process stands, 1.3 to 4.3 per cent with the addition against 0.6 to 1.8 per cent without, at
  1,000 writes of random strings a second — the worst case. Beside the queries it was not measured with words of the list, which
  allocate a fifth of that.
- **The earlier round** (issue #341) saw the p99.9 of the corrected queries at 110 to 150 ms with the addition and 41 to 47 ms
  without. These rounds do not, and the arithmetic says why it can go either way: the p99.9 of about 15,000 queries is the
  fifteenth-slowest, and four or five collections stop three threads each — twelve to fifteen queries. One collection more or
  fewer moves it across. The measurement is a closed loop, too: three threads count one stop as three slow queries however
  long it lasts, so "up to p99 the queries were the same" (median 4.4 to 5.1 ms, p99 15.8 to 18.3 ms in the first measurement;
  4.8 to 7.1 ms and 21 to 41 ms in the second) says less than the pauses do.
- **The collector is the application's.** When the runtime collects and how long it stops for is set there. One run of the
  dictionary alone with the server collector (`DOTNET_gcServer=1`): each pause was about a fifth as long (77 to 96 ms against
  298 to 727 ms) and there were twice as many (10 against 5), two fifths in sum (1.0 s against 2.5 to 2.9 s).
- **The tables that grow belong to the package of the dictionary.** Its one setting, the first size, is the size of both
  tables, and the number of beginnings is not known before the build has read the words. A first size of 1,400,000 where
  there are 65,536 today left one growth (44 ms) in 120,000 additions where there were three, and cost 34 MB more after the
  build (172 MB against 138 MB; after the 120,000 additions it was the smaller one, about 278 MB against 296 MB): it moves the
  doubling, it does not remove it. It is not taken. After the build of this list the table of the words is 96 per cent full
  (647,948 of 672,827), which is why the first growth comes after about 3,400 writes of random strings. With words of the
  list's own kind (0.36 new beginnings a write) it would come after about 70,000 writes; the run of 114,304 started from a
  dictionary of five sixths of the list, whose table was 90 per cent full, and saw none.
- **Many entries at once: `UpsertMany`, in pieces.** It saves the transaction of each write, which is most of what a single
  write costs ([the batch](#the-batch)). It does not save the dictionary's part: the words of the whole call are added under one hold of
  the lock — 8 ms (words of the list) to 19 ms (random strings) for 1,000 entries of one word, 48 to 186 ms for 10,000, and
  longer when a collection falls into it (334 and 585 ms were seen) —, during which a query that needs a correction waits. A
  call of a few thousand words at a time keeps that hold short. The same holds for a batch of a `Sync` of an embedded index
  (`LuiSyncOptions.BatchSize`, 10,000 entries by default) and for the words `RefreshMany` or `ApplyPending` (1,000 keys a batch) teaches the
  dictionary of a linked index; a linked sync builds a new dictionary beside the old one and holds the lock only to exchange them.

---

## Results: the budgets of ADR-0020 (PR-009)

ADR-0020. The measurement machine above; the whole German word list;
the corpus of `Corpus` (`Nordmann.LUI.Testing`, seed 42): the 685,829 words, then compounds of two of them up to three
million, weights with a long tail; 2,000 inputs of 1–8 characters, 1,000 beginnings of 5–9 letters with one typo. No
other load; two runs, a third for the batch size of the build.

```text
dotnet test tests/Nordmann.LUI.Performance.Tests --filter BudgetPerformance --logger "console;verbosity=detailed"
```

| Target | Run 1 | Run 2 | Run 3 (batches of 1,000,000) | Run 4 (as committed) | Limit |
|---|---:|---:|---:|---:|---:|
| build of 3 M by `Sync` | 180.3 s (100,000) | 189.8 s (100,000) | **172.5 s** | **174.2 s** | ≤ 180 s |
| query p50 | 1.71 ms | 1.61 ms | 1.67 ms | 1.34 ms | ≤ 2 ms |
| query p95 | 10.25 ms | 9.64 ms | 9.93 ms | 10.22 ms | ≤ 5 ms |
| allocation p50 / p95 | 83 / 298 KB | 83 / 298 KB | — | — / 298 KB | ≤ 250 KB |
| corrected query p50 / p95 | 6.92 / 28.49 ms | 6.93 / 28.98 ms | — | — / 27.89 ms | p95 ≤ 10 ms |
| single write p95 | 0.57 ms | 0.51 ms | — | 0.57 ms | ≤ 1 ms |
| file of the 3 M entries | 925 MB | 925 MB | 925 MB | — |
| typo dictionary of 3 M entries (built for the corrected queries) | 29.8 s | 26.3 s | — | — |

Runs 5 and 6, the next day on a container started anew, with the targets as the owner decided them and the same code:
build 194.9 / 205.9 s, query p50 1.48 / 1.45 ms, p95 of 1–4 characters 1.88 / 1.89 ms, of 5–8 characters 14.36 / 13.35 ms,
allocation p50 / p95 82.8 / 297.5 KB, corrected query p95 32.49 / 30.54 ms, single write p95 0.72 / 0.78 ms; the file of
1 M titles 457 MB, the typo dictionary 138 MB in 4.88 s.

The query p95 by the length of the input (run 2): 1 character 1.21 ms · 2 → 1.45 · 3 → 1.97 · 4 → 3.11 · 5 → 6.90 ·
6 → 10.06 · 7 → 13.34 · 8 → 17.48 ms. The allocation by the candidates: a query that spends the budget of 500
(1,204 of 2,000) p50 124 KB, p95 306 KB; the rest p50 62 KB, p95 173 KB.

The two scenarios of their own:

| Target | Measured | Limit |
|---|---:|---:|
| typo dictionary of 685,739 distinct words | 138 MB, 4.1–4.8 s | ≤ 200 MB, ≤ 10 s |
| file of 1,000,000 titles, `MultiWord`, built by `Sync` in 88.1 s | 457 MB | ≤ 500 MB |

### The benchmarks

BenchmarkDotNet 0.15.8, `ShortRun` (3 iterations — the confidence interval is wide; the means are what to compare), 200,000
entries of the same corpus.

```text
dotnet run -c Release --project benchmarks/Nordmann.LUI.Benchmarks -- --filter '*' --job short
```

| Benchmark | Input | Mean | Allocated |
|---|---|---:|---:|
| query, single-word | `b` · `ka` · `haus` · `apfelkuc` | 398 · 22 · 688 · 92 µs | 63 · 25 · 143 · 27 KB |
| query, multi-word | `b` · `ka` · `haus` · `apfelkuc` | 520 · 539 · 1,002 · 158 µs | 86 · 87 · 185 · 25 KB |
| corrected query | `kartofel` · `bahmhof` · `fusbal` · `strasee` | 97 · 257 · 481 · 117 µs | 27 · 100 · 80 · 27 KB |
| `UpdateWeight` · the same upsert · an upsert with another text | — | 279 · 79 · 226 µs | 0.4 · 0.8 · 0.8 KB |
| search form | `Apfelkuchen` · `Größenänderungsmaßnahme` · a title of 35 characters | 48 · 121 · 131 ns | 144 · 320 · 240 B |
| Jaro-Winkler against `apfelku` | the same | 90 · 152 · 158 ns | 208 · 200 · 232 B |
| N-gram Dice against `apfelku` | the same | 119 · 172 · 262 ns | 0 B |

### The run behind the tables (PR-010)

Run on **2026-11-04**, on `main` after #19 (`20bbbde`), with `tools/benchmarks.sh`'s command: BenchmarkDotNet 0.15.8,
the **default job** (not `ShortRun`), every benchmark, 34 min 40 s. Intel Xeon 2.10 GHz, 4 cores, 15 GB, Ubuntu
24.04.5, .NET 10.0.14 (SDK 10.0.114), the full German word list, nothing else running. The reports are committed in
[`benchmarks/results/`](../benchmarks/results/) and [the tables of the run](#the-tables-of-the-run) are rendered from them by `BenchmarkTablesTests`
(ADR-0022); the tables there are those of the latest run.

Against the `ShortRun` above (mean, µs; the confidence interval of the default job is 2–8 % of the mean, that of `ShortRun` was up to
260 % of it):

| Benchmark | `ShortRun` (PR-009) | default job (PR-010) |
|---|---:|---:|
| query, single-word: `b` · `ka` · `haus` · `apfelkuc` | 398 · 22 · 688 · 92 | 470 · 24 · 687 · 113 |
| query, multi-word: the same | 520 · 539 · 1,002 · 158 | 595 · 634 · 1,071 · 192 |
| corrected query: `kartofel` · `bahmhof` · `fusbal` · `strasee` | 97 · 257 · 481 · 117 | 114 · 275 · 477 · 124 |
| `UpdateWeight` · the same upsert · an upsert with another text | 279 · 79 · 226 | 343 · 93 · 228 |
| search form: `Apfelkuchen` · `Größenänderungsmaßnahme` · the title of 35 characters (ns) | 48 · 121 · 131 | 57 · 135 · 130 |
| Jaro-Winkler against `apfelku`: the same (ns) | 90 · 152 · 158 | 106 · 185 · 155 |
| N-gram Dice against `apfelku`: the same (ns) | 119 · 172 · 262 | 106 · 202 · 287 |

*The texts in the order of PR-009 — BenchmarkDotNet's report sorts them otherwise (`Apfelkuchen`, the title, then
`Größe…`); the allocations, 144 · 320 · 240 B in both runs, pin the rows to their texts (review of pull request 37,
M1).*

The allocations are the same to the byte. The means of all 24 benchmarks differ by **−11 % to +23 %** — ten of them by
less than 10 %, five are lower (`haus` in single words, `fusbal`, the search form and Jaro-Winkler of the title,
N-gram Dice of `Apfelkuchen`). It is not a change the two runs can name in either direction: `ShortRun`'s three
iterations gave an interval of up to 260 % of the mean, so none of its means is known to better than the spread
between them, and the queries without a correction take no path that #19 changed. The default job is the one the
tables show, because its interval (2–8 %) is narrow enough to compare two rows of one run — and a later run against
this one.

### The report of the run (issue #124, ADR-0060)

Every line of a report names **the number of hits its query found** — the candidates that were ranked, not the entries
the answer carries (the answer is capped at twenty). A line that measures no query — a write, a text — says so with a
dash: **zero is a measurement, a dash is not**.

Every report carries the record of its run: the date, the number of measurements per case, the machine and the
`journal_mode` of the database. A write in `DELETE` is a different measurement from a write in `WAL`, and the report
says which one it was.

The settings of a query are axes, and so is the source of the index — the linked fixture joins the embedded one, one
fixture and one report:

| The axis | Its values |
|---|---|
| `Corpus` | `words` (`words.txt.gz`), `titles` (`wiki-titles.tsv.gz`) |
| `Order` | `Start/Sim`, `Start/Weight`, `SimOnly`, `WeightOnly` |
| `Similarity` | `JaroWinkler`, `NgramDice`, `DamerauLev`, `Levenshtein` |
| `Correction` | `False`, `True` |
| `Source` | `Embedded`, `Linked` |

The names are short on purpose: BenchmarkDotNet cuts a long value in the table of its report, and a cut value cannot be
read back — the report would name a setting that nothing can resolve. The mapping lives in the code, next to the setting
it names (`QuerySettings`).

The run of the day measured **two values of every axis that has more than one** — every further value doubles the number
of the cases of the class, and the run takes 42 minutes. The vocabulary above is the one of the code; the report of the
run says which of it was measured.

## The probe of the measured window (issue #134)

The allocation of the measure landed inside a measured window once: the run of
[43228720565](https://github.com/nordmanndev/LUI/actions/runs/43228720565) said that **1912 bytes** had been allocated
inside the window of `The_measure_allocates_nothing`, and the hunt for them is still open. The **probe** of the unit lane
watches a hundred windows of the shape of the window of the rule at a time and writes the delta of every iteration down —
the buffers are allocated before the window and the report is written after it, so that the probe does not measure itself.

**The runs.** 87 runs of the lane of the probe on the runner of the CI (`ubuntu-24.04`, 4 cores, .NET 10.0.15,
2026-11-14) — 86 of them with a report, one cancelled by the CI: **8,600 windows** of 100 iterations, **860,000
iterations** of the measure.

**And the probe caught one.** Run [43534600454](https://github.com/nordmanndev/LUI/actions/runs/43534600454) (2026-11-14,
00:30 UTC) — the report of the run:

```text
# The probe of the measured window (issue #134)
runtime: .NET 10.0.15
machine: Ubuntu 24.04.5 LTS, 4 cores
windows: 100, iterations per window: 100
allocated in the windows: 7312 bytes
window 0: 7312 bytes
  iteration 62: 7312 bytes
dirty windows: 1
```

**One allocation, in one iteration, of the first window** — the window that begins right after the warm-up, the one the
issue calls *a window that starts too early*. The rule's own test was green in that run (`The_measure_allocates_nothing`,
5 ms): the library allocated nothing, and the one-off was somewhere else on the thread of the test.

| | |
|---|---|
| runs of the lane of the probe | 87 (86 with a report, one cancelled by the CI) |
| windows per run | 100, of 100 iterations each |
| windows measured | 8,600 |
| iterations of the measure | 860,000 |
| dirty windows | 1 |
| the allocation of the catch | 7312 bytes, in one iteration, of the first window |
| the 1912 bytes of the run of 43228720565 | not reproduced |
| machine | `ubuntu-24.04`, 4 cores, .NET 10.0.15 |

**What that says.** The source is not the library: the measure allocates nothing in every run — the rule's test is green in
all of them, the one that caught the one-off included. And it is not one of the suspects the issue excluded: the type
initialisation (the warm-up of the probe absorbs it), the runtime patch, the `ArrayPool`, the tiering, the counter itself.
What is left is what the issue named: **a one-off of the runtime's own machinery, on the thread of the test** — and the
probe now catches it and names the iteration and the amount. It is probably not the same one-off as the 1912 bytes of the
run of 43228720565: that one came with a window of 53 ms against 13 ms, and the window of this catch was not slow (the
test took 0.562 s against a median of 0.678 s over the clean runs).

The file and the line of the runtime would need the runtime's own allocation sampling — the open end of the issue.

## The run under load (issue #154)

A test of the integration layer failed once under load, and the name of it was lost with the output of that run: the
output was filtered, and what was left of it was the count — `Failed: 1, Passed: 421, Skipped: 1, Total: 423`. The
failure came in a run where all four layers ran at once; the runs of the layer alone were green (issue #154).

**The procedure.** [`tools/load-run.sh`](../tools/load-run.sh) runs the four lanes of the suite **at once**, with the
measurement layer beside them — the load of that day was a machine full of test processes, and a build of the benchmarks
is what took the machine. The whole output of every lane is kept, the result of it is kept as the **trx** of the lane (the
file itself, not a grep over the output), and a lane that fails **names the test that failed**, the moment it fails: the
name and the message of it.

**The runs.** 30 runs of the four lanes at once — **120 lanes** — with the measurement layer beside them (one run of it
takes about three minutes with the scenario of the repository, 200,000 entries). **Six of the 120 lanes were red**, and
every one of them named its test:

| The lane | The runs | The test that failed | What it said |
|---|---|---|---|
| Integration | 4 of 30 | `LuiWarmupTests.The_host_waits_for_a_round_that_runs_when_it_is_disposed` | `The claim of the service did not come true in thirty seconds.` |
| Integration | 1 of 30 | `LuiWarmupTests.A_round_that_fails_is_told_to_the_logger_of_the_host` | the same |
| Unit | 1 of 30 | `NgramDiceEquivalenceTests.A_comparison_allocates_nothing` | 3784 bytes instead of less than 1000 |

**The name of the lost test.** `The_host_waits_for_a_round_that_runs_when_it_is_disposed` — and the counts of the five
failing integration runs are the counts of the run of that day: `Failed: 1, Passed: 421, Skipped: 1, Total: 423`. The
issue said the failure was *not* the warm-up teardown of issue #148; it is that test — the one whose fix (PR #149) came
with it, and the test that waits for a round that is running.

**What that says.** The test does not wait for a *stable* claim: it waits for `RoundRunning`, and that claim holds only
while the round runs — and the round of that test waits for the write lock of the file, which the test itself holds, so
the round gives up after the **busy timeout** of the catalog, which the test sets to **one second**. The wait polls every
20 ms on the thread pool of the test process; under the load of the hunt the poll is not scheduled within that second, the
round comes and goes between two polls, and the claim never comes true. The deadline of thirty seconds then does what a
deadline does: it turns a missed moment into a failure.

**The instrumented runs.** Two failing runs, with the round and the polls measured (the instrumentation is not in the
repository — it was the diagnosis, not a change):

```text
the round began after 1 ms          the round began after 0 ms
the round ended after 1168 ms        the round ended after 1155 ms
polls: 1017, the longest gap between two polls: 1841 ms, the whole wait: 30002 ms
polls: 934, the longest gap between two polls: 1807 ms, the whole wait: 30011 ms
the round had ended when the wait gave up: True
```

The round lived about **1.16 s**; the longest gap between two polls was **1.84 s** — longer than the whole life of the
round. The round began and ended inside that one gap, the claim was never seen, and the wait ran out its thirty seconds.
The poll itself was not starved: 1017 polls in thirty seconds is one every 29 ms. **One** gap was.

**And the second shape of the same race.** The same test failed in another way once: `round.IsCompleted` was false right
after the host was disposed. The disposal waits until the round is no longer running — and the *task* that wraps the round
completes a moment later than the flag that says "no round runs". Under the load the test sees the task not yet completed.
The library's promise (ADR-0043) is the first one — nothing of LUI runs after the service is gone — and the round's work
is over when the flag is cleared; the assertion of the test is a hair stronger than the promise.

**The fix (issue #185).** The service counts the rounds that have **begun** — a claim that stays true, where the claim of
a round that *runs* holds only while the round runs — and the round is a **task of the service**: the host that stops it
waits for the task, not for the flag. The two waits of the tests of the warm-up ask for the claim that stays true, and
the round that fails is started by hand and waited for, instead of being waited for with a deadline of thirty seconds: a
machine that is busy runs the timer later, and the row of the outbox can be brought in before the table of the
application is renamed under it. The mutation `a-claim-of-a-round-that-does-not-stay-true` proves that the new guard
bites.

| | |
|---|---|
| runs of the four lanes | 30 (120 lanes) |
| lanes that failed | 6 — 5 of the integration layer, 1 of the unit layer |
| the test of the issue | `The_host_waits_for_a_round_that_runs_when_it_is_disposed`, in 4 of the 30 runs |
| the counts of the failing runs | `Failed: 1, Passed: 421, Skipped: 1, Total: 423` — the counts of the run of 2026-11-13 |
| the life of a round | about 1.16 s (the busy timeout of one second that the test sets) |
| the longest gap between two polls | 1841 ms — longer than the life of the round |
| machine | AMD Ryzen 7 4800U, 8 cores (16 threads), 15.4 GB RAM, Windows 11 Pro 10.0.26300, .NET 10.0.404 (runtime 10.0.15), Microsoft.Data.Sqlite 10.0.14 |
| the load | the measurement layer with the scenario of the repository (200,000 entries), about three minutes a run |

**The other flake of the round, caught by the same hunt.** The unit lane was red once, with
`NgramDiceEquivalenceTests.A_comparison_allocates_nothing`: **3784 bytes** where the rule allows less than 1000. That is
the family of the 1912 bytes of issue #134 — a one-off of the runtime inside a measured window — and here the *rule's own
test* caught it, without the probe. The file and the line of the runtime are still the open end of it (issue #165).

## The contract with SymSpell (issue #44)

The core keeps `symspell` ([ADR-0064](adr/0064-the-dependency-on-symspell-stays.md)) — the owner decided it
on 2026-11-14 — and the contract between LUI and the package is measured: the **rules** on a corpus with known weights,
and the **numbers** over the whole word list.

**The rules** ([`TypoContractTests`](../tests/Nordmann.LUI.Integration.Tests/Typos/TypoContractTests.cs)):

| The rule | What it says |
|---|---|
| the beginnings | three to ten letters: a word of two letters is no beginning, a word of three is |
| the count | the weight of the word **plus one** — SymSpell drops a count of 0 |
| the count threshold | one: a word with the weight 0 is a word |
| the order | the distance, then the length that was typed, then the count, then the ordinal |
| the head of a lookup | the first ten letters: a typo in the tenth letter is corrected, a typo in the eleventh is not |

**The measurement** — the dictionary of LUI itself, built over the whole word list:

| | |
|---|---|
| the words | 685,739 (of the 685,829 of the list) |
| the build | 2.3 s |
| the memory | **138 MB** |
| the corrected words | 684,416 of 685,739 — a typo in the third letter is corrected for 99.8 % of them |
| the fingerprint | `936f9a7240fe2d362dafb3bf9739fae078c4f0f9c145fcf42ec49f24d7061955` |
| the method | the dictionary of LUI (`TypoDictionary`), built over the whole list; the corrections of every word with one letter wrong (the third one), hashed into a SHA-256 — the same number in every run |
| machine | AMD Ryzen 7 4800U, 8 cores (16 threads), 15.4 GB RAM, Windows 11 Pro 10.0.26300, .NET 10.0.404 (runtime 10.0.15), Microsoft.Data.Sqlite 10.0.14 |

The **memory** of this record is 138 MB, on the list of `tools/fetch-wordlist.sh` — the number of the record of 2026-11-12
([the typo dictionary](./typo-dictionary.md)). It is reproduced on that list (138 MB on 2026-12-07, issue #246). The 194 MB of
the budget are of another list, the corpus `words.txt`, whose words are longer. The **fingerprint** is what an own implementation of the dictionary would
have to reproduce — and the reason the decision could be made with numbers and not with an impression.

## The write lock of a linked sync (issue #31)

> **Since 0.4.0 the sync of a linked index works in batches** ([ADR-0077](adr/0077-the-state-of-a-linked-index.md), issue #271):
> a transaction at a time, not one for the whole sync. This section is the measurement of **0.3.0** — the "before"; the numbers of the batched sync
> (the total, `LongestLock`, the step of the merge) were measured once, in the session of #275, against `v0.3.0`: see
> [The budget of 0.4.0](#the-budget-of-040-issue-275), section 4.

The sync of a linked index is **one transaction** (0.3.0): it holds the write lock of the file for as long as it runs, and every
other writer of the file waits for it ([ADR-0016](adr/0016-sync-check-rebuild.md)). The question of ADR-0016 is
whether that wait is a problem worth a second write path — the shadow build. An application answers it, not a document: a
writer of the application's table writes while the index syncs, and reports how long it waits.

**The measurement** ([`LinkedPerformance`](../tests/Nordmann.LUI.Performance.Tests/LinkedPerformance.cs), the whole German
word list, 1,000,000 entries):

| | |
|---|---|
| the lock of the sync | **26.7 s** — the same number as ADR-0015 and ADR-0016 |
| the longest wait of a write of the application | **25.8 s** |
| the writes that failed with the busy timeout of the catalog (5 s, ADR-0046) | **4 of 11** — `SQLITE_BUSY` |
| the writer | its own connection and its own busy timeout: it writes beside LUI, not through it |
| machine | AMD Ryzen 7 4800U, 8 cores (16 threads), 15.4 GB RAM, Windows 11 Pro 10.0.26300, .NET 10.0.404 (runtime 10.0.15), Microsoft.Data.Sqlite 10.0.14 |

The writer writes every 50 ms; while the lock is held, its writes wait for it — one of them waits for the rest of the
sync. With the busy timeout of the catalog the same writer fails: four of its eleven writes never got the lock.

**The decision (the owner, 2026-11-14):** the rule of ADR-0016 stands — the shadow build comes when an application reports
the lock as a problem. Nothing has changed since ADR-0016 (the same 26.7 s), and no application has reported the lock. The
note on the record of ADR-0016 says what it took.

```text
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter The_write_lock_of_a_linked_sync --logger "console;verbosity=detailed"
```

The scenario of the run is a file (ADR-0058): `prefixLength` 1,000,000 in
`tests/Nordmann.LUI.Performance.Tests/performance.scenario.json`, then the run above.

### The reset of the log before a transaction (issue #342)

Before each of its transactions a linked sync gives the write-ahead log back (ADR-0077, decision 13). `wal_checkpoint(TRUNCATE)`
was measured against `wal_checkpoint(RESTART)` with a `journal_size_limit` on the connection of the run: one table of
1,000,000 rows with one text column, single-word, batches of 10,000; a first sync, a sync that changes nothing, a sync after
1 % of the rows changed; six runs a way, the three ways alternating in one session, Release, the container of this issue
(4 cores). Median, the range in brackets; the size of the `-wal` file is read after every transaction of the sync.

| Reset | First sync | Unchanged | 1 % changed | Longest lock, first sync | Largest log | Log after the sync |
|---|---:|---:|---:|---:|---:|---:|
| `TRUNCATE` | 41.6 s (39.0–46.6) | 7.91 s (7.49–8.13) | 9.98 s (9.27–10.66) | 695 ms (680–938) | 40.2 MB | 0 MB |
| `RESTART`, limit 4 MB | 38.8 s (38.0–40.4) | 7.29 s (6.89–7.87) | 9.36 s (8.91–9.93) | 635 ms (584–740) | 40.2 MB | 4.0 MB |
| `RESTART`, limit 64 MB | 38.7 s (35.3–40.6) | 7.21 s (6.61–8.11) | 9.15 s (8.04–9.69) | 672 ms (570–697) | 40.2 MB | 40.2 MB |

`RESTART` with a limit is 6 to 9 per cent faster in each of the three syncs: the file is not cut to nothing and grown again
for every transaction. The ranges overlap; the direction is the same in every sync, and in 14 further runs of the review of
the pull request (a first sync 38.0 s against 42.1 s). The largest log is the largest transaction of the sync either way — a
batch in the first sync —, and the lock is not longer. What the limit costs is the file it leaves: 4 MB, or with a limit
above the largest transaction that transaction. A first measurement of two runs a way did not show the difference in time
and is replaced by this one. **Taken: `RESTART` with a limit of 4 MB** (owner, 2026-12-24). The numbers are of one
container and compare the ways with each other; they are no budget.

## The first load (issue #32)

The first load of a file no other process writes is `Sync` with the batch of ADR-0020 (1,000,000) — the fewest commits.
ADR-0020 gave the build the target of **3 minutes** (172.5 / 174.2 s on two containers — met); on 2026-11-04 the same
code took 194.9 / 205.9 s on a container started anew, and the target was loosened to **4 minutes** in the same breath.
Issue #32 asked for the three minutes back and named four levers.

**The lever that was measured** — the checkpoint interval of the write-ahead log
([`BudgetPerformance`](../tests/Nordmann.LUI.Performance.Tests/BudgetPerformance.cs),
`The_first_load_with_a_longer_write_ahead_log`): SQLite checkpoints the log every thousand pages, a larger interval means
fewer checkpoints — and a log of up to 400 MB. The pragma stands on the physical connection that the pool hands out to the sync, which is the connection
the sync writes through.

| The run | the machine of the record | the machine of the report |
|---|---:|---:|
| the baseline | 120.0 s | 172.9 s |
| with a log of 100,000 pages | 122.0 s | 180.8 s |
| the baseline again | 120.0 s | 165.1 s |
| the log of the file | 229 MB without the lever, 424 MB with it | 229 MB without the lever, 424 MB with it |

The lever brings **no gain** — two seconds on the machine of the record, eight on the machine of the report, against a
machine that is noisy by five seconds — and it **doubles the log**. It is **rejected**: the pragma stays where SQLite puts
it. The baseline stands at both ends of the run, because old and new are measured alternately (rule 3 of this file): the
second baseline says how much of the difference is the machine and how much is the lever.

**The two levers that were not measured** — the content table in key order, and `PRAGMA synchronous` during the first load
— are **moot** (the owner, 2026-11-15): the target holds again, so no lever is needed. The fourth lever of the issue — an
empty index in one transaction, with the content first and a rebuild after it — was measured and rejected in ADR-0016; it
stays the repair (`Rebuild()`), not the load.

**The build itself** — `Sync`, the batch of ADR-0020, the whole corpus of the repository (1,908,798 entries):

| | |
|---|---|
| the build | **120.4 s** on the machine of the record, **165.1–172.9 s** on the machine of the report |
| the file | 415 MB |
| the machine of the record | GitHub-hosted `ubuntu-24.04`, Intel Xeon 2.1 GHz, 4 cores, 15 GB, .NET 10.0.15 — the run [43653936522](https://github.com/nordmanndev/LUI/actions/runs/43653936522) |
| the machine of the report | AMD Ryzen 7 4800U, 8 cores (16 threads), 15.4 GB RAM, Windows 11 Pro 10.0.26300, .NET 10.0.404 (runtime 10.0.15), Microsoft.Data.Sqlite 10.0.14 |

**The decision (the owner, 2026-11-15):** the budget of the first load goes **back to 3 minutes** (180 s) — the promise of
ADR-0020. The four minutes of 2026-11-04 answered a miss of the three minutes at a size the corpus of the repository does
not have; against the corpus that exists, the build takes 120.4 s and 165–173 s, and the three minutes hold. **The path
of the first load does not move**: `Sync` with the batch of 1,000,000, the pragmas where SQLite puts them, and no lever in
the library.

**What is still open:** the scenario of the budget names **three million** entries, and the words corpus has 1,908,798 —
the run is **reported, not asserted** (the rule of the status table of this file), and the number at three million entries
is the one of 2026-11-04: 172.5 / 174.2 s on one container, 194.9 / 205.9 s on the next. The corpus that has three million
entries, and the limits measured against it, are the task of issue #176.

```text
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter The_first_load_with_a_longer_write_ahead_log --logger "console;verbosity=detailed"
```

The scenario of the run is a file (ADR-0058): `prefixLength` 3,000,000 and `batch` 1,000,000 in
`tests/Nordmann.LUI.Performance.Tests/performance.scenario.json`, then the run above.

## The baseline of 0.4.0 (issue #274)

`v0.3.0` (commit `56a347c`) measured against itself, to give the budget "+3 % or twice the measured noise, whichever is
larger" (#258) a noise. A cloud session is a new machine every time, so the baseline measures the noise, and every later
comparison measures the baseline and its own head **in the same session**.

- **Date:** 2026-11-21. **Machine:** Intel Xeon 2.10 GHz, 1 CPU, 4 physical / 4 logical cores, 15 GB RAM, Ubuntu 24.04.5 LTS,
  .NET SDK 10.0.403 / runtime 10.0.14, Microsoft.Data.Sqlite 10.0.14 (SQLite 3.53.3), journal `wal`, disk `ext4, local — /tmp`
  (a cloud container; nothing else ran during the runs).
- **Command** (5 times, artifacts `/tmp/baseline/run-1` … `run-5`, in the worktree of the tag):
  `TMPDIR=/tmp dotnet run -c Release --project benchmarks/Nordmann.LUI.Benchmarks -- --filter '*QueryBenchmarks*' --exporters github json --artifacts /tmp/baseline/run-N`
- **Spread:** (max − min of the 5 medians) in % of the median of the 5 medians. **A/B tolerance (the budget of #258 for a case):** max(+3 %, 2 × spread), computed from the unrounded spread.

Medians in µs per query:

| Corpus | Input | Source | run 1 | run 2 | run 3 | run 4 | run 5 | median | spread | A/B tolerance |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| titles (200000) | `apfelkuc` | Embedded | 98.4 | 96.3 | 112.3 | 100.2 | 99.8 | 99.8 | 16.1 % | +32.2 % |
| titles (200000) | `apfelkuc` | Linked | 97.8 | 100.4 | 105.0 | 97.7 | 102.3 | 100.4 | 7.3 % | +14.5 % |
| titles (200000) | `b` | Embedded | 167.8 | 175.9 | 170.0 | 167.4 | 171.0 | 170.0 | 5.0 % | +10.1 % |
| titles (200000) | `b` | Linked | 436.0 | 494.0 | 433.3 | 425.3 | 417.5 | 433.3 | 17.7 % | +35.3 % |
| titles (200000) | `haus` | Embedded | 661.9 | 632.9 | 658.4 | 653.9 | 632.7 | 653.9 | 4.5 % | +9.0 % |
| titles (200000) | `haus` | Linked | 763.8 | 772.9 | 766.4 | 751.9 | 768.8 | 766.4 | 2.7 % | +5.5 % |
| titles (200000) | `ka` | Embedded | 167.9 | 170.9 | 180.5 | 172.0 | 173.3 | 172.0 | 7.3 % | +14.7 % |
| titles (200000) | `ka` | Linked | 464.0 | 437.3 | 486.3 | 447.9 | 439.6 | 447.9 | 10.9 % | +21.9 % |
| words (200000) | `apfelkuc` | Embedded | 147.4 | 142.0 | 146.1 | 153.2 | 153.7 | 147.4 | 7.9 % | +15.8 % |
| words (200000) | `apfelkuc` | Linked | 139.9 | 138.9 | 145.4 | 146.3 | 155.4 | 145.4 | 11.4 % | +22.8 % |
| words (200000) | `b` | Embedded | 173.8 | 179.2 | 174.1 | 180.8 | 171.4 | 174.1 | 5.4 % | +10.8 % |
| words (200000) | `b` | Linked | 393.0 | 391.1 | 392.6 | 377.3 | 414.7 | 392.6 | 9.5 % | +19.0 % |
| words (200000) | `haus` | Embedded | 742.8 | 688.4 | 751.4 | 690.4 | 749.1 | 742.8 | 8.5 % | +17.0 % |
| words (200000) | `haus` | Linked | 675.0 | 774.0 | 690.3 | 709.3 | 880.6 | 709.3 | 29.0 % | +58.0 % |
| words (200000) | `ka` | Embedded | 165.7 | 185.5 | 170.0 | 173.5 | 188.5 | 173.5 | 13.1 % | +26.2 % |
| words (200000) | `ka` | Linked | 382.1 | 442.8 | 413.8 | 423.3 | 413.1 | 413.8 | 14.7 % | +29.3 % |

### The A/B rule for the rest of the release

1. A number of another session is never compared with a number of this one.
2. A PR that reports numbers runs `v0.3.0` (`git worktree add ../lui-v0.3.0 v0.3.0`) and its own head **in the same session,
   alternating** — baseline, head, baseline, head, at least 2 runs each — with `TMPDIR` on a local disk and nothing else running.
3. It compares the medians per case of that session and reads a change, in either direction, as real only above the tolerance of the case in the table
   above, max(+3 %, 2 × spread).
4. The reports of these runs are not committed to `benchmarks/results/` (`BenchmarkTablesTests` wants the reports of one run);
   the PR quotes the numbers.

### What the numbers are for

The spread of three cases is above 15 % — `titles/b/Linked` 17.7 %, `titles/apfelkuc/Embedded` 16.1 %, `words/haus/Linked`
29.0 % (its fifth run, 880.6 µs, is the outlier; the other four lie within 675–774 µs). The owner decided on 2026-11-21 to take
the numbers as they are: a cloud session gives no guarantee about the machine, and the question of the release is only whether
0.4.0 got markedly worse or better than 0.3.0 — answered once, at the end, by the performance analysis (#275). A wide case needs
a large change to count.

## The budget of 0.4.0 (issue #275)

The performance budget of #258, read once at the end of the release, on the code of `0.4.0` at commit `635211a` (the merge of #295, before #263 and #221; with the two new benchmark classes of this issue on top) against `v0.3.0` (commit `56a347c`). A cloud session is a new machine every time,
so every number below comes from **one session** and is compared only with a number of that session (the rule of
[the baseline](#the-ab-rule-for-the-rest-of-the-release)).

**Two of the four budgets are met, two are missed. A missed budget is not lowered here** (CONTRIBUTING.md, ADR-0020, ADR-0040): the numbers
stand.

| What | v0.3.0 | 0.4.0 | Allowed | Result |
|---|---|---|---|---|
| 1. Reference queries without payload (`QueryBenchmarks`, 16 cases): median per case | medians of 124.1–912.0 µs per case (the table of section 1) | 15 of 16 cases within the tolerance; `titles` / `apfelkuc` / `Linked` +22.6 % | at most max(+3 %, 2 × spread of #274) per case | **missed** (one case of 16) |
| 2. A query with payload (`PayloadQueryBenchmarks`): median over the same query without payload; allocation | no payload query measured on v0.3.0: the budget is a ratio on the same code | +0.5 % to +11.9 % per case; allocation p50 30.3 / 32.6 KB, p95 58.1 / 70.6 KB (words / titles) | at most +15 %; p50 ≤ 60 KB, p95 ≤ 100 KB | met |
| 3. `catalog.Index(definition)` after the first call (`OpenBenchmarks`) | the open call of 0.3.0, by the name of the index: 13.86 µs, 19.87 KB per call | 8.5 ns, 0 B | 0 bytes after the first call | met |
| 4. The linked sync of 1,000,000 rows: total | 26.75 s into an empty index, 26.75 s over rows the index holds, 22.70 s after 10 % of the rows were deleted | 29.05 s (+8.6 %), 45.35 s (+69.5 %), 42.75 s (+88.3 %); `LongestLock` 0.49–0.54 s, 0.79–0.89 s, 1.17–1.24 s | at most +15 % | **missed** (two of the three syncs) |

**Decision (the owner, 2026-12-04):** `0.4.0` ships with the values as measured. No limit is lowered (`budgets.json` is unchanged). The optimization of the two missed budgets and the finding about the merge step is the follow-up issue [#298](https://github.com/nordmanndev/LUI/issues/298), in the milestone 0.5.0. The numbers here are of the code at `635211a`; a later change under `src/` needs a new A/B.

### The session

- **Date and time:** 2026-12-03, 17:06–21:03 UTC (the A/B runs) and 22:23–22:58 UTC (three more runs of the payload class); the whole of it in one container,
  nothing else running — nothing was built or tested while a measurement ran. The order of the runs is in the list below.
- **Machine:** Intel Xeon Processor 2.10 GHz, 1 CPU, 4 physical / 4 logical cores, 15 GB RAM, Ubuntu 24.04.5 LTS (kernel 6.18.44),
  .NET SDK 10.0.403 / runtime 10.0.14, BenchmarkDotNet 0.15.8, Microsoft.Data.Sqlite 10.0.14 on both sides (the same package as in the baseline of #274),
  journal `wal`, disk `ext4, local — /tmp` (the report of BenchmarkDotNet names it; `TMPDIR=/tmp`).
- **The two trees:** the head is the clone of the repository on the branch of this issue; `v0.3.0` is `git worktree add ../lui-v0.3.0 v0.3.0` beside it, built in Release.
  Both were built in Release before the first run. The head's projects were built again from the same sources between the second and the third pair (the start of `tools/benchmarks.sh` that was stopped for the two extra pairs) and by the two runs of the reports at the end; the v0.3.0 ones never. Nothing under `src/` of the head differs from the commit `635211a` of #295, the head of `0.4.0` — this issue changes the benchmark project, the guard of the README and the documents. The worktree carries two additions that are measurements only and not in the repository:
  an `OpenBenchmarks` in the benchmark project (the open call of 0.3.0 takes the name of the index; the fixture hands out its catalog, as on the head), and a test
  `LinkedBudgetProbe` in the performance project (below). The head carries the same probe, uncommitted, and removed after the session.
- **The runs, in the order they ran (UTC):** `QueryBenchmarks` v0.3.0 run 1 (17:07), head run 1 (17:28), v0.3.0 run 2 (18:05), head run 2 (18:25) — the two pairs of the rule —
  then the head-only classes and the linked sync (19:00–19:32), then two more alternating pairs, v0.3.0 run 3 (19:33), head run 3 (19:56), v0.3.0 run 4 (20:18), head run 4 (20:40,
  ending 21:03), because the noise of several cases in this session was above their tolerance (see below). Every comparison uses the medians of **all four** runs of each side.
  `PayloadQueryBenchmarks` ran six times in all (section 2), `OpenBenchmarks` once on each side at 19:11–19:14.
- **The medians:** BenchmarkDotNet's median of each run (µs per query); the median of the four run medians per side; the change is the head over v0.3.0 of those two numbers.
- **Not committed:** the reports of these runs. The reports of `benchmarks/results/` are the separate run of "The reports of the run" at the end of this section; its numbers are not mixed with these.

### 1. The reference queries without payload

The tolerance of a case is the one of the table of [the baseline](#the-baseline-of-040-issue-274): max(+3 %, 2 × its spread of #274); the spread is of the baseline's five runs, on another machine.

| Corpus | Input | Source | v0.3.0 median | 0.4.0 median | Change | A/B tolerance | Result |
|---|---|---|---:|---:|---:|---:|---|
| titles | `apfelkuc` | Embedded | 125.3 | 126.5 | +1.0 % | +32.2 % | met |
| titles | `apfelkuc` | Linked | 124.1 | 152.1 | +22.6 % | +14.5 % | **missed** |
| titles | `b` | Embedded | 215.9 | 223.1 | +3.4 % | +10.1 % | met |
| titles | `b` | Linked | 536.1 | 562.9 | +5.0 % | +35.3 % | met |
| titles | `haus` | Embedded | 759.7 | 795.8 | +4.7 % | +9.0 % | met |
| titles | `haus` | Linked | 912.0 | 912.9 | +0.1 % | +5.5 % | met |
| titles | `ka` | Embedded | 224.2 | 219.9 | -1.9 % | +14.7 % | met |
| titles | `ka` | Linked | 570.9 | 571.9 | +0.2 % | +21.9 % | met |
| words | `apfelkuc` | Embedded | 185.0 | 180.6 | -2.3 % | +15.8 % | met |
| words | `apfelkuc` | Linked | 179.4 | 188.3 | +4.9 % | +22.8 % | met |
| words | `b` | Embedded | 225.7 | 210.7 | -6.6 % | +10.8 % | met |
| words | `b` | Linked | 494.6 | 488.8 | -1.2 % | +19.0 % | met |
| words | `haus` | Embedded | 902.5 | 892.3 | -1.1 % | +17.0 % | met |
| words | `haus` | Linked | 806.6 | 841.6 | +4.3 % | +58.0 % | met |
| words | `ka` | Embedded | 208.9 | 216.0 | +3.4 % | +26.2 % | met |
| words | `ka` | Linked | 484.1 | 506.5 | +4.6 % | +29.3 % | met |

**One case is missed: `titles` / `apfelkuc` / `Linked`, +22.6 % against +14.5 %.** Its four runs of v0.3.0 are 124.4, 123.7, 118.1 and 125.5 µs, those of 0.4.0 are 159.2, 155.5, 148.7 and 145.5 µs:
every run of 0.4.0 is slower than every run of v0.3.0, and the spread of each side (6.0 % and 9.0 %) is below the tolerance. The query finds no candidate (the `Hits` column of its report is 0), so the
whole difference is the fixed cost of a query, not the ranking. The same input on `Embedded` (+1.0 %) and on `words` (`Linked`, 1 hit: +4.9 %) is within the tolerance; why this one case is slower is **not known** —
nothing was profiled (out of scope for this issue).

**The other 15 cases are within the tolerance**, in both directions: from −6.6 % (`words` / `b` / `Embedded`) to +5.0 % (`titles` / `b` / `Linked`). The `Linked` cases are the queries on a linked index right after its sync
(item 5 of #271's list: the sync of 0.4.0 ends where FTS5 has nothing left to merge, not at one segment): seven of the eight are within the tolerance, medians only — no p95 was measured here.

**The noise of this session was larger than the baseline's for some cases.** The spread of the four runs (max − min, in % of the median) is above the tolerance of the case for
`titles` / `b` / `Embedded` (v0.3.0 18.0 %, 0.4.0 16.2 % against 10.1 %), `titles` / `haus` / `Linked` (10.5 % and 10.5 % against 5.5 %), `titles` / `ka` / `Linked` (v0.3.0 24.0 % against 21.9 %),
`words` / `apfelkuc` / `Embedded` (v0.3.0 19.8 % against 15.8 %), `words` / `b` / `Linked` (v0.3.0 33.0 % against 19.0 %), `words` / `haus` / `Embedded` (v0.3.0 18.4 % against 17.0 %) and
`titles` / `haus` / `Embedded` (0.4.0 9.7 % against 9.0 %). The verdict "met" of those cases rests on medians of four runs of a session that was noisier there than the baseline; none of them is within a hair of its tolerance
(the nearest is `titles` / `haus` / `Embedded` at +4.7 % against +9.0 %). This is why the session has four pairs and not two.

**Allocation per query** (BenchmarkDotNet's `Allocated`, the same in every run to the byte; the typed hits are in it):

| Corpus | Input | Source | v0.3.0 | 0.4.0 | Difference |
|---|---|---|---:|---:|---:|
| titles | `apfelkuc` | Embedded | 3,936 B | 4,688 B | +752 B (+19.1 %) |
| titles | `apfelkuc` | Linked | 3,984 B | 4,808 B | +824 B (+20.7 %) |
| titles | `b` | Embedded | 13,856 B | 15,720 B | +1,864 B (+13.5 %) |
| titles | `b` | Linked | 42,872 B | 44,816 B | +1,944 B (+4.5 %) |
| titles | `haus` | Embedded | 50,872 B | 52,736 B | +1,864 B (+3.7 %) |
| titles | `haus` | Linked | 115,104 B | 117,048 B | +1,944 B (+1.7 %) |
| titles | `ka` | Embedded | 13,696 B | 15,560 B | +1,864 B (+13.6 %) |
| titles | `ka` | Linked | 42,280 B | 44,224 B | +1,944 B (+4.6 %) |
| words | `apfelkuc` | Embedded | 5,304 B | 6,104 B | +800 B (+15.1 %) |
| words | `apfelkuc` | Linked | 5,344 B | 6,224 B | +880 B (+16.5 %) |
| words | `b` | Embedded | 13,600 B | 15,464 B | +1,864 B (+13.7 %) |
| words | `b` | Linked | 39,184 B | 41,128 B | +1,944 B (+5.0 %) |
| words | `haus` | Embedded | 41,104 B | 42,969 B | +1,865 B (+4.5 %) |
| words | `haus` | Linked | 41,201 B | 43,145 B | +1,944 B (+4.7 %) |
| words | `ka` | Embedded | 13,536 B | 15,400 B | +1,864 B (+13.8 %) |
| words | `ka` | Linked | 39,248 B | 41,192 B | +1,944 B (+5.0 %) |

A query with twenty hits allocates 1,864 B (`Embedded`) or 1,944 B (`Linked`) more on 0.4.0; a query with no hit or one hit (`apfelkuc`) 752–880 B more — of the size of the ~750 B that #280 estimated for the schema check of every
operation. In relative terms that is +13.5 % to +13.8 % for the short queries on `Embedded` and +15.1 % to +20.7 % for `apfelkuc`, and a few percent for the large ones. The allocation is not part of budget 1; it is here because it is the
cost the observations of #280 name.

### 2. A query with payload

`PayloadQueryBenchmarks`: one query of 20 hits (`MaxResults` 20, 500 candidates, `Start/Sim`, Jaro-Winkler, no correction) on two indexes of the same file, built from the same 200,000 entries of the corpus with the same definition apart from the payload type:
`bench_plain` and `bench_payload`, whose payload is a record of five fields (`SuggestionPayload`: a title that is the text of the entry, a description of about 90 characters, minutes, a rating, a category), about 200 bytes of JSON (the setup refuses a case
whose mean over the first 10,000 entries is outside 170–230 bytes, or whose query does not find twenty hits from both indexes). The inputs are `ka` and `haus`: the first draft of #262 used `apfelkuc`, which finds no hit on the titles and one on the words (the
`Hits` column of the reports of `QueryBenchmarks`), so it is not the case of the budget. Six runs in the same container, nothing else running: runs 1 and 2 inside the head runs 1 and 2 of budget 1 (their filter `*QueryBenchmarks*` matched this class too), run 3 of its own at 19:00, and runs 4 to 6 of their own at 22:23–22:58, after the
run of the reports below — the head does not change between them, and there is no baseline of another tree to alternate with: the baseline is the query without payload inside each run.

Medians in µs per query, per run (runs 1 to 6), and the ratio of the medians over the six runs (the "+15 %" of the budget; the ratio column of BenchmarkDotNet's report is a ratio of means and is in the committed report):

| Corpus | Input | Without payload, runs 1–6 | With payload, runs 1–6 | Median without / with | With over without | Allocated without / with |
|---|---|---|---|---|---:|---|
| titles | `haus` | 762.5 / 807.1 / 744.9 / 845.5 / 803.6 / 761.5 | 910.9 / 833.8 / 791.9 / 840.7 / 825.3 / 754.6 | 783.1 / 829.6 | +5.9 % | 51.52 / 66.52 KB |
| titles | `ka` | 242.5 / 217.2 / 207.3 / 221.5 / 207.8 / 211.7 | 243.2 / 245.5 / 236.8 / 230.2 / 245.1 / 227.5 | 214.5 / 240.0 | +11.9 % | 15.20 / 30.32 KB |
| words | `haus` | 924.2 / 916.9 / 846.8 / 891.9 / 963.4 / 890.0 | 923.9 / 937.7 / 894.4 / 975.0 / 857.5 / 882.8 | 904.4 / 909.2 | +0.5 % | 41.99 / 56.76 KB |
| words | `ka` | 221.2 / 215.2 / 207.6 / 210.0 / 207.2 / 232.1 | 258.1 / 231.5 / 221.7 / 231.2 / 240.8 / 237.4 | 212.6 / 234.5 | +10.3 % | 15.05 / 30.05 KB |

**The median is within +15 % in all four cases** (+0.5 % to +11.9 %). The margin is not wide for the short query: `titles` / `ka` is +11.9 % and the medians of its six runs without payload spread by 16.4 %; the run of the reports (below), outside this
count, gives +13.5 % for the same case. The payload costs about 15 KB (0.75 KB per hit, 20 hits) in every case.

**Allocation.** BenchmarkDotNet gives the mean allocation per query of a case: 30.05–66.52 KB with payload. The budget of ADR-0032 is a distribution — p50 and p95 over the inputs — and four inputs are no distribution; the single case `titles` / `haus`
(66.52 KB; 51.52 KB without payload) is one of the most expensive queries there is, not the p50. The distribution was measured with a throwaway probe test (not in the repository), by the method of `BudgetPerformance.MeasureQueries`:
`GC.GetAllocatedBytesForCurrentThread()` around each of 2,000 queries of `Corpus.Inputs` (1–8 characters) on the same two indexes of 200,000 entries, after 300 warm-up queries, `MaxResults` 20; the 2,000 queries found 15.4 (words) and 16.1 (titles) hits on average:

| Corpus | Without payload p50 / p95 / max | With payload p50 / p95 / max | Allowed |
|---|---|---|---|
| words | 15.4 / 43.3 / 45.9 KB | 30.3 / 58.1 / 60.9 KB | p50 ≤ 60 KB, p95 ≤ 100 KB |
| titles | 17.3 / 55.6 / 75.5 KB | 32.6 / 70.6 / 90.9 KB | p50 ≤ 60 KB, p95 ≤ 100 KB |

**The budget is met**: the ratio by the four cases and the allocation by the distribution. The budget is a function of the payload (the observation of #262 in #280): the 0.75 KB per hit are for a payload of about 200 bytes, not for one of several kilobytes.

### 3. `catalog.Index(definition)`

`OpenBenchmarks` (restored from `33a3129`, adapted): the open call after the first call, a query through a handle that is taken per request, the same query through a handle that is held; a single-word index of 20,000 entries, input `ka`.
BenchmarkDotNet's default job, one run per side (an allocation is exact; the time is not what this budget is about).

| Case | v0.3.0 (the open call by name) | 0.4.0 (`catalog.Index(definition)`) |
|---|---|---|
| The open call alone | 13.86 µs, 19.87 KB | 8.548 ns, **0 B** (`-` in the report) |
| A query with a handle taken per request | 151.61 µs, 34.1 KB | 126.06 µs, 15,088 B |
| The same query with a held handle | 131.55 µs, 12.88 KB | 128.42 µs, 15,088 B |

**The budget is met: the open call allocates nothing.** The two queries of 0.4.0 allocate the same 15,088 B: the handle per request costs nothing but the lookup. (A query on this small index allocates 15,088 B on 0.4.0 against 12.88 KB through a held handle of 0.3.0: about
1.9 KB more, the growth of section 1.)

### 4. The linked sync of 1,000,000 rows

The table is the 1,000,000 distinct words of `words.txt` (`LinkedPerformance`), the index is linked to it (`tag`, `id`, `name`, `usage_count`). Three syncs, in this order, on the same index: the first into an **empty** index, the second over a table
the index **already holds** (0.3.0 clears and refills in one transaction; the head deletes the search entry of every row and writes it again), and the third after 100,000 rows (10 %) were deleted from the table (the removal). The
same probe test runs on both sides (`LinkedBudgetProbe`: build the table, `Sync`, `Sync`, `DELETE FROM tag WHERE id % 10 = 0`, `Sync`; the total is the stopwatch around `Sync`; no writer beside it), v0.3.0 and head alternating, two runs each.
On the head the probe also records the seconds of every transaction of the sync by phase (the seam `AfterSyncTransaction` of the performance test) and `LuiLinkedSyncReport.LongestLock`; on v0.3.0 the lock is the whole sync, because the sync is one transaction.

| Sync | v0.3.0 run 1 / run 2 | 0.4.0 run 1 / run 2 | v0.3.0 median | 0.4.0 median | Change | Allowed | Result |
|---|---|---|---:|---:|---:|---|---|
| first, into an empty index | 26.5 / 27.0 s | 29.4 / 28.7 s | 26.75 s | 29.05 s | +8.6 % | +15 % | met |
| second, every entry replaced | 26.4 / 27.1 s | 44.7 / 46.0 s | 26.75 s | 45.35 s | +69.5 % | +15 % | **missed** |
| third, 100,000 rows removed | 22.8 / 22.6 s | 42.6 / 42.9 s | 22.70 s | 42.75 s | +88.3 % | +15 % | **missed** |

**The budget is missed** on the second and the third sync; the first is within it. (The head's own test, `A_linked_sync_of_a_million_rows_beside_a_writer_with_a_generous_timeout_never_busies_it_stays_cancellable_and_keeps_the_wal_small`, run twice in the same session,
gives 29.2 and 30.8 s for the first sync (it follows a cancelled first sync that kept 50,000 rows), 45.7 and 46.9 s for the second without a writer, and 43.3 and 45.4 s for the third with two writers beside it — the same picture.)

**`LongestLock` and the transactions by phase** (head; count / longest / median seconds; probe run 1, then run 2). On v0.3.0 the longest lock is the whole sync: 26.5–27.0 s, 26.4–27.1 s and 22.6–22.8 s.

| Sync | `LongestLock` | lease | batch | removal | merge |
|---|---|---|---|---|---|
| first | 0.54 s, 0.49 s | 1 / 0.02 / 0.02; same | 100 / 0.54 / 0.26; 100 / 0.49 / 0.27 | 1 / 0.01 / 0.01; same | 6 / 0.36 / 0.29; 6 / 0.31 / 0.27 |
| second | 0.79 s, 0.89 s | 1 / 0.00 / 0.00; same | 100 / 0.79 / 0.42; 100 / 0.89 / 0.43 | 1 / 0.02 / 0.02; same | 10 / 0.40 / 0.29; 10 / 0.41 / 0.37 |
| third | 1.24 s, 1.17 s | 1 / 0.05 / 0.05; same | 90 / 0.66 / 0.41; 90 / 0.70 / 0.41 | 11 / 0.37 / 0.32; 11 / 0.36 / 0.31 | 6 / 1.24 / 0.30; 6 / 1.17 / 0.29 |

- **The merge step.** `LinkedSync.DefaultMergePages` is 4,096 pages. In the first and the second sync a merge step (0.31–0.50 s over the probe and the head's test) is shorter than the longest batch. In the third sync, after the removal, the longest merge step is
  1.24 and 1.17 s in the probe and 1.31 and 1.34 s in the head's test — **longer than the longest batch** (0.66, 0.70, 0.66 and 0.73 s) in all four runs, and it is, to the rounding, the `LongestLock` of that sync. The rule of #271 (move `N` if a step is longer than a batch) says
  lower it; **it was not changed here** (no optimization in this issue) — the finding is part of [#298](https://github.com/nordmanndev/LUI/issues/298).
  #298 changed the merge to go down to one segment (a first step with `'merge', -N`, the later ones with `'merge', N`; for the query of budget 1, below). In its A/B run (one session)
  the longest merge step of the third sync was 1.35 and 2.21 s before the change and 0.69 and 0.47 s after it, against the longest batch of the same runs (0.55 and 0.50 s): about one
  batch, where it was up to four — `N` stays.
- **The first removal step.** The longest of the eleven removal steps took 0.36–0.38 s against a median of 0.31–0.35 s in the four runs, so the first one cannot have held the lock for the 3.14 s of #271's first run: that agrees with the fix of #271, which turns FTS5's own merge off during the removal.
- **The batch size.** One run each of the probe on the head, same session, not alternated: `BatchSize` 50,000 gives 20.1 / 31.6 / 30.5 s for the three syncs (`LongestLock` 1.10 / 1.96 / 1.58 s), 100,000 gives 19.1 / 29.5 / 29.5 s (`LongestLock` 1.97 / 2.99 / 3.00 s), against
  the default 10,000's 29.05 / 45.35 / 42.75 s (`LongestLock` 0.49–0.54 / 0.79–0.89 / 1.17–1.24 s). Against the medians of v0.3.0 that is −24.9 % / +18.1 % / +34.4 % at 50,000 and −28.6 % / +10.3 % / +30.0 % at 100,000. A bigger batch is faster and
  holds the lock longer; the third sync is above +15 % at both sizes. The default was not changed.
- **The starvation of a second writer** (`LinkedPerformance`, the head's test, run 1 / run 2): a writer with a busy timeout of 30 s was never refused (37 and 32 writes, the longest wait 4.85 and 5.87 s, 0 failed); a writer with a busy timeout of 2 s (twice the longest
  batch of the second sync, rounded up) had 36 and 41 writes succeed, waited up to 1.81 and 2.12 s, and 7 and 8 writes failed with `SQLITE_BUSY` — the numbers #271 documented (4 failed of 38 in its one run); no pause was added (the owner's option C).
- **The old test, `The_write_lock_of_a_linked_sync`, on both sides, `prefixLength` 1,000,000 in the scenario file of each tree for the run** (a writer beside the sync, the first sync with a 60 s busy timeout, the second with the 5 s of the catalog):
  on v0.3.0 the sync took 26.7 s, the writer got 3 writes in, the longest wait 26.5 s; the second sync with the catalog's timeout: 3 writes, 5 failed with `SQLITE_BUSY`.
  On the head the first sync took 29.4 s (+10.1 % over the 26.7 s, one run each), the writer made 11 writes, the longest wait 10.4 s, 0 failed; the second sync: 38 writes, 0 failed.

### What to look at (the observations of #280; nothing here was changed or profiled)

**Budget 1, `titles` / `apfelkuc` / `Linked` (+22.6 %).** The query finds no candidate, so the cost is the fixed cost of an operation. #280 names, for this: the `PRAGMA schema_version` of every operation (`Database.ReadSchemaCounter`, `IndexGuard.Check`:
a command, a data reader and a boxed `long`, about 750 B and one more statement per operation — the +752 B / +824 B measured above are of that size); its suggested ways out are to put the pragma into the first statement of the query (a command text of two statements)
or to read it through the raw SQLitePCL handle without a command. The other cost of #280 for a query, that `LuiIndex<TKey>.Search` converts the result twice, has nothing to convert for a query without a hit. Why this one case is slower and the same input on `Embedded` is not
is not explained by any observation; it needs a profile of its own, which is an issue of its own, [#298](https://github.com/nordmanndev/LUI/issues/298), and not part of this one.
**Found in #298:** the linked sync left its search index in two or three segments (`'merge', N` stops when every level holds fewer than four), the embedded sync and the sync of 0.3.0 in one
(`optimize`); a query looks up every segment. With the merge down to one segment the A/B run of #298 (v0.3.0 and the head alternating, two runs each, one session) has all 16 cases within
the tolerance — `titles` / `apfelkuc` / `Linked` −2.8 % (80.0 / 86.4 µs against 81.7 / 80.1 µs), where the same session gave +23.2 % before the change.

**Budget 4, the second and the third sync.** #280 (from #271): a sync into an index that holds the rows is dearer than into an empty one — the head deletes the search entry of every replaced row and writes it again (a contentless FTS5 table with `contentless_delete`
marks a delete in the segments, and its cost grows with the number of segments, which `automerge` off lets grow during the sync), where 0.3.0 cleared the table in one statement; the removal is dear per entry; `gen` and its index cost every write of an entry (a column and a B-tree entry
more per row); every batch reads its range three times; the lease costs two one-row `UPDATE`s per transaction (below anything measured here). None of them was measured separately. The batch size (above) is the one lever whose numbers exist: it moves the second sync from +69.5 % to +10.3 % at 100,000.

**Found in #298 (ADR-0081):** the sync wrote every row again, changed or not. LUI's table of a linked index now keeps a fingerprint of the text (`text_hash`, XxHash3), and a batch
writes the search entries of the rows that are new or whose text, weight or priority changed only. The probe of the second, the third and a fourth sync (one row in seven of the rest
gets a new text: 128,572 rows), `prefixLength` 1,000,000, one session, v0.3.0, `dev` (after #315) and the change alternating, two runs each:

| Sync | v0.3.0 | `dev` | the change | the change against the median of v0.3.0 | `LongestLock` of the change |
|---|---|---|---|---:|---|
| first | 17.7 / 17.6 s | 19.0 / 19.6 s | 17.4 / 18.4 s | +1.4 % | 0.33 / 0.34 s |
| second | 17.6 / 17.4 s | 30.9 / 31.3 s | 5.6 / 5.5 s | −68.3 % | 0.08 / 0.08 s |
| third | 15.2 / 15.5 s | 30.4 / 30.3 s | 7.8 / 7.9 s | −48.9 % | 0.40 / 0.42 s |
| fourth | 15.5 / 15.4 s | 27.4 / 28.7 s | 10.8 / 10.6 s | −30.7 % | 0.46 / 0.47 s |

The first sync stays within the tolerance (+3 %). Each side found the 128,572 changed rows by the new text. A first version of the change took 26–27 s for the first sync and
24–25 s for the fourth: without statistics SQLite ran the drop and the search statement of a batch over every entry of the index and looked each one up among the changed rows
(2.4 s each per sync); a `CROSS JOIN` fixes the order, and `LinkedUnchangedRowsTests` holds the plan.

**Not missed, but where the cost sits.** The allocation of a query grew by 1,864 B (`Embedded`) and 1,944 B (`Linked`) for twenty hits. #280 names two candidates: the schema check of every operation (~750 B) and the double conversion of the result; how the growth divides between them was not measured. For the payload (budget 2, observations of #262 in #280): `SerializedPayload.Read` copies the blob of every hit into a `byte[]` that is read once, and the typed handle builds the result a second time with a payload on it.
**Found in #298:** the double conversion is gone — the query hands each hit to a sink of the handle, which makes the typed hit at once (ADR-0073).
A query with twenty hits (`kuc`, 2,000 entries embedded, 50 rows linked, no payload; `GC.GetAllocatedBytesForCurrentThread` around the typed
`Search`, the smallest of five rounds of 1,000 calls after 300 warm-up calls) allocates 1,184 B (`Embedded`, 38,824 → 37,640 B) and 1,152 B
(`Linked`, 16,936 → 15,784 B) less. This is not a run of the A/B rule above: it compares the base branch (`dev` at `9624a70`) with the head
in one session, with an integration test that was not committed, because what changed is the allocation of this one step, and a count of
bytes is the same on every run.

### The commands of the session

```text
git worktree add ../lui-v0.3.0 v0.3.0
export PATH=$PATH:/usr/lib/dotnet DOTNET_ROOT=/usr/lib/dotnet TMPDIR=/tmp
# QueryBenchmarks, in the tree of the side (the head: the repository; v0.3.0: ../lui-v0.3.0), after dotnet build -c Release in each:
dotnet run -c Release --no-build --project benchmarks/Nordmann.LUI.Benchmarks -- --filter '*QueryBenchmarks*' --exporters github json --artifacts /tmp/ab/<run>   # runs 1 and 2 of both sides
dotnet run -c Release --no-build --project benchmarks/Nordmann.LUI.Benchmarks -- --filter 'Nordmann.LUI.Benchmarks.QueryBenchmarks.*' --exporters github json --artifacts /tmp/ab/<run>   # runs 3 and 4
dotnet run -c Release --no-build --project benchmarks/Nordmann.LUI.Benchmarks -- --filter '*PayloadQueryBenchmarks*' --exporters github json --artifacts /tmp/ab/payload-head-<n>   # head only: run 3 at 19:00, runs 4 to 6 at 22:23–22:58 (runs 1 and 2 are inside the head runs 1 and 2 of QueryBenchmarks)
dotnet run -c Release --no-build --project benchmarks/Nordmann.LUI.Benchmarks -- --filter '*OpenBenchmarks*' --exporters github json --artifacts /tmp/ab/<open-run>   # both sides, one run each
# the linked sync: prefixLength 1000000 in tests/Nordmann.LUI.Performance.Tests/performance.scenario.json of each tree for the run, then
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --no-build --filter 'FullyQualifiedName~LinkedBudgetProbe' --logger "console;verbosity=detailed"   # v0.3.0, head, v0.3.0, head (LUI_PROBE_BATCH=50000 / 100000 for the batch sizes)
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --no-build --filter 'FullyQualifiedName~The_write_lock_of_a_linked_sync' --logger "console;verbosity=detailed"   # v0.3.0, then head
dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --no-build --filter 'FullyQualifiedName~A_linked_sync_of_a_million_rows' --logger "console;verbosity=detailed"   # head, twice
```

### The raw medians of every A/B run

`QueryBenchmarks`, the median of each run in µs per query (the order of the runs is the order they ran in: v0.3.0 and head alternating):

| Corpus | Input | Source | v0.3.0 run 1 | run 2 | run 3 | run 4 | 0.4.0 run 1 | run 2 | run 3 | run 4 |
|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| titles | `apfelkuc` | Embedded | 138.2 | 117.7 | 123.3 | 127.3 | 128.6 | 125.6 | 127.4 | 123.2 |
| titles | `apfelkuc` | Linked | 124.4 | 123.7 | 118.1 | 125.5 | 159.2 | 155.5 | 148.7 | 145.5 |
| titles | `b` | Embedded | 220.6 | 211.0 | 211.2 | 249.8 | 219.4 | 242.6 | 206.4 | 226.9 |
| titles | `b` | Linked | 530.5 | 521.5 | 541.6 | 551.4 | 554.0 | 654.4 | 571.7 | 553.5 |
| titles | `haus` | Embedded | 747.7 | 778.5 | 753.7 | 765.7 | 845.3 | 768.1 | 811.6 | 779.9 |
| titles | `haus` | Linked | 945.7 | 919.5 | 904.6 | 849.5 | 899.6 | 923.7 | 995.6 | 902.0 |
| titles | `ka` | Embedded | 229.7 | 231.5 | 217.5 | 218.8 | 213.8 | 221.6 | 230.3 | 218.3 |
| titles | `ka` | Linked | 574.5 | 561.8 | 567.3 | 698.6 | 587.5 | 556.3 | 592.8 | 546.8 |
| words | `apfelkuc` | Embedded | 183.1 | 170.2 | 186.8 | 206.9 | 180.4 | 180.9 | 188.8 | 179.5 |
| words | `apfelkuc` | Linked | 179.1 | 176.0 | 179.7 | 186.1 | 188.2 | 192.4 | 188.3 | 186.2 |
| words | `b` | Embedded | 220.1 | 231.3 | 214.6 | 234.7 | 220.8 | 207.4 | 214.1 | 200.2 |
| words | `b` | Linked | 489.2 | 433.9 | 597.0 | 500.0 | 467.1 | 494.0 | 534.0 | 483.6 |
| words | `haus` | Embedded | 908.0 | 827.3 | 993.6 | 897.0 | 891.0 | 898.7 | 893.5 | 850.8 |
| words | `haus` | Linked | 737.7 | 816.2 | 805.7 | 807.5 | 829.2 | 854.1 | 884.6 | 822.8 |
| words | `ka` | Embedded | 206.7 | 218.4 | 211.1 | 200.3 | 226.2 | 213.7 | 216.9 | 215.0 |
| words | `ka` | Linked | 490.9 | 467.9 | 485.1 | 483.0 | 505.0 | 508.1 | 509.3 | 498.7 |

The runs of the linked sync are in the tables of section 4 (the three totals of each probe run, the phases of the head). The runs of `PayloadQueryBenchmarks` are in section 2, those of `OpenBenchmarks` in section 3.

### The reports of the run (`benchmarks/results/`)

`tools/benchmarks.sh`, all seven benchmark classes in one run (BenchmarkDotNet's default job, 59 cases, 58 min 3 s), from 2026-12-03 23:03 to 2026-12-04 00:02 UTC, in the same container as the session above: `benchmarks/results/` now holds
`QueryBenchmarks`, `SettingsBenchmarks`, `CorrectionBenchmarks`, `WriteBenchmarks`, `TextBenchmarks` and the two new ones, `PayloadQueryBenchmarks` and `OpenBenchmarks`, and the tables — in the README then, in [this record](#the-tables-of-the-run) since #456 — are rendered from them by `BenchmarkTablesTests`
(which `tools/benchmarks.sh` runs at its end: 16 tests, all green). Their numbers are **not** mixed with the A/B session: they are one run each, on a container that had run the session for hours, and the comparison with v0.3.0 is the one above.
A first attempt of this run (21:03–22:22 UTC, 1 h 18 min) was thrown away: its report of `PayloadQueryBenchmarks` had lost two of its eight rows to a bug of `ReportWriter` (an empty row between two groups was taken for the second separator of the table),
which the fix of the same issue removes; nothing of it is committed.

Two things of this run that the A/B did not give:

- **The ratio column of `PayloadQueryBenchmarks`** (BenchmarkDotNet's ratio of means; the ratios of the medians in brackets): `titles` / `haus` 1.16 (+9.6 %), `titles` / `ka` 1.14 (+13.5 %), `words` / `haus` 0.98 (−3.9 %), `words` / `ka` 1.10 (+12.2 %) —
  within +15 % as in the six runs of section 2, the short query on the titles again the nearest. The allocation of the report is that of the session, to the byte.
- **The single writes of `WriteBenchmarks`** are slower than in the reports of 2026-11-19 (`UpdateWeight` 459.9 µs against 334.6 µs, `UpsertTheSame` 194.6 µs against 131.0 µs, `UpsertAnotherText` 494.9 µs against 306.9 µs, means) and allocate more (3.25 / 4.51 / 4.51 KB against
  2.73 / 3.96 / 3.96 KB). That is **no comparison**: the machine is another (2.1 against 2.3 GHz, another container) — rule 1 of the A/B rule — and a comparison of the writes of v0.3.0 and 0.4.0 in one session was not part of this issue and was not run. #280 names a candidate:
  the single own write runs `BEGIN IMMEDIATE`…`COMMIT` with the schema-counter check inside, one transaction where 0.3.0 had one autocommit statement. The write budget of ADR-0020 (p95 ≤ 1 ms, `BudgetPerformance`) was not measured here either.

## The tables of the run

The tables of the BenchmarkDotNet run are **generated** from BenchmarkDotNet's own reports in
[`benchmarks/results/`](../benchmarks/results/). They stand here, between two markers, and a test
(`BenchmarkTablesTests`) fails when the tables and the reports differ: a number here always has a run behind it. The
README links to this section (the tables stood in it from 2026-11-06 to 2026-12-29, ADR-0039). **Every line names the
number of hits its query found** — a line without it can measure nothing and look healthy (the input `ka` found nothing
in the report of the day), and a line that measures no query says so with a dash (issue #124). Run them again with
`tools/benchmarks.sh`.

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

## The payload path and `CheckPayloads()` (issue #440)

Six small observations of #280 that had no number. Measured on 2026-12-27 with an integration test that was not committed
(`GC.GetAllocatedBytesForCurrentThread` around the typed call, 3,000 calls after 300 warm-up calls; a count of bytes is the same
on every run): 200,000 words of the German word list, single-word, no typo tolerance, a Linux container of four cores, .NET 10,
Release. The payload is the one of `PayloadQueryBenchmarks`, 189 bytes of JSON on average; the small one is a struct of two
`int` in eight bytes.

**A query with twenty hits** (`sch`, `berg`, `haus`; with ten hits every number below is half):

| | bytes a query | of it the point | share of the query |
|---|---:|---:|---:|
| embedded, no payload | 25,712 – 38,832 | | |
| embedded, payload of 189 bytes | 40,712 – 53,896 (+14,864 to +15,064) | 1. the stored bytes copied into a `byte[]`: 216 B a hit, 4,320 B | 8 – 11 % (29 % of what the payload adds) |
| | | 2. the `object?[]` of the payloads of the hits: 184 B | 0.3 – 0.5 % |
| embedded, payload of 8 bytes | +808 | 1. 32 B a hit, 640 B | 1.6 – 2.4 % |
| linked, no payload | 25,848 – 38,632 | | |
| linked, one text column as the payload | +1,456 | 3. the `LuiPayloadRow` of a hit: 32 B, 640 B | 1.6 – 2.3 % |

The rest of what a payload of 189 bytes adds — about 530 B a hit — is the payload itself: the object, its three strings, and
what the serializer needs to read them. The time of the query was the same with and without the payload within the scatter of
the session (503 to 560 µs for `sch` and `haus`), as in `PayloadQueryBenchmarks`.

**A write with a payload that is a value type** (4.): a single `Upsert` allocates 4,771 B with the struct and 4,780 B without a
payload — the box of 24 B is not seen. `UpsertMany` of 10,000 entries: 1,019 B an entry against 955 B; of the 64 B, 24 B are
the box (2.4 %) and 32 B the eight bytes the serializer returns.

**None of the four is changed.** The copy of the stored bytes (1.) is the one that is seen, a tenth of what a query with a
payload of this size allocates and nothing in its time. Reading without it means a buffer of a pool for every hit, held until the
hit is made, in the path of every query with a payload; that is more code in the hot path than a tenth of the bytes is worth.
The other three are below 3 %.

**`CheckPayloads()` on an index where no payload can be read** (6.): 100,000 entries, a serializer that throws for each. The
check threw and caught an exception of its own for every entry, beside the one of the serializer. It now asks for the reason
instead of catching it; the list is the same, entry by entry and message by message (a test compares the message with the one
of the query, and counts the exceptions). The base and the change alternating, two runs each of three calls:

| | 100,000 entries, none readable | allocated |
|---|---:|---:|
| before | 650 / 677 / 656 ms · 667 / 671 / 711 ms | 107.6 MB |
| after | 446 / 470 / 366 ms · 460 / 464 / 357 ms | 100.4 MB |

A third faster. What is left is the read (82 to 190 ms when every payload reads) and the exception of the serializer, which is
the application's — 100,000 exceptions thrown and caught take about 300 ms on this machine by themselves.

**The one snapshot of `CheckPayloads()`** (5.) is described in [`api.md`](./api.md#finding-the-payloads-that-cannot-be-read);
the call is not changed.

## The A/B run of the 0.5.0 schema package (issue #333)

The three schema changes of [ADR-0082](adr/0082-the-schema-of-0-5-0-drops-what-no-statement-reads.md) — no unique index on the packed rowid (#331), no
`_docsize` table (#332), the text stored once with VIRTUAL normalised columns (#333) — were measured together, by [the A/B rule](#the-ab-rule-for-the-rest-of-the-release) (ADR-0082, decision 5):
baseline `dev` at `40004e9`, head `dev` at `ac64662` (the range also holds #330, a test seam in `CountingConnection`, inert when no recorder runs), the same session, alternating baseline / head / baseline / head, two runs each, `TMPDIR` on a local disk,
nothing else running. The reports are not committed.

### Queries (`QueryBenchmarks`, 16 cases)

Medians per case over the two runs, against the tolerance of the case (max(+3 %, 2 × spread), the table of [the baseline of 0.4.0](#the-baseline-of-040-issue-274)).

| Corpus | Input | Source | Baseline µs | Head µs | Change | Tolerance | Result |
|---|---|---|---:|---:|---:|---:|---|
| titles | `apfelkuc` | Embedded | 112.1 | 104.6 | −6.8 % | +32.2 % | met |
| titles | `apfelkuc` | Linked | 104.9 | 104.7 | −0.2 % | +14.5 % | met |
| titles | `b` | Embedded | 175.3 | 180.2 | +2.8 % | +10.1 % | met |
| titles | `b` | Linked | 495.2 | 479.1 | −3.3 % | +35.3 % | met |
| titles | `haus` | Embedded | 716.6 | 689.2 | −3.8 % | +9.0 % | met |
| titles | `haus` | Linked | 780.3 | 763.1 | −2.2 % | +5.5 % | met |
| titles | `ka` | Embedded | 173.7 | 175.0 | +0.7 % | +14.7 % | met |
| titles | `ka` | Linked | 491.4 | 480.4 | −2.2 % | +21.9 % | met |
| words | `apfelkuc` | Embedded | 161.8 | 145.9 | −9.8 % | +15.8 % | met |
| words | `apfelkuc` | Linked | 152.0 | 155.2 | +2.2 % | +22.8 % | met |
| words | `b` | Embedded | 177.1 | 176.2 | −0.5 % | +10.8 % | met |
| words | `b` | Linked | 408.0 | 410.1 | +0.5 % | +19.0 % | met |
| words | `haus` | Embedded | 787.2 | 779.8 | −0.9 % | +17.0 % | met |
| words | `haus` | Linked | 712.2 | 743.4 | +4.4 % | +58.0 % | met |
| words | `ka` | Embedded | 172.9 | 175.4 | +1.4 % | +26.2 % | met |
| words | `ka` | Linked | 434.4 | 414.8 | −4.5 % | +29.3 % | met |

All 16 cases are within their tolerance; none is a real change in either direction. The allocation per query is unchanged.

### Single writes (`WriteBenchmarks`, 200,000 entries, means of the two runs; with two runs the mean is the median)

| Method | Baseline µs | Head µs | Change | Allocated |
|---|---:|---:|---:|---:|
| `UpdateWeight` | 535.2 | 404.2 | −24.5 % | 3.25 KB, unchanged |
| `UpsertTheSame` | 188.8 | 180.0 | −4.7 % | 4.51 KB, unchanged |
| `UpsertAnotherText` | 480.5 | 431.1 | −10.3 % | 4.51 KB, unchanged |

The two runs of each side lie 2–7 % apart for `UpdateWeight` and `UpsertAnotherText`; the head's slower run (413.8 / 443.9 µs) is still faster than the
baseline's faster run (518.5 / 476.1 µs). The saving is the fewer pages a write dirties (ADR-0082, decisions 1 and 2).

### Linked sync of one million rows (probe, batch 10,000; seconds)

| Sync | Baseline | Head | Longest lock, baseline | Longest lock, head |
|---|---:|---:|---:|---:|
| first | 22.6 / 24.3 | 22.3 / 24.3 | 0.46 / 0.46 | 0.41 / 0.52 |
| second (nothing changed) | 6.9 / 7.2 | 7.0 / 7.9 | 0.10 / 0.10 | 0.11 / 0.12 |
| third (100,000 removed) | 10.0 / 10.5 | 9.5 / 11.0 | 0.61 / 0.58 | 0.55 / 0.68 |

The runs of one side differ by up to 16 % among themselves, which is more than any difference between the sides: the sync is neither slower nor faster.
The longest lock (0.10–0.68 s) stays far below the 5 s busy timeout of the catalog (ADR-0046), against the 26.7 s that 0.3.0 held it ([the write lock of a linked sync](#the-write-lock-of-a-linked-sync-issue-31)).
