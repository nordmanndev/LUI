# 0082 — The schema of 0.5.0 drops what no statement reads: the unique index on `s_rowid`, the FTS5 `_docsize` table, the stored text columns

- **Status:** Accepted (owner, 2026-12-07: "dann ziehen wir das noch durch" — the plan of #329)
- **Date:** 2026-12-07
- **Builds on:** [0006](./0006-the-single-word-index.md) (the packed rowid; the join runs over `doc_id`),
  [0011](./0011-the-multi-word-index.md) (the multi-word index), [0015](./0015-the-linked-index-is-loosely-coupled.md) (the layout of a linked index),
  [0016](./0016-sync-check-rebuild.md) (sync, check, rebuild), [0073](./0073-the-index-definition-and-the-typed-handles.md) and
  [0081](./0081-a-linked-sync-writes-the-search-entries-of-the-changed-rows-only.md) (the file format: 3 since 0.5.0)
- **Affects:** `src/Nordmann.LUI/Schema/EmbeddedSource.cs`, `LinkedSource.cs` (this record: #331), the FTS5 table and the generated columns of an
  embedded index (#332, #333), `src/Nordmann.LUI/Schema/Identifier.cs` (decided, not changed), the tests of the schema, `docs/testing.md`, `CHANGELOG.md`
- **Issues:** [#329](https://github.com/nordmanndev/LUI/issues/329) (the analysis), [#331](https://github.com/nordmanndev/LUI/issues/331),
  [#332](https://github.com/nordmanndev/LUI/issues/332), [#333](https://github.com/nordmanndev/LUI/issues/333)

## Context

The performance analysis of 2026-12-07 (#329) read the file of an index object by object and found three things the file keeps
that no statement of LUI reads. 0.5.0 is not released and its format (3, ADR-0081) is new anyway, so they go now and not after a
release that would need a migration. The plan record of #330 shows what every statement does: it is the proof that no plan changes.

Measured on 2026-12-07 on `dev` at `40004e9` (cloud container, 4 cores, .NET 10, `Microsoft.Data.Sqlite` 10.0.15, 200,000 entries of the
corpora of the repository; the ratios hold, the absolute numbers do not):

| | Today | With the three changes | Difference |
|---|---:|---:|---:|
| file, embedded single-word | 45.8 MB | 35.9 MB | −21.5 % |
| WAL pages per weight change | 12.1 | 9.3 | −23 % |
| WAL pages per insert | 13.8 | 10.5 | −24 % |
| WAL pages per delete | 12.2 | 9.7 | −20 % |

The three rows of WAL pages are the estimate of #329, taken on a prototype of all three changes. Measured per pull request, #333 leaves the WAL frames per
write unchanged (decision 3), so the saving in a write is the share of #331 and #332; after all three a weight change measured 11.1 frames, not 9.3. The file row
agrees with the three shares (8.1 + 6.8 + 7 %). The A/B run of decision 5 (below) replaces these numbers.

The A/B run of 2026-12-07 (baseline `40004e9`, head `ac64662`, same session, alternating, two runs each; the tables are in
[`docs/benchmarks-history.md`](../../docs/benchmarks-history.md#the-ab-run-of-the-050-schema-package-issue-333)): all 16 query cases stay within their tolerance (between −9.8 % and
+4.4 %), the allocation per query is unchanged; the single writes get faster — `UpdateWeight` −24.5 %, `UpsertAnotherText` −10.3 %; `UpsertTheSame` −4.7 %, within the spread of its runs;
the linked sync of a million rows is unchanged within its spread. No query case misses its tolerance; no limit is lowered.

## Decision

1. **No unique index on `s_rowid`** (#331, this pull request). An embedded index does not create `lui_<name>_rowid`; a linked index with
   whole-number keys declares `s_rowid INTEGER NOT NULL` without `UNIQUE`. Since ADR-0006 the join from the search index to the content
   runs over `doc_id = rowid & 4294967295`, the primary key. The uniqueness is given without the index, because `doc_id` is a part of
   `s_rowid`. The index was 3.7 MB of 46 MB (8.1 %) of an embedded index and about 10 % of the part of LUI in a linked one, and moved
   with every weight change. A linked index with text keys never had one (ADR-0080).
   - *How it was checked that nothing relies on the uniqueness:* no statement of the plan record has a conflict target on `s_rowid`,
     no `INSERT OR REPLACE` writes it (`grep` of `s_rowid` in `src/`, and the record of #330 before and after). The record changes in
     two places only — the DDL, and the plan of `Count()` of an embedded index, which read the index on `s_rowid` as a covering index and
     reads the unique index on `key` now (measured at 200,000 rows: 0.49 ms against 0.71 ms, the key index is smaller for short keys; with long text keys it is wider and `Count()` reads more pages).
   - *The risk:* a reader from outside that selects columns straight from `lui_<name>_fts` makes FTS5 look the row up by `s_rowid`; that
     is a scan now. LUI does it nowhere, and the tables `lui_*` are not to be touched by hand (AGENTS.md).
   - *The reserved suffix `_rowid`* of `Identifier.cs` **stays reserved.** Freeing it would allow an index name that a later layout
     (#316 renames the objects) may need again, and gains nobody anything.
2. **The FTS5 table of an embedded index is created with `columnsize = 0`** (#332): no `_docsize` table, 3.1 MB
   (6.8 %) of the file at 200,000 entries of the corpora (2.0 MB, 14 %, of a file of random words of the same count). The record of #330 changes in
   the DDL of the FTS5 table only; `Rebuild`, `Optimize`, `Check`, a drop and a search work, and a test shows it for both kinds. Only `bm25` needs it, and LUI ranks by the packed rowid and its own similarity. A linked index
   is unchanged: SQLite refuses `contentless_delete=1` together with `columnsize=0`. A later feature that wants `bm25` needs a new format.
3. **The text columns are `VIRTUAL`: `s_norm` of a single-word index and `s_compact` of a multi-word index** (#333): the text is stored once;
   the column the search index reads is computed when it is read — by the triggers, by FTS5 `rebuild` and by the integrity check. (`s_norm` of a
   multi-word index was `VIRTUAL` since ADR-0011.) `s_p1`, `s_p2` and `s_rowid` stay `STORED`: indexes and the prefix path read them.
   - *Measured* on 2026-12-07 on `dev` at `9d6815b` (the build before this change) against this change, `Microsoft.Data.Sqlite` 10.0.15, 200,000 titles
     of the corpora (`words.txt` single-word, `wiki-titles` multi-word), best of three:

     | | single-word, before | after | multi-word, before | after |
     |---|---:|---:|---:|---:|
     | file | 45.63 MB | 42.42 MB (−7.0 %) | 50.14 MB | 46.54 MB (−7.2 %) |
     | `UpsertMany` of the 200,000 entries | 10.0 s | 9.4 s | 13.8 s | 13.6 s |
     | `Check()` | 0.32 s | 0.60 s | 0.38 s | **2.54 s** |
     | `Rebuild()` | 3.62 s | 3.70 s | 4.19 s | **6.82 s** |

   - *The price:* the integrity check of FTS5 and the rebuild compute the column per row. A single-word index pays 0.3 s on a check. A multi-word
     index computes `s_compact` over `s_norm`, two chains of `replace`: the check takes 6.7 times as long, the rebuild 1.6 times. Both are
     maintenance, run rarely; no budget covers them (`budgets.json` holds none for `Check` or `Rebuild`), and the load and the queries do not
     change. The decision stands because the file is 7 % smaller in both kinds; the owner is told the
     multi-word price (#333).
   - *By object* (`dbstat`, same files): the content table `lui_<name>` shrinks from 13.32 to 10.11 MB (−24 %, single-word) and from 14.46 to 10.85 MB
     (−25 %, multi-word); the FTS5 data (15.07 / 18.13 MB), `_p1`, `_p2` and the key index do not change.
   - *WAL frames per single write* (50 writes after a checkpoint, 200,000 entries): unchanged — weight change 11.1 (single) and 11.6 (multi), insert 10.4 and 10.4,
     delete 9.9 and 10.9. The stored copy sat in the page of its row, which a write rewrites in any case; the saving is in the file, not in a write.
4. **The file format stays 3.** 0.5.0 is not released; a file of 0.4.0 is refused as before (ADR-0081).
   Both layouts are valid format 3: a file of a `dev` build before this change keeps its `STORED` columns, and works (nothing compares the table DDL).
5. **Which pull request carries which part:** #331 the first and the ADR, #332 (this record's second decision) the second, #333 the third; one A/B run over the three
   together against `dev` at `40004e9`, after #333, by the A/B rule. Its numbers go into this record and into `docs/benchmarks.md`.
   No limit is lowered.

## Consequences

- Older records that quote the layout keep their text; ADR-0006, ADR-0010 and ADR-0015 carry a note that points here.
- The plan record of #330 shows each change as a difference of the files.
