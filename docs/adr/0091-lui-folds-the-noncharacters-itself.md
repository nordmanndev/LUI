# 0091 — LUI folds the noncharacters U+FFFE and U+FFFF itself

- **Status:** Accepted (owner, 2026-12-22)
- **Date:** 2026-12-22
- **Builds on:** [0005](./0005-measured-normalisation.md) (the rule exists twice, and the table is measured),
  [0007](./0007-the-catalog-checks-the-sqlite-it-runs-on.md) (the probe of the loaded SQLite and the fingerprint of the table)
- **Amends:** 0005, decision 1, and 0007, check 2, for these two characters;
  [0081](./0081-a-linked-sync-writes-the-search-entries-of-the-changed-rows-only.md), decisions 3 and 4: a sync asks for the prefix keys of
  earlier versions, and this change of the normalisation is no new format
- **Affects:**
  - `src/Nordmann.LUI/Normalization/SqlNormalizer.cs`, `TokenizerFold.cs`, `FoldProbe.cs`, `tokenizer-fold.txt` (its comment)
  - `src/Nordmann.LUI/Schema/LinkedSource.cs`, `LinkedTextSource.cs`
  - `tools/FoldTableGenerator/Program.cs`, `tools/mutation-check.sh` (eight mutations)
  - `tests/Nordmann.LUI.Integration.Tests/Normalization/` (`NoncharacterTests.cs`, new; `NormalizationParityTests.cs`, `FoldProbeTests.cs`),
    `tests/Nordmann.LUI.Integration.Tests/Linked/LinkedUnchangedRowsTests.cs`,
    `tests/Nordmann.LUI.Integration.Tests/Statements/Recorded/`, `tests/TestData/golden/embedded-schema.txt`
  - `docs/normalization.md`, `docs/api.md`, `docs/testing.md`, `docs/adr/README.md`, `CHANGELOG.md`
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
   `replace(replace(text, char(65534), char(65533)), char(65535), char(65533))`. The tokenizer never reads them from a text that is valid Unicode.
2. **The C# side** keeps the two entries of the table. The table keeps its fingerprint, `1b11178ed3315ff7`, which every file since
   0.5.0 holds, and a test holds that value. The generator writes the two entries whatever its SQLite says.
3. **The probe** does not ask for the two. It asks for U+FFFD instead, because that is what the tokenizer gets. Every other
   character is asked for as before, and a SQLite that folds one of them differently is refused.

The LUI format stays 3: the columns and their meaning are the same, and 0.7.0 reads an index that this version creates. ADR-0081 expected a
new format for a change of the normalisation; a new format would refuse every file for two characters that do not occur.

### What was weighed and not taken

- **Measure the table again.** Every index of every user would have to be built again, for two characters that do not occur, and
  the new version would refuse 3.53.3.
- **Accept two fingerprints.** The two sides of the rule would still disagree on the characters under one of the two versions.
- **Hold the package below 10.0.16.** The applications could not take the patches of the line any more.

## Consequences

- LUI runs with SQLite 3.53.3 and 3.54.0. This was checked by hand with 0.7.0 of nuget.org on 3.53.3 and with this version on both,
  for all nine combinations of who writes and who reads: every file opens, and every query without one of the two characters or
  U+FFFD answers as before. An automated run has only the SQLite the repository pins.
- **Linked indexes of 0.7.0 and earlier: one `Sync()`.** They stored the character itself in the prefix keys of a text that begins with
  it (its first two letters). `Check()` reports such an entry, and `Sync()` or `Refresh(key)` writes it again: the sync asks the stored
  key, because the fingerprint of the text (ADR-0081) is the same. It asks whether the folding changes the key, not for the
  character: in a UTF-16 file SQLite 3.53 makes U+FFFD of `char(65534)`. And it asks for the key the row gives now: a text that is no valid
  UTF-8 can give a noncharacter again, and the sync leaves such an entry alone. 0.7.0 reports the same finding for such an entry of this version.
- **Embedded indexes of 0.7.0 and earlier: a limit that stays.** The SQL of an embedded index is in the file, so such an index keeps the
  old expression, also for the texts this version writes into it. Under 3.53 nothing changes. Under 3.54, for a text with one of the two
  characters: a query that itself holds one, or U+FFFD, may not find it, and nothing reports that when the text was written under 3.54; `Check()`
  reports a search index that was written under the other version of SQLite, in both directions; and a change or a removal of the text
  can leave trigrams behind. `Rebuild()` ends the finding and not the first point. Dropping the index, creating it again and
  loading its entries again ends all.
- Two more `replace()` run for every text that is written, and a sync reads the two letters of every stored prefix key. An unchanged
  sync of 200,000 rows took 993 ms with 0.7.0 and 1,057 ms with this version (the middle of three runs each; the single runs lie
  between 978 and 1,083 ms, and those of an earlier state of this change between 843 and 1,158 ms).
- **A test result can get lost.** A result whose message holds U+FFFE or U+FFFF does not reach the report of the test platform,
  and the summary counts the run without it. The tests of the folding and the message of the probe
  therefore write code points and not characters.
