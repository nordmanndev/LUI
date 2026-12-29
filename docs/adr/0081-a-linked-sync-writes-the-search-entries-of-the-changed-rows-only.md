# 0081 — A linked sync writes the search entries of the changed rows only

> **Note (ADR-0091, 2026-12-22, issue #416):** a sync also writes an entry again whose prefix keys are the ones of 0.7.0 or an earlier
> version for a text that begins with U+FFFE or U+FFFF (decision 4), and that change of the normalisation keeps format 3 (decision 3).
> See [ADR-0091](./0091-lui-folds-the-noncharacters-itself.md).

- **Status:** Accepted (owner, 2026-12-06)
- **Date:** 2026-12-06
- **Builds on:** [0015](./0015-the-linked-index-is-loosely-coupled.md) (the content source `Linked`: the text stays in the application's table),
  [0077](./0077-the-state-of-a-linked-index.md) (the sync in batches, the generations, the merge in steps),
  [0080](./0080-a-linked-index-reads-a-table-with-a-text-key-by-its-key.md) (the text keys),
  [0073](./0073-the-index-definition-and-the-typed-handles.md) (§16: the LUI format version),
  [0004](./0004-dependencies.md) (the closed dependency set)
- **Affects:**
  - `src/Nordmann.LUI/Schema/TextHash.cs` (new), `LinkedSource.cs`, `LinkedTextSource.cs` (the column `text_hash`, the statements of a batch, the refresh),
    `Meta.cs` (format 3)
  - `src/Nordmann.LUI/Indexes/LinkedSync.cs` (the order of the statements of a batch, the function on the connection of the sync), `LinkedIndex.cs`
    (the refresh binds the fingerprint), `IndexStore.cs`, `src/Nordmann.LUI/LuiFormatException.cs` (the message of a file of 0.4.0)
  - `src/Nordmann.LUI/LuiCatalog.cs`, `LinkedIndex.cs` (the messages of `Rebuild(name)` and `Check()` for a linked index: `DropIndex`,
    `Create` and `Sync()` build a damaged search index anew), `README.md` (the dependencies)
  - `Directory.Packages.props`, `src/Nordmann.LUI/Nordmann.LUI.csproj`, `.github/dependabot.yml` (`System.IO.Hashing`)
  - `tests/Nordmann.LUI.Integration.Tests/Linked/LinkedUnchangedRowsTests.cs` (new), `tests/Nordmann.LUI.Integration.Tests/Catalog/FormatVersionTests.cs`,
    `SchemaCounterTests.cs`, `tests/Nordmann.LUI.Architecture.Tests/Build/RepositoryLayoutTests.cs`, `LtsLineTests.cs`
  - `tests/Nordmann.LUI.Integration.Tests/Maintenance/MaintenanceByNameTests.cs`, `docs/adr/0076-maintenance-works-by-name.md`
  - `tools/mutation-check.sh`, `docs/api.md`, `docs/testing.md`, `docs/benchmarks.md`, `CHANGELOG.md`, `docs/adr/README.md`
- **Issues:** [#298](https://github.com/nordmanndev/LUI/issues/298) (the second part: the sync), [#316](https://github.com/nordmanndev/LUI/issues/316) (the names)

## Context

The sync in batches of ADR-0077 writes every row of the application's table again: a batch deletes the search entries of its rows
and inserts them anew, whatever changed. At a million rows the second and the third sync took 32–34 s after #315, against 16–19 s
for the one transaction of 0.3.0 (#298, the A/B of the first part). The time goes into the search index: deleting a million search
entries of a contentless FTS5 table and inserting them again, and the removal at the end.

An embedded index does not have the problem: its content table holds the text, and its sync compares each entry with the stored text,
weight, priority and payload and writes only what differs (`EmbeddedSource`, `EmbeddedSync`). A linked index holds no text — its
search index is contentless, and the text stays in the application's table (ADR-0015) — so it has nothing to compare with.

The owner decided on 2026-12-06: a fingerprint of the text in LUI's table of a linked index, XxHash3 from Microsoft's
`System.IO.Hashing`; the linked index only; a new LUI format **without a migration** — a file of 0.4.0 is refused, and its indexes are
created again.

## Decision

1. **LUI's table of a linked index keeps the fingerprint of the text** its search entry was written from:
   `text_hash INTEGER NOT NULL`, for whole-number and text keys. The name says what it holds; the other columns keep their names until
   #316. An entry is written only from a row with a text, so the column has no `NULL`.
2. **The fingerprint is XxHash3, 64 bits, over the bytes of the text as the file stores them** (`CAST(text AS BLOB)`). The bytes, not
   the text as .NET reads it: the reader replaces bytes that are no valid UTF-8 with U+FFFD, and two texts that differ only there would
   have one fingerprint. XxHash3 is a non-cryptographic hash for exactly this — telling whether bytes changed — and fast on short
   texts; it is no defence against a text made to collide, and needs none: the application writes its own table.
3. **The fingerprint is of the text, not of the search form.** The search form, the prefix keys and the search entry are functions of
   the text and of the definition, and the definition of an index does not change while it lives (ADR-0073). A version of LUI that
   changed the normalisation would change what the stored columns of an embedded index hold as well — a new format either way.
4. **A batch writes the changed rows only.** After the drops of ADR-0077 (the entries a refresh wrote beside the sync whose row is
   unreachable now), in one transaction:
   - *changed:* the indexable rows of the range that have no entry, or whose packed rowid (weight, priority, ADR-0006) or fingerprint
     differs from their entry, go into a temporary table of the connection with their fingerprint — `temp.lui_changed_rows(doc_id, text_hash)`,
     `temp.lui_changed_keys(key, text_hash)` for text keys. The table is emptied first; it lives with the connection;
   - *drop replaced:* the search entries of the changed rows that have an entry leave the search index;
   - *entries:* the entries of the changed rows are written, with the generation of the sync and the fingerprint;
   - *keep:* every other entry of the range whose row is indexable takes the generation of the sync — the batch reached it, and the
     removal at the end leaves it; its search entry is not touched;
   - *search:* the search entries of the changed rows are inserted, in the order of the rowid;
   - *forget pending:* as before — every key of the range whose entry carries the generation, kept or written, leaves the outbox;
   - *clear:* the temporary table is emptied, so it holds no rows between two batches.
   The prefix keys are not compared: they follow from the text.
5. **The sync compares in SQL; a refresh computes in .NET.** The sync registers the function `lui_text_hash` on its own connection
   (`TextHash.Register`) — not on every connection of the catalog: a write of an embedded index does not pay for it, and the bound of
   `WriteAllocationTests` stays as it is. A refresh — `Refresh`, `ApplyPending`, and a refresh in the application's transaction on the
   application's connection, where LUI registers nothing — reads the bytes of the text in the statement that reads the row, computes the
   fingerprint (`TextHash.Compute`) and binds it. Both take the same bytes, so a row a refresh wrote is unchanged for the next sync.
   Nothing the file stores calls the function — no generated column, no trigger, no check —, so any SQLite still reads and writes the
   file, and the triggers of `CreateTriggers()` stay plain SQL.
6. **The LUI format is 3.** A file of format 2 (0.4.0) is refused when the catalog is opened — `Open`, `OpenReadOnly` and `OpenOrCreate`
   — with a `LuiFormatException`: "The file 'app.db' was written by LUI 0.4.0 (format 2); this version reads format 3. Recreate the
   indexes." There is no migration (owner, 2026-12-06): a column added to the file of 0.4.0 would let 0.4.0 write it on — 0.4.0 does not
   know the fingerprint, would write a new text with the old one, and a text that changes back later would be taken for unchanged by
   0.5.0, with the wrong search entry for good. A new format keeps the two versions apart.
7. **The embedded index does not change.** It compares the stored text itself, exactly and without a fingerprint.
8. **A new dependency: `System.IO.Hashing` 10.0.15** (MIT, Microsoft, the line of .NET 10). It has no dependency of its own on
   `net10.0`. It is pinned beside `Microsoft.Data.Sqlite` and moves with the runtime family (`LtsLineTests`), and Dependabot proposes no
   new major of it. This record is the decision ADR-0004 asks for.

## Consequences

- **Measured at a million rows** (the probe of #298, same session, v0.3.0, `dev` after #315 and this change, two runs each):

  | Sync | v0.3.0 | `dev` | this change |
  |---|---|---|---|
  | first, into an empty index | 17.7 / 17.6 s | 19.0 / 19.6 s | 17.4 / 18.4 s |
  | second, nothing changed | 17.6 / 17.4 s | 30.9 / 31.3 s | 5.6 / 5.5 s |
  | third, 100,000 rows deleted | 15.2 / 15.5 s | 30.4 / 30.3 s | 7.8 / 7.9 s |
  | fourth, the text of 128,572 rows changed | 15.5 / 15.4 s | 27.4 / 28.7 s | 10.8 / 10.6 s |

  Against the medians of v0.3.0: +1.4 % / −68.3 % / −48.9 % / −30.7 %. The longest lock of the second sync went from 0.49–0.52 s to
  0.08 s; that of the others stays at 0.33–0.47 s. A query is not touched by this change.
- **The risk of a collision is 2⁻⁶⁴ per changed row.** A text that changed to one with the same fingerprint, at the same weight and
  priority, keeps its old search entry until its text changes again: a query would find it by the old text and show the new one (the
  text of a hit is always read from the row). `Check()` does not see it, as it does not see a changed text behind the first two letters
  today (`DifferentSql`). Accepted.
- **The table of a linked index is 8 bytes per row larger.**
- **A file of 0.4.0 cannot be opened by 0.5.0, and the other way round.** The application drops the `lui_*` tables, `lui_meta` and the
  `lui_*` triggers on its own tables once and creates its indexes again, as for a file of 0.3.0 (ADR-0073 §16); its own tables are not touched.
- **A sync trusts LUI's table.** A search entry that is missing although its entry is there — the file was changed by hand — is not
  repaired by a sync any more, only when its row changes; `Rebuild` is for an embedded index only. Every writer of LUI writes an entry
  and its search entry in one transaction. The way to build a damaged search index anew is `DropIndex`, `Create` and `Sync()`; the
  message of `Rebuild(name)` for a linked index and that of `Check()` for a search index that FTS5's integrity check refuses say so.

## Alternatives

- **Compare the text itself** — store it in LUI's table. Exact, and the text twice: the reason a linked index exists is that it does
  not store the text (ADR-0015). Rejected.
- **A fingerprint of the search form.** Robust against a change of the normalisation, but the search form has to be computed for every
  row of every sync — the most expensive part of writing a row. Rejected for §3.
- **A hash of our own** (FNV-1a, as the prototype had it). No dependency, but slower and weaker than XxHash3 over the same bytes. The
  owner chose the library.
- **The function on every connection of the catalog.** Simpler, but every write of every index paid for its registration (the bound of
  `WriteAllocationTests` failed), and a refresh on the application's connection would still find none. Rejected for §5.
- **Format 3 with a migration of 0.4.0 files**, or **format 2 with the column added on the first sync.** Both keep 0.4.0 able to write a
  file that 0.5.0 trusts (§6). The owner chose the new format without a migration.
