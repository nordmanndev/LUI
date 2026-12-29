# The documentation of LUI

LUI's documentation has three jobs: a **way** that shows how to use the library, a **reference** that says what there
is, and a **record** that says what it costs. The [README](../README.md) is the entrance; this file is the map.

## The map

| Document | What it is | Read it when |
|---|---|---|
| [The tutorial](./tutorial/README.md) | the **way**: five steps from an empty database to a working autocomplete | you want to build something |
| [The API](./api.md) | every public type of the package, with a sentence for each | you want to know what you can call |
| [The benchmarks](./benchmarks.md) | the targets and what was last measured against them, with the machine, the corpus and the method | you need a number you can cite |
| [The history of the benchmarks](./benchmarks-history.md) | every earlier run, by issue, with the numbers of its day | you want to know what a change cost or brought |
| [The normalisation](./normalization.md) | the rule that turns a text into a searchable form — and what was measured about it | you touch the fold rule or the parity |
| [The typo dictionary](./typo-dictionary.md) | how the memory of the correction is built — the word beginnings, the delete variants — and what every distance costs | you turn the typo tolerance on, or you wonder what it costs |
| [The tests](./testing.md) | the kinds of test, why each exists, how to run it, how to read a failure — and the map of the folders, which is a guard | a test is red, or you want to write one that belongs here |
| [What applies to a library](./architecture/alignment.md) | the engineering hygiene of a library: the rules that apply here, and the ones that describe an application and do not | you wonder why the library is built the way it is |
| [The domain](./domain/lui.md) | the language, the invariants, the data model — the context behind the contract | you want the vocabulary |
| [The decisions](./adr/README.md) | one record per decision, with its reason — the contract of the library (ADR-0061); the index finds them by topic | you want to know why something is the way it is |
| [The release](./release.md) | how a version reaches nuget.org: what the owner does once, and the steps of every release (ADR-0048) | you cut a release |

## Who reads what

| Reader | Reads |
|---|---|
| **a user of the package** | the [tutorial](./tutorial/README.md), then the [API](./api.md) for the details |
| **a contributor** | [`CONTRIBUTING.md`](../CONTRIBUTING.md) — the rules of the repository — then [the tests](./testing.md) and [what applies to a library](./architecture/alignment.md) |
| **someone with a number** | the [benchmarks](./benchmarks.md) — a number without a machine is a rumour |
| **a reviewer** | the [diff of the pull request](https://github.com/nordmanndev/LUI/pulls), and the [decisions](./adr/README.md) it changes or relies on |

## The rules of the map

- **One truth, one place.** A rule is stated once: in the code, or in the record of its decision — not in both, and not
  in the README.
- **The documentation of the library is about the library.** The decisions are its history and its reason: a page links
  the record that carries a rule, and the record is not repeated on the page (ADR-0087).
- **A document nobody links to is a document nobody reads.** Every file of this directory is reachable from the
  [README](../README.md) or from here — directly or through the index of its own folder.

The two files in [`./images/`](./images/) are the screenshots and the film of the [sample application](../samples/Lui.Sample/)
that the [README](../README.md) shows — assets, not documents.
