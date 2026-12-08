# 0084 — The tables, columns, indexes and triggers of LUI say what they are

- **Status:** Accepted (owner, 2026-12-08: names "wie vorgeschlagen", the triggers renamed too)
- **Date:** 2026-12-08
- **Builds on:** [0082](./0082-the-schema-of-0-5-0-drops-what-no-statement-reads.md) (the schema of 0.5.0 changes once, format 3, 0.4.0 files are refused anyway)
- **Affects:** `src/Nordmann.LUI/Schema/EmbeddedSource.cs`, `src/Nordmann.LUI/Schema/LinkedSource.cs`, `src/Nordmann.LUI/Schema/LinkedTextSource.cs`,
  `src/Nordmann.LUI/Schema/SingleWordRules.cs`, `src/Nordmann.LUI/Schema/MultiWordRules.cs`, `src/Nordmann.LUI/Schema/Identifier.cs`,
  `src/Nordmann.LUI/Indexes/IndexStore.cs`, `src/Nordmann.LUI/LuiCatalog.cs`, `tests/TestData/golden/embedded-schema.txt`, `CHANGELOG.md`, `docs/api.md`, `README.md`, `docs/tutorial/02-your-own-data.md`, `tools/mutation-check.sh`
- **Issues:** [#316](https://github.com/nordmanndev/LUI/issues/316)

## Context

The objects LUI creates in the file carried short names (`s_norm`, `s_p1`, `gen`, `_ai`) and, worse, the table of an index was `lui_<name>` for two
different things: the content table of an embedded index and the entry table of a linked one. Anyone who opens the file with a SQLite tool has to know
the code to read it. 0.5.0 changes the schema anyway (ADR-0082) and refuses every file of 0.4.0, so a rename costs no migration of its own.

## Decision

| Before | After |
|---|---|
| `s_norm`, `s_compact` | `search_text`, `search_text_compact` |
| `s_p1`, `s_p2` | `prefix_1`, `prefix_2` |
| `s_rowid`, `s_rank`, `gen` | `fts_rowid`, `sort_rank`, `sync_generation` |
| embedded `lui_<name>` | `lui_<name>_content` |
| linked `lui_<name>` | `lui_<name>_entries` |
| `…_p1`, `…_p2`, `…_gen` (indexes) | `…_prefix_1`, `…_prefix_2`, `…_sync_generation` |
| `…_ai`, `…_au`, `…_ad` (triggers) | `…_after_insert`, `…_after_update`, `…_after_delete` |

`text_hash`, `lui_<name>_fts`, `lui_<name>_pending` and `lui_meta` keep their names. The format stays 3 (`Meta.SchemaVersion`).

The triggers of a linked index sit on the application's table and live in the application's migrations (`TriggerScript()`). LUI does not look for the
triggers of 0.4.0 (`_ai`, `_au`, `_ad`): the migration note of the changelog already has the application drop them with the rest of 0.4.0 (a file of 0.4.0
is refused), and emit the script of 0.5.0 again.

Every object name now ends in what it is (`_content`, `_entries`, `_fts`, `_pending`, `_prefix_n`, `_sync_generation`, `_after_…`). The triggers are
the one place where two indexes could still meet — embedded `x` has `lui_x_content_after_insert`, a linked `x_content` would have the same name, and the
trigger statements match by name — so `Identifier.ValidateIndexName` reserves the endings `_content` and `_entries` besides the old ones (review of
#364). The embedded and the linked trigger names of one index differ now, which makes the refusal of `DropIndex` for "triggers named like its own on another table" (ADR-0076) unnecessary; it is removed with its test
premise (the test now shows that the embedded drop leaves the triggers of a linked index alone).

## Consequences

- Same statements, same query plans: the plan records (#330) were recorded again and compared, line by line, with the old ones; only the names
  differ (and the one `SCAN sqlite_master` of the removed refusal is gone).
- The golden schema `tests/TestData/golden/embedded-schema.txt` is the new one.
- A drop that follows a wrong `source` column of a damaged `lui_meta` row (ADR-0076) removes the objects of the kind the row names. Before, both
  kinds called their main table `lui_<name>`, so the drop of one kind also took the main table of the other; now the lists are disjoint apart from
  `lui_<name>_fts`. A row that lies about its source leaves the objects of the other kind behind, and a new `Create` of the name then fails on the
  existing table. Accepted: the row is damaged by hand, `DropIndex` never claimed to repair that, and the way out is to drop the leftovers by hand.
- ADRs written before this one keep the names they were written with.
