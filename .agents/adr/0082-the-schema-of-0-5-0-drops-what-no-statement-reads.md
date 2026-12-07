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
3. **`s_norm` of a single-word index and `s_compact` of a multi-word index are `VIRTUAL`** (#333, a later pull request): the text is stored
   once, the content table is 24 % smaller. `s_p1`, `s_p2` and `s_rowid` stay `STORED` (indexes and the prefix path read them). The price:
   the FTS5 integrity check computes the column per row, 0.43 s today against 0.69 s with the column virtual, at 200,000 entries; it is measured again by that pull request.
4. **The file format stays 3.** 0.5.0 is not released; a file of 0.4.0 is refused as before (ADR-0081).
5. **Which pull request carries which part:** #331 the first and the ADR, #332 (this record's second decision) the second, #333 the third; one A/B run over the three
   together against `dev` at `40004e9`, after #333, by the A/B rule. Its numbers go into this record and into `docs/benchmarks.md`.
   No limit is lowered.

## Consequences

- Older records that quote the layout keep their text; ADR-0006, ADR-0010 and ADR-0015 carry a note that points here.
- The plan record of #330 shows each change as a difference of the files.
