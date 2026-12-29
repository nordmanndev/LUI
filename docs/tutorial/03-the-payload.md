# 3 — The payload

A hit is more than a key and a text. Often the application wants to show
something next to it: a colour, a category, a second id of its own.

That something is the **payload**. LUI stores it with the entry and gives it
back with the hit — in the type of your application.

## The payload is a type of your application

A payload is an ordinary type of yours — a record, a class — and it lives where your application keeps its types.
LUI asks two things of it: that **one serializer** can write and read it (the registry of the catalog, below), and that it has a **name**.

```csharp
using System.Text.Json.Serialization;
using Nordmann.LUI;

/// <summary>The payload type of the application. The attribute is the name the index stores for it.</summary>
[LuiPayloadName("tag-chip")]
public sealed record TagChip(string Colour, string Group);

/// <summary>The JSON context lists the payload types: source-generated, so no reflection and safe for trimming and AOT.</summary>
[JsonSerializable(typeof(TagChip))]
public sealed partial class TagJson : JsonSerializerContext;
```

**Put `[LuiPayloadName]` on every payload type.** The name — not the class name, not the namespace, not the assembly — is what the index stores and compares.
Without the attribute LUI computes a stable name from the namespace and the class (`MyApp.Tags.TagChip`), and then renaming the class or moving it to another namespace is a
changed definition. With the attribute the class can be renamed and moved, and the stored name stays.

## The definition is the one declaration

An index is declared **once**, as a definition object — name, kind, the type of its keys, the type of its payload — and every call site uses that object. The usual place is a static class of the
application. It is called `SearchIndexes` in the [sample](../../samples/Lui.Sample/Indexes/SearchIndexes.cs):

```csharp
using System.Text.Json.Serialization;
using Nordmann.LUI;

var catalog = LuiCatalog.OpenOrCreate("app.db", new LuiCatalogOptions
{
    Payloads = new LuiPayloadRegistry().Use(TagJson.Default),
});

// The migration of the application creates the index — safe on every start.
catalog.Create(SearchIndexes.Tags);

// Everywhere else the application asks the catalog for the handle — a lookup, no SQL after the first call.
var tags = catalog.Index(SearchIndexes.Tags);
tags.Upsert(1, "vegan", new TagChip("#3a3", "System"), weight: 120);

// The key is a long, the payload is a TagChip: the compiler knows both, and the payload comes with the hit.
var hit = catalog.Index(SearchIndexes.Tags).Search("veg").Hits[0];
Console.WriteLine($"{hit.Key}: {hit.Text} {hit.Payload.Colour} {hit.Payload.Group}");

catalog.Dispose();

// The indexes of the application, declared once.
public static class SearchIndexes
{
    public static readonly LuiIndexDefinition<long, TagChip> Tags = new("tag_chips", index => index.SingleWord());
}

// The payload type and its context, as above.
[LuiPayloadName("tag-chip")]
public sealed record TagChip(string Colour, string Group);

[JsonSerializable(typeof(TagChip))]
public sealed partial class TagJson : JsonSerializerContext;
```

```text
1: vegan #3a3 System
```

A definition is just an object: it holds no catalog and does no I/O, and a mistake in it — a bad name, a key type that is not allowed — is a `LuiConfigurationException` that names it,
thrown the first time a catalog uses it.

