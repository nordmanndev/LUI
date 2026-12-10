# 0078 — A connection string is refused as a path

- **Status:** Accepted (owner, 2026-12-05)
- **Date:** 2026-12-05
- **Builds on:** [0066](./0066-the-catalogue-owns-the-connection.md) (the catalogue takes a path, not a connection string),
  [0068](./0068-three-ways-to-open-a-catalogue.md) (§1: the paths that are refused — this record adds one),
  [0071](./0071-the-freeze-comes-with-1-0-0.md) (a change of behaviour before 1.0.0 needs a reason, a migration note and a record)
- **Affects:**
  - `src/Nordmann.LUI/LuiCatalog.cs` — `ValidatePath`, `ConnectionStringKeyword`, the words of the documentation of the three ways to open
  - `tests/Nordmann.LUI.Integration.Tests/Catalog/PathTests.cs`
  - `tools/mutation-check.sh`
  - `.agents/adr/0068-three-ways-to-open-a-catalogue.md` — §1 names this record
  - `docs/api.md`, `docs/testing.md`, `CHANGELOG.md`, `.agents/adr/README.md`
- **Issues:** [#233](https://github.com/nordmanndev/LUI/issues/233)

## Context

Until 0.2.0 the catalogue took a connection string; since 0.3.0 it takes a file path (ADR-0066). Both are a `string`, so the
compiler does not see the difference. A caller that changes the method and keeps the string writes
`LuiCatalog.OpenOrCreate("Data Source=app.db")` — and the call succeeds: LUI creates a file that is literally called
`Data Source=app.db`, with its `-wal` and `-shm`. The file of the application is never opened, the search runs on an empty
catalog, and nothing fails. The migration note of 0.3.0 names the trap; the call itself does not.

The owner decided on 2026-12-05: the call throws.

## Decision

1. **A connection string is no path.** `Open`, `OpenOrCreate` and `OpenReadOnly` throw an `ArgumentException` for the parameter
   `path` when the text is a connection string of the provider. The check is part of the validation of the path and runs
   before anything is touched: no file is created.
2. **What a connection string is:** the text is split at the semicolon, and one of its parts has, before its first equals sign,
   one of the three names the provider knows for the file — `Data Source`, `DataSource`, `Filename` — in any case and with
   spaces around it. Only these three: they are what a string of the old API always had, and a text without them names no
   file, so it cannot be the mistake this record is about. An equals sign alone makes no connection string.
3. **The message does not repeat the text.** A connection string can carry a password, and the exception of a failed start
   lands in the log of the host. The message names the keyword that was found, in the provider's spelling, and says to pass
   the value of it — nothing of the input.

## Alternatives

- **Read the string and take its file.** Convenient, and it blurs the rule of ADR-0066: the other keywords of the string
  (`Mode`, `Cache`, `Password`) would be ignored silently or would have to be supported. Rejected.
- **Refuse every keyword of the provider** (`Mode=…`, `Cache=…`, `Pooling=…`). A text with only such parts names no file and was
  never a valid argument of the old API; refusing more keywords only widens the price of §Consequences. Rejected.
- **Leave it to the migration note.** The mistake is silent and expensive to find. Rejected by the owner.

## Consequences

- A migration that kept the connection string fails at start, with a message that says what to pass.
- **The price:** a path of which a part is exactly one of the three keywords before its first equals sign is refused — a
  relative path that starts with a directory called `Filename=x` (`Filename=x/app.db`), or a file called
  `notes;Data Source=1.db`. A name that only starts with the letters of a keyword is a path (`Filenames=x.db`). Such names
  are not expected; an application that has one passes the path with a prefix, so that the part is no bare keyword
  (`./Filename=x/app.db`), or renames the file.
- A text like `Mode=ReadWriteCreate` is still taken as a file name: it names no file of an application and is not the mistake
  of the migration.
- A file named `Data Source=app.db` that an earlier version created stays where it is: it is an empty catalog of its own and
  can be deleted (the migration note of the CHANGELOG).
