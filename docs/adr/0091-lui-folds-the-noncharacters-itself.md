# 0091 — LUI folds the noncharacters U+FFFE and U+FFFF itself

- **Status:** Accepted (owner, 2026-12-22)
- **Date:** 2026-12-22
- **Builds on:** [0005](./0005-measured-normalisation.md) (the rule exists twice, and the table is measured),
  [0007](./0007-the-catalog-checks-the-sqlite-it-runs-on.md) (the probe of the loaded SQLite and the fingerprint of the table)
- **Amends:** 0005, decision 1, and 0007, check 2, for these two characters
- **Affects:**
  - `src/Nordmann.LUI/Normalization/SqlNormalizer.cs`, `TokenizerFold.cs`, `FoldProbe.cs`, `tokenizer-fold.txt` (its comment)
  - `tools/FoldTableGenerator/Program.cs`, `tools/mutation-check.sh` (three mutations)
  - `tests/Nordmann.LUI.Integration.Tests/Normalization/` (`NoncharacterTests.cs`, new; `NormalizationParityTests.cs`),
    `tests/Nordmann.LUI.Integration.Tests/Statements/Recorded/`, `tests/TestData/golden/embedded-schema.txt`
  - `docs/normalization.md`, `docs/testing.md`, `docs/adr/README.md`, `CHANGELOG.md`
- **Issues:** [#416](https://github.com/nordmanndev/LUI/issues/416)

## Context

`Microsoft.Data.Sqlite` 10.0.16 brings SQLite 3.54.0; 10.0.15 brings 3.53.3. Measured with `tools/FoldTableGenerator`, their
trigram tokenizers differ on two code points of the Basic Multilingual Plane: 3.53.3 makes U+FFFD of U+FFFE and U+FFFF, and
3.54.0 leaves them as they are. Both are noncharacters of Unicode, which no real text should hold.

Two rules that are right on their own turned that into a failure of every application that takes the patch:

- the probe of ADR-0007 asks for every entry of the table, so LUI 0.7.0 refuses to open any catalog with 3.54.0;
- the fingerprint of the table is in every index, so a table that is measured again refuses every index that exists.

NuGet allows the combination: the package asks for 10.0.15 or newer.

## Decision

**LUI folds U+FFFE and U+FFFF to U+FFFD itself, on both sides of the rule, and no tokenizer decides it.**

1. **The SQL side** replaces the two before anything else, with and without the German transliteration:
   `replace(replace(text, char(65534), char(65533)), char(65535), char(65533))`. The tokenizer never reads them.
2. **The C# side** keeps the two entries of the table. The table keeps its fingerprint, `1b11178ed3315ff7`, which every file since
   0.5.0 holds, and a test holds that value. The generator writes the two entries whatever its SQLite says.
3. **The probe** does not ask for the two. It asks for U+FFFD instead, because that is what the tokenizer gets. Every other
   character is asked for as before, and a SQLite that folds one of them differently is refused.

The LUI format stays 3: the columns and their meaning are the same, and 0.7.0 reads an index that this version creates.

### What was weighed and not taken

- **Measure the table again.** Every index of every user would have to be built again, for two characters that do not occur, and
  the new version would refuse 3.53.3.
- **Accept two fingerprints.** The two sides of the rule would still disagree on the characters under one of the two versions.
- **Hold the package below 10.0.16.** The applications could not take the patches of the line any more.

## Consequences

- LUI runs with SQLite 3.53.3 and 3.54.0, and a file moves between the two in both directions. Checked by hand with 0.7.0 of
  nuget.org on 3.53.3 and with this version on both, in all nine combinations of who writes and who reads; an automated run has only
  the SQLite the repository pins.
- **One limit.** The SQL of an **embedded** index is in the file, so an index that 0.7.0 or an earlier version created keeps the old
  expression. When it holds a text with one of the two characters **and** is read with 3.54, `Check()` reports the search index as
  not in step with its content, and a change or a removal of that entry leaves trigrams behind. `Rebuild()` brings the search index
  in step; after that, a query that itself holds one of the characters does not find such a text. Dropping and creating the index
  again removes the limit. A linked index has no such limit: its SQL comes from the library.
- Two more `replace()` run for every text that is written.
- **A test result can get lost.** A result whose message holds U+FFFE or U+FFFF does not reach the report of the test platform,
  and the summary counts the run without it. The tests of the folding therefore write code points and not characters.