**The key types.** The first type argument is the type of the key, and `hit.Key` and every key parameter of the handle have it: `long`, `int`, `string` or `Guid`, **stored exactly** — `1` and
`"1"` are two keys, and an index that was created with `long` keys does not open with `int`. A **linked** index takes `long` or `int` — the `INTEGER PRIMARY KEY` of your table — or `string`, its
`TEXT PRIMARY KEY` ([step 2](./02-your-own-data.md#a-table-with-a-text-key), ADR-0080); a `Guid` key of a linked index is not supported yet (#307), store it as text.

### The registry of the catalog

The payload is written by a serializer **of its type**: the catalog holds a registry, one serializer per payload type, and it is set when the catalog is opened.
`Use(context)` registers every type of a source-generated JSON context as strict JSON; `Use<T>(serializer)` registers one serializer for one type — MessagePack, protocol buffers, a format
of your own. `Use<T>` wins over a context that knows the same type; two contexts that both know a type, or `Use<T>` twice, are an error, and no registration is a catch-all: **there is no untyped payload and no hidden precedence.**

**The serializer belongs to the payload type.** A catalog without a registry refuses an index with a payload type when the index is created, and a type that the registry does not know is
refused the same way — a `LuiConfigurationException` that names the definition, and nothing is written.

The payload of an entry is written with the entry. `Upsert` replaces the whole entry — text, weight, priority **and payload**. To change only the weight or the priority, use
`UpdateWeight` and `UpdatePriority`.

## Which handle to use where

A definition opens a **handle**, and the handles are concrete classes, not interfaces. Name the narrowest one that does the job:

| Where the code only … | the type |
|---|---|
| reads — searches, counts | `LuiIndex<TKey, TPayload>` (without a payload type: `LuiIndex<TKey>`) |
| writes an embedded index | `LuiEmbeddedIndex<TKey, TPayload>` |
| syncs a linked index, applies its outbox, manages its triggers | `LuiLinkedIndex<TKey, TPayload>` |

The write handles are `LuiIndex<TKey, TPayload>` too, so a method that only searches takes the read type and works with either source:

```csharp
using System.Text.Json.Serialization;
using Nordmann.LUI;

using var catalog = LuiCatalog.OpenOrCreate("app.db", new LuiCatalogOptions
{
    Payloads = new LuiPayloadRegistry().Use(HandleJson.Default),
});

// the same method for an embedded index and for a linked one
Console.WriteLine(string.Join(", ", Colours(catalog.Index(SearchIndexes.Tags), "veg")));

IEnumerable<string> Colours(LuiIndex<long, TagChip> index, string input) =>
    index.Search(input).Hits.Select(hit => hit.Payload.Colour);

public static class SearchIndexes
{
    public static readonly LuiIndexDefinition<long, TagChip> Tags = new("tag_chips", index => index.SingleWord());
}

[LuiPayloadName("tag-chip")]
public sealed record TagChip(string Colour, string Group);

[JsonSerializable(typeof(TagChip))]
public sealed partial class HandleJson : JsonSerializerContext;
```

```text
#3a3
```

Because a handle is a concrete class, an application **tests its search against a real catalog**, not against a mock — see below.

## What a definition compares

`Create(definition)` and `Index(definition)` compare the declared definition with the one stored in the file, and a difference is a `LuiDefinitionMismatchException` that names the fields.
The fields that are compared are the ones that change a table or a stored value:

| Compared with the file | Because |
|---|---|
| the source — embedded or linked, and the kind — `SingleWord` or `MultiWord` | they decide the tables and the search |
| the key type | the keys are stored exactly |
| `GermanTransliteration(…)` and the fold table | they change the stored forms |
| `TypoTolerance(…)` | the dictionary is built for a distance |
| `LinkTo(…)` — the table, the key, the text, the weight, the priority — and the **columns** of `WithPayload(…)` | they are the link to your table |
| the **name** of the payload type and the **format** of its serializer — the fingerprint, below | they decide how the stored bytes are read |

| **Runtime only** — never compared | Why |
|---|---|
| `Similarity(…)` | a measure is code: it changes no table, so a change takes effect with the next start |
| the `map` of a linked payload | a lambda, code of the application: a changed map takes effect with the next start, without a drop |
| the settings of the serializer | only its `Format` is stored: another setting with the same format is the same definition |

## The fingerprint of a payload

An embedded index with a payload stores two things next to its definition, and compares both whenever it is created or opened: the **name** of the payload type (`[LuiPayloadName]`, or the computed name)
and the **format** of the serializer (`json-strict-v1` for `Use(context)`). Another type or another format is a `LuiDefinitionMismatchException` — the file does not guess:

```csharp
using System.Text.Json.Serialization;
using Nordmann.LUI;

using var catalog = LuiCatalog.OpenOrCreate("app.db", new LuiCatalogOptions
{
    Payloads = new LuiPayloadRegistry().Use(FingerprintJson.Default),
});

try
{
    // the index "tag_chips" stores payloads named "tag-chip"; this definition declares another type
    catalog.Index(new LuiIndexDefinition<long, OtherPayload>("tag_chips", index => index.SingleWord()));
}
catch (LuiDefinitionMismatchException e)
{
    Console.WriteLine($"{e.IndexName}: {e.Message.Contains("tag-chip", StringComparison.Ordinal)}");
}

[LuiPayloadName("other")]
public sealed record OtherPayload(string Text);

[LuiPayloadName("tag-chip")]
public sealed record TagChip(string Colour, string Group);

[JsonSerializable(typeof(TagChip))]
[JsonSerializable(typeof(OtherPayload))]
public sealed partial class FingerprintJson : JsonSerializerContext;
```

```text
tag_chips: True
```

The fingerprint checks **who** wrote the payloads, not **what shape** they have: adding, renaming or removing a field of the payload type is the business of the serializer and of you — see below.

## A changed definition: drop, create, fill again

LUI does not migrate a definition. When you change a compared field — the typo distance, the kind, the linked columns, the payload type — the old index does not open, and the message says so. The recipe is the
same every time:

1. `catalog.DropIndex(name)` — for a linked index with triggers, `dropTriggers: true`;
2. `catalog.Create(definition)` — the index is created again, with the new definition;
3. fill it again — `UpsertMany` or `Sync` for an embedded index (the stored content is gone with the drop), `Sync()` for a linked one, after `CreateTriggers()` if your application uses them.

```csharp
using System.Text.Json.Serialization;
using Nordmann.LUI;

using var catalog = LuiCatalog.OpenOrCreate("app.db", new LuiCatalogOptions
{
    Payloads = new LuiPayloadRegistry().Use(RecreateJson.Default),
});

// the definition changed: the tags now forgive one typo
var changed = new LuiIndexDefinition<long, TagChip>("tag_chips", index => index.SingleWord().TypoTolerance());

try
{
    catalog.Create(changed);
}
catch (LuiDefinitionMismatchException e)
{
    Console.WriteLine($"refused: {e.Message.Contains("typoDistance", StringComparison.Ordinal)}");
}

// drop → create → fill again
catalog.DropIndex("tag_chips");
var tags = catalog.Create(changed);
tags.UpsertMany([new LuiEntry<long, TagChip>(1, "vegan", new TagChip("#3a3", "System")) { Weight = 120 }]);

Console.WriteLine($"{tags.Count()} entry, {tags.TypoDistance}");

[LuiPayloadName("tag-chip")]
public sealed record TagChip(string Colour, string Group);

[JsonSerializable(typeof(TagChip))]
public sealed partial class RecreateJson : JsonSerializerContext;
```

```text
refused: True
1 entry, OneError
```

Between the drop and the end of the fill the index is gone or incomplete. If the application cannot be without its search for that long, use the other way: give the new definition a **new name**
(`tag_chips_v2`) next to the old index, fill it from your source, switch the application over, and drop the old one. The old index answers until the switch, and no query fails.

## When the payload type changes

The payload type is code of your application, and it changes like code: a field is added, one is renamed, one is removed. The fingerprint does not see it — the name and the format are the same —
so **what happens depends on the serializer**. With `LuiPayloadSerializer.Json`, the one that `Use(context)` registers, reading is **strict**: a member in the stored bytes that the type does not have,
or a parameter of its constructor that the bytes do not have, is an error, not an object filled with defaults.

- **A field is removed or renamed.** The stored payloads of the old shape cannot be read, and **every query whose result contains one of them fails** with a `LuiPayloadException` — the search of that index is
  down until the entries are rewritten. The index still opens.
- **A field is added with a default value** (`int Rating = 0`): the old payloads stay readable. A field without a default is a required constructor parameter, and the old payloads do not read.
- **Another serializer decides for itself.** A tolerant serializer registered with `Use<T>(…)` may read the old bytes with default values, and then nothing fails — "cannot be read" is the serializer's verdict, not LUI's.

The window is as long as the rewrite. `UpsertMany` writes about 26,000 entries per second on the reference machine ([the batch](../benchmarks-history.md#the-batch)), so **about 40 seconds per million entries**; loading a whole large
index is slower (87 seconds per million in [the build](../benchmarks-history.md#the-build)), so plan with **about a minute and a half per million entries** and measure on your own file.
Upgrading old payloads — a tolerant reading by LUI, upgrade functions, versioned payloads — belongs to a later release.

The two ways, in the order of what they cost:

1. **Without a window — a new index.** Declare the new payload type in a new definition (`tag_chips_v2`), fill it from the source, switch the application to it, drop the old one. No query fails.
2. **In place.** Deploy the new type and rewrite every entry with `Upsert`, `UpsertMany` or `Sync`. **`CheckPayloads()`** reads every stored payload and lists the entries that are still unreadable; it is healthy when the last one is written.
   It is a full read of the index — a maintenance call, not a probe (`Check()` reads no payload).

This is what the second way looks like. The first block is the application as it was and the second as it is now: the field `Group` is gone, the name `tag-chip` is the same.

```csharp
using System.Text.Json.Serialization;
using Nordmann.LUI;

// the application as it was: a chip has a colour and a group — in a file of its own, chips.db, so that the
// change of the payload type below does not touch the indexes of app.db
using var catalog = LuiCatalog.OpenOrCreate("chips.db", new LuiCatalogOptions
{
    Payloads = new LuiPayloadRegistry().Use(OldChipJson.Default),
});

var chips = catalog.Create(new LuiIndexDefinition<long, TagChip>("chips", index => index.SingleWord()));
chips.UpsertMany(
[
    new LuiEntry<long, TagChip>(1, "vegan", new TagChip("#3a3", "System")),
    new LuiEntry<long, TagChip>(2, "vegetarisch", new TagChip("#6c6", "Ernährung")),
]);

[LuiPayloadName("tag-chip")]
public sealed record TagChip(string Colour, string Group);

[JsonSerializable(typeof(TagChip))]
public sealed partial class OldChipJson : JsonSerializerContext;
```

```csharp
using System.Text.Json.Serialization;
using Nordmann.LUI;

// the application as it is now, after a deploy: the same index, the same name — and a payload without the group
using var catalog = LuiCatalog.OpenOrCreate("chips.db", new LuiCatalogOptions
{
    Payloads = new LuiPayloadRegistry().Use(NewChipJson.Default),
});

var chips = catalog.Index(new LuiIndexDefinition<long, TagChip>("chips", index => index.SingleWord()));

try
{
    chips.Search("veg");
}
catch (LuiPayloadException e)
{
    Console.WriteLine($"the search is down: {e.IndexName}, key {e.Key}");
}

var check = chips.CheckPayloads();
Console.WriteLine($"unreadable: {string.Join(", ", check.Unreadable.Select(entry => entry.Key))}");

// rewrite every entry from the source of the application
chips.UpsertMany(
[
    new LuiEntry<long, TagChip>(1, "vegan", new TagChip("#3a3")),
    new LuiEntry<long, TagChip>(2, "vegetarisch", new TagChip("#6c6")),
]);

Console.WriteLine($"healthy: {chips.CheckPayloads().IsHealthy}, found: {chips.Search("veg").Hits.Count}");

[LuiPayloadName("tag-chip")]
public sealed record TagChip(string Colour);

[JsonSerializable(typeof(TagChip))]
public sealed partial class NewChipJson : JsonSerializerContext;
```

```text
the search is down: chips, key 1
unreadable: 1, 2
healthy: True, found: 2
```

## How to test an application's search

The handles are concrete classes and a catalog is a file, so a test of your search needs **no mock**: open a real catalog on a temporary file, with the registry of your application, create the indexes
by their definitions — the very objects the application uses —, write a few entries and search. What the test runs is what the application runs.

```csharp
using System.Text.Json.Serialization;
using Nordmann.LUI;

// a real catalog on a temporary file, with the settings of the application
var file = Path.Combine(Path.GetTempPath(), $"search-test-{Guid.NewGuid():N}.db");
try
{
    using (var catalog = LuiCatalog.OpenOrCreate(file, new LuiCatalogOptions
    {
        Payloads = new LuiPayloadRegistry().Use(TestJson.Default),
    }))
    {
        // the application's own definitions
        catalog.Create(SearchIndexes.Tags);

        // a few entries and a search — the lines below are the asserts of a test
        catalog.Index(SearchIndexes.Tags).Upsert(1, "vegan", new TagChip("#3a3", "System"), weight: 120);
        catalog.Index(SearchIndexes.Tags).Upsert(2, "vegetarisch", new TagChip("#6c6", "Ernährung"), weight: 80);

        var hits = catalog.Index(SearchIndexes.Tags).Search("veg").Hits;
        Console.WriteLine(string.Join(", ", hits.Select(hit => $"{hit.Key}={hit.Payload.Group}")));
    }
}
finally
{
    foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
    {
        File.Delete(file + suffix);
    }
}

public static class SearchIndexes
{
    public static readonly LuiIndexDefinition<long, TagChip> Tags = new("tag_chips", index => index.SingleWord());
}

[LuiPayloadName("tag-chip")]
public sealed record TagChip(string Colour, string Group);

[JsonSerializable(typeof(TagChip))]
public sealed partial class TestJson : JsonSerializerContext;
```

```text
1=System, 2=Ernährung
```

The sample does it with xUnit in [`SearchIndexesTests`](../../samples/Lui.Sample.Tests/SearchIndexesTests.cs): its own `SearchIndexes`, the settings of its catalog, a linked index over the table of the application and the one call of
its start (`catalog.Initialize()`).

## The payload of a linked index

A linked index stores no payload: the row is yours, and the payload is built from its columns when the hit is read. Name the columns and give a map — both are part of the definition, so every call site that
opens the index has them.

```csharp
using Microsoft.Data.Sqlite;
using Nordmann.LUI;

using (var connection = new SqliteConnection("Data Source=app.db"))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = """
        CREATE TABLE IF NOT EXISTS tag (
            id     INTEGER PRIMARY KEY,
            name   TEXT    NOT NULL,
            kind   TEXT    NOT NULL,
            colour TEXT    NOT NULL
        );
        INSERT OR REPLACE INTO tag VALUES (1, 'vegan', 'Ernährung', '#3a3');
        """;
    command.ExecuteNonQuery();
}

using var catalog = LuiCatalog.OpenOrCreate("app.db");

// A linked index with a payload: the columns of the payload are named, the map builds it.
var tags = catalog.Create(new LuiLinkedIndexDefinition<long, TagPayload>(
    "app_tags",
    index => index.SingleWord()
        .LinkTo(table: "tag", key: "id", text: "name")
        .WithPayload(["kind", "colour"], row => new TagPayload(row.GetString("kind"), row.GetString("colour")))));

tags.Sync();

var payload = tags.Search("vegan").Hits[0].Payload;
Console.WriteLine($"{payload.Kind} {payload.Colour}");

// The payload type of the application.
[LuiPayloadName("tag-payload")]
public sealed record TagPayload(string Kind, string Colour);
```

```text
Ernährung #3a3
```

The row of a `LuiPayloadRow` is valid only while the map runs — copy the values you need out of it. The **columns** are compared with the file, the map is not: a changed map takes effect with the next start, and an index
with payload columns is opened with the same definition — the map is part of it:

```csharp
using Nordmann.LUI;

using var catalog = LuiCatalog.OpenOrCreate("app.db");

// The map is code of the application — it is part of the definition that opens the index.
var tags = catalog.Index(new LuiLinkedIndexDefinition<long, TagPayload>(
    "app_tags",
    index => index.SingleWord()
        .LinkTo(table: "tag", key: "id", text: "name")
        .WithPayload(["kind", "colour"], row => new TagPayload(row.GetString("kind"), row.GetString("colour")))));

var payload = tags.Search("vegan").Hits[0].Payload;
Console.WriteLine($"{payload.Kind} {payload.Colour}");

// The payload type of the application.
[LuiPayloadName("tag-payload")]
public sealed record TagPayload(string Kind, string Colour);
```

```text
Ernährung #3a3
```

Three things are different from the index of LUI's own table:

- **The key of the definition is the primary key of the table**: `long` or `int` for an `INTEGER PRIMARY KEY`, `string` for a `TEXT PRIMARY KEY` (ADR-0080). A
  definition with a `Guid` key is a `LuiConfigurationException` for now (#307), and a table whose key column does not fit is a `LuiLinkedTableException`.
- **The sync is not atomic, and it works in batches.** `Sync()` reads your table in batches of `LuiSyncOptions.BatchSize` rows (10,000 by default), each in a transaction of its own, with no clear at the start: while it
  runs, a search sees the old state plus the batches that are written so far — never an empty index, but an index that is partly old and partly new. A sync that is cancelled keeps its batches, and running it
  again is always correct. Other writers of the file wait for one batch at a time, not for the whole sync; for a very large table the README says [what to do about the write lock](../../README.md#linked-indexes-and-the-sync).
- **A changed payload type has no old payloads.** The payload is not stored, so a linked index has no fingerprint and nothing to rewrite: change the type and the map, deploy, and the next query builds the payloads in
  the new shape — as long as the map reads the same columns. The list of columns is a compared field: another list is a changed definition (drop, create, `Sync()`).

## A payload holds what a hit shows

**Every payload of a result is read with the query.** A query that returns twenty hits reads and deserializes twenty payloads (at most `MaxResults`, a thousand at the most) before `Search` returns, and a hit
is a plain value afterwards — no I/O, no serializer call, nothing that can fail while you read it. That is the price of a hit that is simple, and it is the reason to keep the payload **small**: what a hit needs to
display — a title, a category, a colour, the id of your own row — and not the document it belongs to. The budget of a query with a payload is set for twenty hits with a record of three to five fields, about 200 bytes
of JSON ([ADR-0074](../adr/0074-the-hit-carries-its-payload.md)); a payload that carries the whole record makes every query pay for the whole record, and it makes the window of a changed payload type longer.

An index without a payload type reads none: its query selects no payload column at all.

## What you have now

- A payload type of your own, with a name, and one serializer per type in the registry of the catalog.
- A definition as the single declaration of an index — what it compares, what is runtime only, which handle to use where.
- The recipe for a changed definition and for a changed payload type, and what each costs.
- A test of your search against a real catalog.
- A linked index that builds its payload from your own columns.

Next: what happens when there are a hundred thousand entries — step 4,
[Many entries](./04-many-entries.md).
