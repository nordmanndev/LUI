# 2 — Your own data

Step 1 put the entries into a table of LUI's own. Most applications already
have their data in a table they wrote themselves — and they do not want a
second copy of it.

This step builds an index over **your** table: LUI reads it, indexes it, and
never changes it.

## The table of the application

Your table is your table. LUI does not create it, does not add a column to it,
does not put an index on it and does not put a trigger on it — unless you ask
for one.

```csharp
using Microsoft.Data.Sqlite;

// The application's own table. LUI reads it and never changes it.
using (var connection = new SqliteConnection("Data Source=app.db"))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = """
        CREATE TABLE IF NOT EXISTS article (
            id    INTEGER PRIMARY KEY,
            title TEXT    NOT NULL,
            views INTEGER NOT NULL DEFAULT 0
        );
        INSERT OR REPLACE INTO article VALUES
            (1, 'Gedeckter Apfelkuchen', 9000),
            (2, 'Apfelstrudel', 5000),
            (3, 'Bratapfelkuchen', 800);
        """;
    command.ExecuteNonQuery();
}
```

Two things make this table fit a linked index: the key is its primary key —
here an `INTEGER PRIMARY KEY`; a text key works too, see
[a table with a text key](#a-table-with-a-text-key) — and the text is a column
of text.

## The linked index

`LinkTo` says which columns are which. The result is an index that searches
the table — no copy of the row, no second source of truth.

```csharp
using Microsoft.Data.Sqlite;
using Nordmann.LUI;

// The application's own table. LUI reads it and never changes it.
using (var connection = new SqliteConnection("Data Source=app.db"))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = """
        CREATE TABLE IF NOT EXISTS article (
            id    INTEGER PRIMARY KEY,
            title TEXT    NOT NULL,
            views INTEGER NOT NULL DEFAULT 0
        );
        INSERT OR REPLACE INTO article VALUES
            (1, 'Gedeckter Apfelkuchen', 9000),
            (2, 'Apfelstrudel', 5000),
            (3, 'Bratapfelkuchen', 800);
        """;
    command.ExecuteNonQuery();
}

using var catalog = LuiCatalog.OpenOrCreate("app.db");

// A linked index: the text is the column "title", the key is the column "id",
// the popularity is the column "views".
var articles = catalog.Create(new LuiLinkedIndexDefinition<long>("articles",
    index => index.MultiWord().LinkTo(table: "article", key: "id", text: "title", weight: "views")));

// The index starts empty — the sync fills it.
var report = articles.Sync();
Console.WriteLine($"{report.Indexed} rows indexed");

foreach (var hit in articles.Search("apfelkuchen").Hits)
{
    Console.WriteLine($"{hit.Key}: {hit.Text} ({hit.Weight})");
}
```

```text
3 rows indexed
1: Gedeckter Apfelkuchen (9000)
3: Bratapfelkuchen (800)
```

The index starts empty — that holds after a `DropIndex` too. `Sync()` walks
the table and fills the index; a row without a text is left out and counted,
never refused. The sync works in batches, each in a transaction of its own; for a very large table run the first one before your application accepts
writes, and give the writes of your application a generous busy timeout while a large sync runs — [the README says why](../../README.md#linked-indexes-and-the-sync).
At the start of an application you do not call the first sync yourself: `catalog.Initialize()` creates the triggers first, then runs the first sync of every
linked index that still needs one — and `NeedsInitialSync` and the lease of a sync that another process runs are what it reads ([the README](../../README.md#starting-up-initialize-and-the-host-pattern)).

> **Why so?**
> A linked index keeps no copy of the row: the search index holds the
> normalised text, LUI's own table holds the weight and the priority, and the
> text of a hit is read from your table when the hit is read. A second copy of
> your data is the most expensive thing an autocomplete can do — it doubles
> the storage and it is always out of date. See ADR-0015.
## A write of the application: `Refresh`

Your application changes its table. The index has to hear about it — either
every time, or in batches.

`Refresh` brings one row in step: after your own write, in your own
transaction if you like.

```csharp
using Microsoft.Data.Sqlite;
using Nordmann.LUI;

using var catalog = LuiCatalog.OpenOrCreate("app.db");
var articles = catalog.Create(new LuiLinkedIndexDefinition<long>("articles",
    index => index.MultiWord().LinkTo(table: "article", key: "id", text: "title", weight: "views")));

using (var connection = new SqliteConnection("Data Source=app.db"))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "UPDATE article SET title = 'Apfelkuchen mit Vanillesauce' WHERE id = 1";
    command.ExecuteNonQuery();
}

// The index follows the row.
articles.Refresh(1);

Console.WriteLine(articles.Search("vanillesauce").Hits[0].Text);
```

```text
Apfelkuchen mit Vanillesauce
```

`RefreshMany` does the same for many rows in one transaction. A row that is
gone, or has no text, leaves the index.

## The triggers

Telling LUI after every write is work, and it is work you can forget. The
triggers are the other way round: your table notes the key of every changed
row, and LUI brings the noted rows into the index when you tell it to.

The triggers are opt-in. Ask for the script and put it in your own migration,
or let LUI create them:

```csharp
using Microsoft.Data.Sqlite;
using Nordmann.LUI;

using var catalog = LuiCatalog.OpenOrCreate("app.db");
var articles = catalog.Create(new LuiLinkedIndexDefinition<long>("articles",
    index => index.MultiWord().LinkTo(table: "article", key: "id", text: "title", weight: "views")));

// The script for the application's own migration.
Console.WriteLine(articles.TriggerScript());

// Or: create the triggers right away — before the first Sync(), so that no row written in between is lost.
articles.CreateTriggers();
Console.WriteLine(articles.Triggers());

// The application writes its own table — the trigger only notes the key.
using (var connection = new SqliteConnection("Data Source=app.db"))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "INSERT INTO article (title, views) VALUES ('Apfelstrudel mit Vanillesauce', 50)";
    command.ExecuteNonQuery();
}

Console.WriteLine($"{articles.Pending()} row(s) noted");

// The index follows, in batches of a thousand.
articles.ApplyPending();

Console.WriteLine($"{articles.Pending()} row(s) noted");
Console.WriteLine(articles.Search("vanillesauce").Hits[0].Text);
```

```text
CREATE TRIGGER lui_articles_after_insert AFTER INSERT ON "article" BEGIN INSERT OR IGNORE INTO lui_articles_pending(doc_id) VALUES (new."id"); END;
CREATE TRIGGER lui_articles_after_update AFTER UPDATE OF "id", "title", "views" ON "article" BEGIN INSERT OR IGNORE INTO lui_articles_pending(doc_id) VALUES (old."id"); INSERT OR IGNORE INTO lui_articles_pending(doc_id) VALUES (new."id"); END;
CREATE TRIGGER lui_articles_after_delete AFTER DELETE ON "article" BEGIN INSERT OR IGNORE INTO lui_articles_pending(doc_id) VALUES (old."id"); END;
Current
1 row(s) noted
0 row(s) noted
Apfelkuchen mit Vanillesauce
```

`Pending()` is the number of rows the triggers noted that `ApplyPending()` has
not brought in yet — a good value for a health check, and the number that
grows while you do not call it.

> **Why so?**
> The triggers are plain SQL: an `INSERT OR IGNORE` of a key, no FTS5, no
> normalisation, no check. Every program that writes your table can still
> write it, with any SQLite, and a write of your application never fails
> because of the index. The price is that the index is as current as the last
> `ApplyPending()` — so call it regularly, on a timer, after a burst of
> writes.

## A table with a text key

Not every table has a number as its key. A table whose rows have a ULID, a
UUID or a slug has a `TEXT PRIMARY KEY` — and the linked index takes it as a
`string`.

```csharp
using Microsoft.Data.Sqlite;
using Nordmann.LUI;

using (var connection = new SqliteConnection("Data Source=app.db"))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = """
        CREATE TABLE IF NOT EXISTS recipe (
            id    TEXT PRIMARY KEY,
            title TEXT NOT NULL
        ) WITHOUT ROWID;
        INSERT OR REPLACE INTO recipe VALUES
            ('01JX8V5M9T6Q3W2E1R0Y9U8I7A', 'Apfelkuchen vom Blech'),
            ('01JX8V5M9T6Q3W2E1R0Y9U8I7B', 'Zwetschgenkuchen');
        """;
    command.ExecuteNonQuery();
}

using var catalog = LuiCatalog.OpenOrCreate("app.db");

// The key type is string: the key of the table is a text.
var recipes = catalog.Create(new LuiLinkedIndexDefinition<string>("recipe_titles",
    index => index.SingleWord().LinkTo(table: "recipe", key: "id", text: "title")));
recipes.Sync();

var hit = recipes.Search("apfel").Hits[0];
Console.WriteLine($"{hit.Key}: {hit.Text}");
```

```text
01JX8V5M9T6Q3W2E1R0Y9U8I7A: Apfelkuchen vom Blech
```

Everything else is the same as with a number: `Sync`, `Refresh(key)`, the
triggers and `ApplyPending()`. Three things are worth knowing:

- **The key is the whole primary key**, a column of a text type, compared
  binary — the default; `COLLATE NOCASE` on the primary key is refused, with
  a message that says so.
- **You pass the key as the table holds it.** `Refresh("01JX…")` finds the row
  whose key is exactly that text. A table with a rowid also takes a key that
  is `NULL`, empty or a blob: such a row is left out, and `Sync` counts it in
  `KeyOutOfRange` when it has a text.
- **It costs more than a number.** The index keeps a table of its own that
  maps each key to a number; a query reads that table on the way to your row,
  and then your row by its text key. At a million rows a query takes about
  1.7 to 3 times as long and the index is 25–35 % larger; a table without a
  rowid is the cheaper text table —
  [the measurement](../benchmarks-history.md#text-keys-of-a-linked-index) has the
  numbers.

> **Why so?**
> The search index of SQLite counts its documents with numbers. A table
> with a number as its key gives LUI that number directly; a table with a
> text key does not, and the hidden row number of such a table is no way in:
> `VACUUM` may renumber it, and a `WITHOUT ROWID` table has none. So the index
> gives every key a number of its own and keeps it for as long as the row is
> indexed. See ADR-0080.

## What you have now

- A table of your own, untouched by LUI.
- A linked index over it, filled with `Sync`, kept in step with `Refresh` or
  with the triggers — with a number or a text as its key.
- Two indexes in one database: one that LUI owns, one that reads your table.

Next: what comes back with a hit — step 3,
[The payload](./03-the-payload.md).
