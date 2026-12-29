# 0080 — A linked index reads a table with a text key by its key

- **Status:** Accepted (owner, 2026-12-06)
- **Date:** 2026-12-06
- **Builds on:** [0015](./0015-the-linked-index-is-loosely-coupled.md) (the content source `Linked`: the text stays in the application's table),
  [0006](./0006-the-single-word-index.md) (the packed rowid: priority, weight and document id in one number),
  [0073](./0073-the-index-definition-and-the-typed-handles.md) (the key type is part of the definition),
  [0077](./0077-the-state-of-a-linked-index.md) (the sync in batches, the generations, the lease)
- **Affects:**
  - `src/Nordmann.LUI/Schema/LinkedTextSource.cs` (new), `LinkedSource.cs` (the statements a key kind can replace, `LinkedSource.For`),
    `LinkedKey.cs`, `KeyTypes.cs`
  - `src/Nordmann.LUI/Indexes/LinkedTable.cs` (`VerifyTextKey`), `LinkedSync.cs` (the upper end of the keys, the rows without a key),
    `LinkedIndex.cs` (the batch that leaves the outbox), `IndexStore.cs` (the order of `Create`, §10), `IndexRuntimes.cs` and `src/Nordmann.LUI/LuiCatalog.cs` (`LinkedSource.For`)
  - `src/Nordmann.LUI/KeyConversion.cs`, the handles and the definitions of a linked index (documentation)
  - `tests/Nordmann.LUI.Integration.Tests/Linked/LinkedTextKeyTests.cs`, `tests/Nordmann.LUI.Integration.Tests/Linked/LinkedTextKeyBesideSyncTests.cs`,
    `tests/Nordmann.LUI.Integration.Tests/Catalog/KeyTypeTests.cs`, `tests/Nordmann.LUI.Integration.Tests/Linked/LinkedDefinitionTests.cs`
  - `tests/Nordmann.LUI.Performance.Tests/LinkedTextKeyPerformance.cs` (the measurement of step 4)
  - `tools/mutation-check.sh`, `docs/api.md`, `docs/testing.md`, `docs/benchmarks.md`, `docs/domain/lui.md`, `docs/tutorial/01-first-index.md`, `docs/tutorial/02-your-own-data.md`, `CHANGELOG.md`, `docs/adr/README.md`
- **Issues:** [#267](https://github.com/nordmanndev/LUI/issues/267) (step 2 of 4), [#307](https://github.com/nordmanndev/LUI/issues/307)

## Context

A linked index takes the key of the application's table as its document id: the `INTEGER PRIMARY KEY`, 0 … 2³²−1. A table whose
primary key is a text — a ULID, a UUID written as text — cannot be linked at all; until now `LuiLinkedIndexDefinition<string>` was
refused with a pointer to #267. Such tables are common, and the only way out was an embedded index, which stores the text twice.

The hidden rowid of such a table is no way in: `VACUUM` may renumber it, and a `WITHOUT ROWID` table has none.

The owner decided on 2026-12-06 (recorded in #267): `long` and `int` keep their path unchanged; this issue brings `string` keys only;
there is no limit on the length of a key; the cost of the text path is measured and documented first, a budget comes later;
compatibility with 0.4.0 is welcome but not required; the lookup of the mapping is a join inside the one candidate statement.

## Decision

1. **`LuiLinkedIndexDefinition<string>` links a table by its text key.** `LinkedSource.For` picks the source by the key type of the
   definition: `LinkedSource` for `long` and `int` — its statements are textually what they were —, `LinkedTextSource` for
   `string`. Everything above the source (the sync in batches, the lease, the generations, the outbox, the triggers, the check,
   the query path) is the same code for both.
2. **LUI's table maps the key to a document id**, as the table of an embedded index does:
   `lui_<name>(doc_id INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE, s_rank, s_rowid GENERATED ALWAYS AS (s_rank | doc_id) STORED, s_p1, s_p2, gen)`.
   `doc_id` is given by SQLite when an entry is first written. The rank (priority and weight, ADR-0006 without the document id) is
   stored; the packed rowid is generated from both, so it cannot disagree with them. The outbox holds keys:
   `lui_<name>_pending(key TEXT PRIMARY KEY) WITHOUT ROWID`.
3. **An entry keeps its document id as long as it lives.** A sync and a refresh write an entry with
   `INSERT … ON CONFLICT(key) DO UPDATE`; they remove it only when its row is gone or not indexable any more. A row that changes
   a thousand times uses one id — as long as it stays indexed: a row that loses its text and gets one again, or whose key changes,
   is a new entry.
4. **The table is read by its primary key, never by its rowid.** Every statement of the text source is the statement of the
   integer source with the join `table.key = lui_<name>.key`. The candidates of a query are one statement:
   `fts → lui_<name> (by doc_id, the primary key) → table (by its primary key)`. Tables with and without a rowid work the same.
5. **What the table must be** (`LinkedTable.Verify`, at `Create` and wherever a linked index checks its table): the key is the only column of the primary key,
   its declared type has text affinity (`TEXT`, `VARCHAR(…)`, `CHAR(…)`, `CLOB`), and the collation of the primary key is `BINARY`. Anything else is a
   `LuiLinkedTableException` that says which. `BINARY` because LUI's own column compares that way: with `NOCASE` the table would
   hold `a` and refuse `A`, while the ranges of a sync and the mapping would tell them apart. A table can give the column one collation and its primary
   key another (`id TEXT COLLATE NOCASE, PRIMARY KEY (id COLLATE BINARY)`); a comparison takes the column's, so every statement of
   the text source — the triggers included — compares the key with `COLLATE BINARY` — the index of the primary key is still used (review of pull request 309).
6. **What a key is: a text that is not empty.** A table with a rowid allows `NULL`, the empty text and a blob in a
   `TEXT PRIMARY KEY`. Such a row is left out — by `Sync`, `Refresh`, `ApplyPending` and the triggers —, never refused, and counted
   in `KeyOutOfRange` of the sync report (seeks in the index of the primary key; the key of a table without a rowid cannot be `NULL`, and SQLite skips that part — 0.3–1.8 ms at a million rows) when it has a
   text; a row without a key and without a text is in no count — it is no row of the index for two reasons. A key passed to
   `Refresh` that is empty is an `ArgumentOutOfRangeException`, as a number outside the range is.
   A key is also **valid Unicode**: the driver replaces what is not — a lone surrogate of a .NET string, bytes of a stored text
   that are no UTF-8 — with U+FFFD. A row with such a key is indexed by `Sync` and comes back with the replaced key; `Refresh` and
   `ApplyPending` cannot address it. Its note leaves the outbox all the same: `ApplyPending` takes a batch out as it is stored.
7. **The batches of a sync are ranges of text**: from the empty text (exclusive) to the last key of the batch, and the last batch
   ends at a blob — SQLite orders every blob after every text. Every batch statement takes texts only (`typeof(key) = 'text'`).
8. **The ranking is the ranking of an integer index.** The packed rowid has the same layout; among rows of the same priority and
   weight the order is the order of the document ids — for an integer index the order of the keys, for a text index the order in
   which the entries were first written (a first sync writes them in key order).
9. **A `Guid` key of a linked index stays refused**, with a message that names the way: `LuiLinkedIndexDefinition<string>` and
   the key in the form the table holds. LUI cannot know that form (case, hyphens, a blob); #307 is the place for it.

10. **`Create` compares the stored definition first** (note of 2026-12-06, step 3 of #267): an index that exists under the name with
    another definition is a `LuiDefinitionMismatchException` naming the fields — `keyType` when only the key type changed — before
    the table is checked. The table of the new definition says nothing about the index that is stored.

## Consequences

- **The ids of a text index are finite: 2³².** SQLite gives the next id after the highest one in use; the id of a removed entry
  comes back only when it was the highest. An index whose table sees a very large number of *new* keys over its life (not
  updates — they use no id) reaches the end, and the next entry fails the `CHECK` of `doc_id`. Only `DropIndex` and `Create` start again — a `Sync` keeps every entry that survives, and its id. At a million new keys a day this is eleven years; it is documented and not guarded.
- **A candidate costs two seeks instead of one** (the mapping, then the row by a text key; three in a table with a rowid, whose
  text key has an index of its own before the row), and the mapping stores every key once more. Measured in step 4 of #267
  against the integer path on the same rows, written in an order unrelated to the weights
  ([benchmarks](../../docs/benchmarks-history.md#text-keys-of-a-linked-index)), the medians at a million rows: a query costs 2.1–2.9
  times as much on the prefix path and 1.7–2.2 times on the FTS path; a UUID at most 7 % more than a ULID, because the
  candidates come in the order of the rank and not of the keys; a table without a rowid 19–25 % less than one with a rowid. The
  sync costs the same as with a number (one run each); the index is 25 % (ULID) to 35 % (UUID) larger; a refresh costs 14–34 %
  more at a million rows and no more at 200,000. The text path has no budget of its own yet; the budgets of the integer path are untouched because its statements are.
- **0.4.0 does not understand a linked index with text keys.** Its definition refuses the key type `string` on a linked source, and what it does with a stored
  one is not tested. No stored integer index changes: there is no migration and no new format version. The owner decided that
  compatibility in this direction is not required.
- **A key that changes is a new row.** `UPDATE … SET id = …` is a delete and an insert for the index; the triggers note both keys.

## Alternatives

- **The hidden rowid of the table as the document id.** One seek, no mapping — and wrong after the first `VACUUM`, and impossible
  for a `WITHOUT ROWID` table. Rejected.
- **A hash of the key as the document id.** No mapping table, but 32 bits collide at tens of thousands of keys. Rejected.
- **Remove and insert on every write** (the simplest statements). Every refresh would take a new id; an index under steady
  updates would run out of ids. Rejected for §3.
- **Two statements for the candidates** (ids first, then the rows). The owner asked for one statement; the join is two primary
  key seeks per candidate and keeps the `LIMIT` in SQLite.
- **`Guid` now, as canonical text.** Would silently find nothing when the table stores another form. Moved to #307.
- **Accept any collation.** The ranges and the mapping compare `BINARY`; a second collation would need every statement to carry
  it. Not needed for the keys this is for (ULID, UUID).
