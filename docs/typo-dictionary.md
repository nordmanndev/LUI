# The typo dictionary

> How the memory of the correction is built, and what every distance costs. The
> distances are an enumeration (`LuiTypoDistance`) and not a free number, because
> the dictionary grows with every additional error — so the numbers below are
> the reason the enumeration has three values and not an `int`.

---

## 1. What the dictionary holds

The correction answers a question that FTS5 cannot: the input has no word
start, but it is one or two letters away from one. The answer comes from a
dictionary of the **word beginnings** of the index.

| Step | What happens |
|---|---|
| The text of every entry | is normalised into its search form — the same form FTS5 indexes ([the normalisation](./normalization.md)) |
| Its words | are cut: every word of three letters or more contributes its **beginnings of 3 to 10 letters** (`apf`, `apfe`, `apfel`, …, `apfelkuche`) — to 12 or 15 with a longer reach of the index ([below](#what-every-reach-costs-adr-0095)) |
| Every beginning | goes into a [SymSpell](https://github.com/wolfgarbe/SymSpell) dictionary, with the weight of its text |

The dictionary of SymSpell is a **symmetric delete** dictionary: for every word
it keeps the word itself and its *delete variants* — the words that come from it
by deleting one, two, … letters. A lookup deletes the letters of the input in
the same way and looks the deletes up. The number of the delete variants is
what makes the **second** error expensive:

| Distance | Delete variants per beginning | What is forgiven |
|---|---|---|
| `None` | none — **LUI builds no dictionary at all** | nothing |
| `OneError` | the word + its deletions of one letter (7 with a prefix length of 7) | a letter left out, one too many, one wrong, two swapped |
| `TwoErrors` | the word + its deletions of one letter + its deletions of two (21 more) | two of the above |

**The distance `None` is free because LUI builds nothing — not because the
dictionary of SymSpell would be small.** SymSpell keeps the *same* delete
variants at the distance 0 as at the distance 1: the distance says how many
deletions a **lookup** accepts, and the delete variants of the dictionary are
the ones of one deletion either way. Measured over the beginnings of the corpus
of the measurement (647,948 of them): **880,384 entries at the distance 0 and
at the distance 1**, 1,367,891 at the distance 2. A dictionary of the distance 0
would cost the memory of the one of the distance 1 — and it could never correct
anything.

The prefix length of the dictionary is **7**: SymSpell keys a word by its first
seven letters, and the correction looks a word up by its first ten letters
(the reach of the index; ten by default), so a word longer than ten letters is corrected by its
beginning and keeps the rest.

**What the ten letters mean for an input** (ADR-0012; with a longer reach, ADR-0095, read twelve or fifteen for the ten,
and one fewer for the nine):

- A typo in the first ten letters is corrected; a typo after the tenth is not — the rest of the word is kept as it was
  typed. `apfelkuchxn` is corrected, `apfelkuchenxbrötchen` is not.
- A letter left out of the first nine letters of a word of eleven letters or more (an input of ten or more) is corrected
  too (issue #381). The beginning it should match is one letter longer than ten, and the dictionary does not hold it; so when the first ten
  letters find nothing at one edit, the first nine are looked up (and, at `TwoErrors`, the first eight), and the rest of
  the word follows the correction: `zitrnenkuchen` → `zitronenku` + `chen`. Only beginnings of ten letters count from a
  shorter head — the ones the first ten cannot reach. This costs one or two more lookups per such word on the correction
  path, and no memory.
- What stays: **the tenth letter left out** is corrected wrongly (`zitronenkchen` → `zitronenkuhen`), because the first ten
  letters find a beginning one edit away and the shorter heads are not asked; and **a letter moved** (one left out, one
  too many further on) gets a half-correction that is no word of the index — its search finds nothing, and the query takes
  the next correction. The measurements are in the note of ADR-0012.
- An input of fewer than three letters (in a multi-word index: without its spaces) is never corrected: it is too short
  for a trigram and takes the prefix path, which answers it from the prefix columns (ADR-0008), and the dictionary holds
  no beginning shorter than three letters.

**The contract with the package is measured** ([ADR-0064](adr/0064-the-dependency-on-symspell-stays.md),
issue #44): `TypoContractTests` pins the rules above — the beginnings of three to ten letters, the count of a word (its
weight plus one), the count threshold of one, the order of the corrections and the head of ten letters — and measures the
dictionary over the whole word list of `tools/fetch-wordlist.sh`: 685,739 words, **138 MB**, and a fingerprint of the corrections that an own
implementation of the dictionary would have to reproduce. The numbers are in
[`docs/benchmarks-history.md`](./benchmarks-history.md#the-contract-with-symspell-issue-44).

## 2. What every distance costs

The numbers were **measured**, not estimated, on **two German word lists** of 685,739 words each — on the corpus with one
index and one database per distance, on the list of `fetch-wordlist.sh` with `TypoDictionary` directly (the memory is the same
either way). The budgets of `budgets.json` are measured on the first, the contract test and the first records
(ADR-0012, ADR-0020, ADR-0054) on the second:

- **the corpus** `tests/TestData/corpora/words.txt.gz` ([ADR-0059](adr/0059-the-corpora-are-four-fixed-files-in-the-repository.md),
  its first 685,739 entries; [kkrypt0nn/wordlists](https://github.com/kkrypt0nn/wordlists)), 14.5 letters a word on average;
- **the list of [`tools/fetch-wordlist.sh`](../tools/fetch-wordlist.sh)** (685,829 words of
  [enz/german-wordlist](https://github.com/enz/german-wordlist); 685,739 of them are used: the words of three letters or more,
  without a digit), 11.4 letters a word on average.

| Distance | The dictionary | The build (corpus) | The memory (corpus) | The memory (fetch-wordlist) |
|---|---|---|---|---|
| `None` | **not built** — the state stays `NotBuilt` | **0.0 s** | **0 MB** | **0 MB** |
| `OneError` | built | **4.0–5.2 s** | **194 MB** | **138 MB** |
| `TwoErrors` | built | **10.7–12.2 s** | **388 MB** | **241 MB** (240.7 MB; the record of 2026-11-12: 240 MB) |

**The time belongs to the machine and to the run below** (ADR-0041): it is a
measurement, not a promise, and it is not reproducible — a parallel job on the
same machine makes it twice as slow. **The memory** is the same on every run: a size depends on the words, not on the
machine. It is the same with the workstation and the server GC, built directly or through an index, on a Linux container and
on a hosted runner, and the code of `0.1.1`, `0.2.0` and `0.3.0` gives the same (2026-11-19, issue #242; 2026-12-07, issue
#246). **The two lists explain the two numbers** (issue #246): the words of the corpus are longer, so more of them reach the
head of ten letters and give more and longer beginnings (three to ten letters), each with delete variants of its own. The 138 MB and 240 MB of the first records were measured on
the list of `fetch-wordlist.sh`, the 194 MB and 388 MB since #242 on the corpus; each of them is reproduced on its own list.

On the corpus, two errors cost **2.0 times** the memory of one and about **2.5 times** the time — and
**188 MB more than the budget of ADR-0020** allows (on the list of `fetch-wordlist.sh`: 1.7 times, 41 MB more) (ADR-0020: *typo dictionary, 700,000
different words: ≤ 200 MB, build ≤ 10 s*). The build time of one error is inside the
budget; the memory of two errors is not. (No build-time budget exists for two errors: 10.7–12.2 s are reported, not asserted.) The budget was written for one error, and it holds
for one error. The two-error distance has a budget of its own in `budgets.json`
(ADR-0056): first 240 MB, then 260 MB (issue #175, decision of the owner, 2026-11-14) — both
were set against the number of 2026-11-12, measured on the shorter list of `fetch-wordlist.sh` — and since issue #242
(decision of the owner, 2026-11-19) **420 MB**, a reserve of 8 % over the 388 MB measured here. A test holds the
size against the limit on every run of the lane.

The column of `fetch-wordlist.sh` is the number of ADR-0012 and ADR-0054 — the same word list, the same 138 MB. A measurement is comparable
with an old one only on the same list.

### The machine, the corpus, the method

*This section describes the **first** measurement (2026-11-12), on the list of `fetch-wordlist.sh` (138 MB, 240 MB). The
corpus columns of section 2 are of 2026-11-19: run on a Linux container (4 cores, .NET 10.0.14), with
`dotnet test tests/Nordmann.LUI.Performance.Tests --filter "FullyQualifiedName~BudgetPerformance"` at the full scenario.
The command of the table below reads the corpus since #123 (2026-11-12), so it no longer gives the numbers of this record. The
column of `fetch-wordlist.sh` of section 2 was measured again on 2026-12-07 (issue #246, Linux container, .NET 10.0.14):
`TypoContractTests` for one error, and the same build with `LuiTypoDistance.TwoErrors` in a probe that is not committed —
`TypoDictionary` over the words of three letters or more without a digit, `GC.GetTotalMemory(true)` before and after.*

| What | Value |
|---|---|
| The date | 2026-11-12 |
| The corpus | `artifacts/wordlist/german-words.txt` — 685,829 words, the German word list of [enz/german-wordlist](https://github.com/enz/german-wordlist) (CC0) |
| The machine | Intel Xeon Platinum, 2 cores, 3.0 GB RAM, Debian 12 (bookworm), .NET 10.0.403 — the load average of the machine was 1.1 during the run |
| The method | the growth of the heap of the process while the dictionary is built (`GC.GetTotalMemory(forceFullCollection: true)` before and after `WarmUpTypoDictionary()`), one index and one database per distance in **one run of the process** — the heap is read with a forced collection, so the dictionary of the previous distance is reclaimed before the next one is measured |
| The command | `dotnet test tests/Nordmann.LUI.Performance.Tests --configuration Release --filter "FullyQualifiedName~TypoPerformance.What_every_distance_costs" --logger "console;verbosity=detailed"` |

The memory is the size of the dictionary, not the size of the index: the index
of 685,739 words is in the file, and the file is not in the heap.

### What every reach costs (ADR-0095)

The reach of an index (`TypoReach`: `TenLetters`, `TwelveLetters`, `FifteenLetters`) is the longest beginning its dictionary
holds and the head a correction looks a word up by. Everything above is the default, ten letters. Issue #384 measured the
three steps on the list of `fetch-wordlist.sh` (685,829 words, 380,875 of them longer than ten letters; a Linux container of
four cores, .NET 10, two runs; a third with the setting itself, issue #437, gave the same corrections to the word), with 2,000 inputs that carry an error in the letters 3 to 8 and 3,000 that carry one in the
letters 11 to 15:

| Reach | Errors | Memory | Build | Early error: found | Late error: corrected | Corrected query, late error: p50 / p95 |
|---|---:|---:|---:|---:|---:|---:|
| `TenLetters` | 1 | 130 / 138 / 138 MB | 3.1 / 3.2 / 2.7 s | 1,881 of 2,000 | 0 of 3,000 | 0.3 / 2.0 ms |
| `TwelveLetters` | 1 | 177 / 177 / 185 MB | 3.7 / 3.8 / 3.8 s | 1,952 | 726 | 1.0 / 5.2 ms |
| `FifteenLetters` | 1 | 203 / 203 / 212 MB | 4.3 / 4.4 / 3.9 s | 1,964 | 2,600 | 2.3 / 6.2 ms |
| `TenLetters` | 2 | 232 MB | 6.8 / 7.7 / 6.6 s | 1,881 | 0 | 0.3 / 2.2 ms |
| `TwelveLetters` | 2 | 319 MB | 9.1 / 10.2 / 9.6 s | 1,952 | 726 | 0.9 / 5.5 ms |
| `FifteenLetters` | 2 | 383 / 391 / 383 MB | 11.1 / 13.5 / 11.6 s | 1,964 | 2,600 | 2.7 / 8.8 ms |

| Reach | Error in the letters 11 and 12 (1,194) | Error in the letters 13 to 15 (1,806) |
|---|---:|---:|
| `TenLetters` | 0 | 0 |
| `TwelveLetters` | 726 corrected (61 %) | 0 |
| `FifteenLetters` | 1,190 corrected (99.7 %) | 1,410 corrected (78 %) |

- **The numbers are of one word list.** The cost and the gain grow with the share of long words: a word only has the
  beginnings it has, so a list of short words pays nothing for a longer reach and gains nothing from it.
- **An early error is not slower**, and is found a little more often: a longer head tells more words apart. A late error that
  is corrected costs the time of a corrected query; one that is not costs almost nothing, and finds nothing.
- **The last letter of the reach is its weak spot**, as the tenth letter is at ten (section 1): at twelve, 61 per cent of the
  errors in the letters 11 and 12 are corrected, at fifteen 99.7 per cent.
- **The budget of ADR-0020 is for the default.** On this list `TwelveLetters` with one error stays under its 200 MB (177 to
  185 MB) and `FifteenLetters` does not (203 to 212 MB); with two errors every step is over it. The budget run measures the
  default. The memory of a run differs by up to 9 MB here: the heap of the process before and after the build, in a test host.
- **Another reach is another definition** (ADR-0095): an index that exists is dropped and created again to change it.

## 3. What the application pays for

The dictionary is **not** built by a query — the application asks for it
(ADR-0042),
with `WarmUpTypoDictionary()`, or with `catalog.Initialize()` at the start of the application (ADR-0076).

- **A distance of `None` pays nothing.** There is no dictionary, and the state
  of the dictionary stays `NotBuilt` — the proof is that the source of the
  dictionary is never read, not a measurement of a heap. The guard sits where
  the dictionary is **built**, so every path that reaches a build pays nothing:
  the warm-up, the rebuild (`RebuildTypoDictionary()`) and the sync of a linked
  index.
- **The dictionary only grows** (ADR-0025):
  a word that is written after the build is learned at once, a word that is
  removed stays until the dictionary is built anew.
- **A single write is learned under the lock of the corrected queries** (issue #436). With nothing else running it holds
  the lock for 4 µs at the median and 38 µs at p99.9 for a word of the German word list, and for 14 to 15 µs and 60 to 91 µs for a
  string of random letters, whose every beginning is new; beside three threads of queries the median was 23 to 29 µs. A longer
  hold is rare: a collection of the runtime that falls into the call (not the dictionary's work — it stops the queries whoever
  holds the lock), or the call in which a table of the dictionary doubles, 16 to 47 ms (55 ms on a busy machine). What the dictionary learns stays in
  memory, so many single writes make the collections of the runtime longer: about twice in sum at 1,000 writes of random
  strings a second, the worst case (not measured with words of the list). The collector is the application's; with the server
  collector a pause was about a fifth as long and there were twice as many (one run). `UpsertMany` saves the transactions and
  adds its words under one hold of the lock — 8 to 19 ms for 1,000 words, 48 to 186 ms for 10,000 —, so very many entries are
  best passed a few thousand words at a time; a batch of a `Sync` of an embedded index holds it the same way. The measurement:
  [`benchmarks-history.md`](./benchmarks-history.md#single-writes-beside-corrected-queries-issues-341-436).
- **A linked sync rebuilds it only when it changed something** (ADR-0083): after a `Sync()` that wrote or removed at least one row
  (`LuiLinkedSyncReport.Written`, `Removed`), or after one that follows a sync that ended half way or ended while the dictionary was being built, a built dictionary is built anew from the table; after a sync that changed nothing it is left as it is,
  and a word of a row that `Refresh` removed lingers until the next sync that changes something, `RebuildTypoDictionary()` or a restart. Rows that another catalog or process wrote are not seen by a sync
  that finds them unchanged: a process that only reads calls `RebuildTypoDictionary()` in a quiet phase.
- **The dictionary belongs to the index of the catalog**, not to an instance of
  it: two instances of an index share it, two indexes never correct towards
  each other's words.

## 4. The decisions this document carries

- **The distance is an enumeration** (`None`, `OneError`, `TwoErrors`) and not a
  free number: the possible distances are the ones that were measured, and the
  numbers above are what a caller decides with. A third error would need a
  third measurement.
- **The distance belongs to the index**, not to the query: the dictionary is
  built once, with the distance of the index, and a query can only switch the
  correction on or off (`Query(text).TypoTolerance(…)`). The distance is part of
  the stored definition, so an index that is opened again forgives what it
  forgave before.
- **`None` builds no dictionary.** 194 MB (the corpus) for a correction that is never made
  is not a setting.

- **The reach is an enumeration too** (`TenLetters`, `TwelveLetters`, `FifteenLetters`; ADR-0095), beside the distance and
  part of the stored definition unless it is the default: the steps are the ones that were measured.

The decisions themselves are ADR-0054 and ADR-0095.
