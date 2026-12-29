# Manifest (draft v0)

`graph.manifest.json` describes one graph: its stages in order, what each decides, and the shape of every type that
crosses an edge. It is generated from code and committed, so a pull request shows how the product's structure
changed. Implementations must generate it deterministically (stable ordering, stable formatting), with the minimal
escaping of the wire format ([examples.md](examples.md#escaping)): a description reads `the picker's watch`, never
`the picker\u0027s watch`. Readers must accept any valid JSON escaping.

## Top level

```json
{
  "graph": "import",
  "input": "SourceListing",
  "regenerate": "dotnet run --project src/Host -- manifest --graph GRAPH.md --fixtures fixtures",
  "stages": [ ... ],
  "operators": { ... },
  "types": { ... }
}
```

| Field | Meaning |
|---|---|
| `graph` | The graph's name. |
| `input` | The type name entering the first stage. |
| `regenerate` | Optional. The command that regenerates the manifest and its pages, as text. The pages' header names it and `seamlineage check` expects that header ([diagram.md](diagram.md#checks)); without it, `seamlineage graph`. It describes how the files are made, not the graph, so it is written only when the host is given one. |
| `stages` | Stages in execution order (v0 graphs are linear; multi-input graphs come with joins). |
| `operators` | Optional. Generic building blocks used by composed stages: name → `{ "description", "phrase" }` (see [Operators](#operators)). |
| `types` | Every type reachable from an edge, sorted by name (ordinal). |

Fields are written in that order; an optional field is left out, never written as `null`. Readers ignore fields
they do not know, so a manifest with `regenerate` reads in 0.1.0 tools exactly as one without it (their pages then
name `seamlineage graph`).

### Reading

Readers refuse a manifest in which a field they read has the wrong kind of value (a number where text belongs, text
where a list belongs), holds text or a field name with a broken Unicode escape (a lone surrogate such as `\ud800`), or
is written twice in one object. `null` counts as missing: an optional field may be either, a required one neither, and
a stage, a step, a parameter, a judgment or a type is never `null`.

## Stage

```json
{
  "name": "scan-source",
  "description": "Decides which files in a listing are importable media, and records a reason for every file skipped.",
  "input": "SourceListing",
  "output": "ScanResult",
  "schemaVersion": 1,
  "code": "src/Product.Import/ScanSource.cs"
}
```

| Field | Meaning |
|---|---|
| `name` | kebab-case; also the folder name of the stage's examples and the file name of its page. Unique in the graph, and never `input` (see [Stage names](#stage-names)). |
| `description` | Required. One sentence saying what the stage **decides**, written for a reviewer. |
| `input`, `output` | Type names, defined under `types`. |
| `schemaVersion` | Version of the stage's output shape; bumped on breaking changes. |
| `code` | Path of the stage's implementation, relative to the manifest's directory (usually the repository root). Tools check it exists. |

A **composed** stage, built from generic operators, adds:

```json
"items": "accepted picks",
"steps": [
  { "operator": "group-by", "parameters": { "key": "row" } },
  { "operator": "session", "parameters": { "at": "picked-at", "maxGap": "5 min", "breakWhen": "variety-changes, basket-full", "groups": "run" } },
  {
    "operator": "split-small-groups",
    "parameters": { "minimum": "3", "keptAs": "basket", "splitAs": "loose" },
    "phrase": "runs of {minimum} or more picks are a {keptAs}; the rest are {splitAs} picks"
  }
],
"judgments": {
  "row": "The row part of the tree id, so a basket never spans rows."
}
```

| Field | Meaning |
|---|---|
| `items` | What the steps run over, as a reviewer reads it; the first line of the stage's pipeline text. `"items"` when the code names nothing better. |
| `steps` | Operators in order. Each step is `operator` (the operator's name, listed under `operators`), `parameters` (its parameters as strings, written for a reviewer: human-readable units (`"90 s"`, `"5 min"`, `"2 h"`), judgments by name, and lists written as text, see [List parameters](#list-parameters)), and optionally `phrase`, the step's own wording (see [Step phrase](#step-phrase)). |
| `judgments` | The named product-specific decisions the steps refer to: name → one-line meaning. Code that isn't a generic operator must appear here. |

Any stage may also declare an **example view**, how its examples read as tables of input → outcome
(`exampleView`; see [examples.md](examples.md#example-view)):

```json
"exampleView": {
  "rows": "accepted",
  "columns": [
    { "label": "pick", "path": "id" },
    { "label": "fruit", "template": "{variety}, {weightGrams} g" },
    { "label": "picked at", "path": "pickedAt" }
  ],
  "outcome": {
    "from": "groups", "members": "picks", "match": "id",
    "columns": [ { "label": "basket", "path": "key" }, { "label": "kind", "path": "kind" } ]
  }
}
```

A column is written as `label`, then either `path` (a dot-path to one value) or `template` (several dot-paths in
literal text, see [Templates](examples.md#templates)); never both. A manifest without template columns is written
exactly as before 0.2.0.

Fields of a stage are written in this order: `name`, `description`, `input`, `output`, `schemaVersion`, `code`, then
`items`, `steps`, `judgments` for a composed stage, then `exampleView` when declared. Fields of a step are written in
this order: `operator`, `parameters`, then `phrase` when the step has its own. Parameters keep the order the
operator gives them (for `session`: `at`, `maxGap`, `breakWhen` when given, `groups`).

### Stage names

Every stage of a graph has its own name, and no stage is named `input`: that is the name of the edge carrying the
graph's input ([recordings.md](recordings.md#layout)). An edge is named after the stage that produced it, so this is
what makes an edge's name, and its idempotency key, name one edge of a run.

Names are compared **ignoring case** (ordinal): `pick` and `Pick` are the same name, and `Input` is reserved too.
Names that differ only in case would share one examples folder and one stage page on Windows.

Every stage name is also **kebab-case**: one or more groups of ASCII lowercase letters (`a` to `z`) or digits (`0` to
`9`), joined by single hyphens, and nothing else before, between or after them. As a regular expression over the whole
name: `[a-z0-9]+(-[a-z0-9]+)*`. So `pick`, `pick-2` and `input-check` are stage names; `PickApples`, `pick_apples`,
`pick--2`, `-pick`, the empty name and `pick` followed by a newline are not. (In many languages `$` also matches before
a final newline, so match the whole name.)

The name is used as a file and folder name: the stage's examples are in `fixtures/<name>/` and its page is
`graph/<name>.md`. A name such as `../evil` would reach outside those folders.

Implementations refuse to define a graph that breaks these rules, and readers refuse a manifest that does. A recording
is held only to the rules that make an edge's name unique ([recordings.md](recordings.md#a-clean-recording)); its edge
names are not checked for kebab-case.

### List parameters

A parameter that holds several values is one string, written so that it reads right inside a phrase:

- `by` keys of `order-by` are joined by `", then "`: `"picked-at, then id"`.
- `breakWhen` judgments of `session` are joined by `", "`: `"a"`, `"a, b"`, `"a, b, c"`. The operator's phrase
  supplies the closing `", or "` (see [Operators](#operators)), so the line reads as an English list for any count.
  Manifests written before 0.2.0 joined them by `" or "` (`"a or b"`); readers render that as written.

The parameters stay plain text for a reviewer, not data: tools should not split them to recover the values (the
conformance suite's typed parameters are the place for that, see [operators.md](operators.md)).

### Step phrase

A step may carry its own `phrase`: a phrase template in the stage's words that replaces its operator's `phrase` for
that one step, in the stage's pipeline text only. It changes nothing else: the step still names its `operator`, the
operator keeps its generic `phrase` under `operators`, and every parameter is still listed. The template uses exactly
the syntax and rendering rules of an operator's phrase (see [Operators](#operators)), so a parameter the step's
phrase does not show is appended as `(name: value)` and wording can never hide a parameter.

```json
{
  "operator": "split-small-groups",
  "parameters": { "minimum": "3", "keptAs": "bracket", "splitAs": "single" },
  "phrase": "groups of {minimum} or more are a {keptAs}; split the rest into {splitAs}s"
}
```

reads `groups of 3 or more are a bracket; split the rest into singles`. With `"phrase": "groups of {minimum} or more
are a {keptAs}"` it reads `groups of 3 or more are a bracket (splitAs: single)`.

## Operators

```json
"operators": {
  "group-by": { "description": "Splits the items into groups that share a key, in the order each key first appears.", "phrase": "group by {key}" },
  "session": {
    "description": "Splits each ordered group into sessions: ...",
    "phrase": "start a new {groups} when: [{breakWhen}, or ]more than {maxGap} since the previous {at}"
  }
}
```

| Field | Meaning |
|---|---|
| `description` | Required. What the operator does, for any parameters, in a sentence or two. |
| `phrase` | Optional. A **phrase template**: how one step of this operator reads as a line of pipeline text, filled from that step's parameters. A step's own `phrase` replaces it for that step (see [Step phrase](#step-phrase)). |

A phrase template is text with placeholders, and nothing else (no conditions, loops or functions):

| Syntax | Meaning |
|---|---|
| `{name}` | The value of the step's parameter `name`, exactly as written in `parameters`. A judgment's name is written as the name; its meaning is listed beside the pipeline text. |
| `[...]` | An optional part: kept only when every placeholder inside it has a parameter, dropped otherwise. Not nested. |
| `{{`, `}}`, `[[`, `]]` | A literal `{`, `}`, `[` or `]`. |

Rendering rules, so every tool writes the same line:

- A placeholder outside `[...]` whose parameter is absent is written as is (`{name}`), so the gap is visible.
- Parameters the template does not show are appended as ` (name: value, name: value)`, in parameter order, so
  nothing is hidden.
- An operator without a `phrase` reads as its name followed by its parameters the same way, e.g.
  `partition-by-size (minimum: 3)`.
- A step's template is its own `phrase` when it has one, otherwise its operator's `phrase`.

For example, the `session` phrase above, with `at` `shot-time`, `maxGap` `2 s` and `groups` `group`, reads:

| `breakWhen` | Line |
|---|---|
| `"a, b, c"` | `start a new group when: a, b, c, or more than 2 s since the previous shot-time` |
| `"a"` | `start a new group when: a, or more than 2 s since the previous shot-time` |
| absent | `start a new group when: more than 2 s since the previous shot-time` |

Session writes `groups` on every step (`"session"` unless the stage names its groups), so `{groups}` always resolves.
A manifest written before 0.2.0 has no `groups` parameter and lists its own, older `session` phrase
(`"start a new session when: more than {maxGap} since the previous {at}[, or {breakWhen}]"`); it is rendered from
that phrase as written, so it reads exactly as it did.

Older v0 manifests wrote an operator as its description alone (`"group-by": "Splits..."`); readers should accept
that form as an operator with no phrase.

## Types

A record type maps field names (camelCase) to type expressions. An enum maps to its values (camelCase).

```json
"CandidateAsset": { "relativePath": "string", "kind": "MediaKind", "sizeBytes": "long", "captureTime": "CameraTime?" },
"MediaKind": [ "raw", "photo", "video" ]
```

Type expressions:

| Expression | Meaning |
|---|---|
| `string`, `int`, `long`, `bool`, `double`, `decimal`, `guid` | Scalars |
| `datetime` | An instant with a UTC offset (ISO 8601) |
| `localdatetime` | A wall-clock time with no offset |
| `T?` | Optional (may be null) |
| `T[]` | Ordered list |
| any other name | A type defined under `types` |

## Planned for v1

- A one-line **meaning** per field, as stages have descriptions.
- Declared **invariants** per stage.
- Multiple named **inputs** per stage (joins), turning the linear `stages` list into a graph.
- A `spec` version field at the top level.
