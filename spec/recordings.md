# Recordings (draft v0)

A host records the data on every edge of a run. Recordings give the *lineage* of any output, turn into examples with
one command, and are how a bug is located: find the first edge whose data is wrong.

## Layout

```
recordings/<run-id>/NN-<edge>.jsonl
```

- `NN` is the edge index: `00` is the graph's input; `NN` (1, 2, …) is the output of the NN-th stage.
- `<edge>` is `input` for edge 00, otherwise the stage name.
- Each line is one **envelope** (JSON, no line breaks inside), escaped minimally like every wire file
  ([examples.md](examples.md#escaping)); readers accept any valid JSON escaping.

### A clean recording

The files of a recording are the edges of one graph, so in a clean recording:

- every `.jsonl` file is named as above;
- the edge numbers are `00`, `01`, `02` and so on, with no repeat and no gap;
- each edge name appears once, and only edge 00 is named `input`. Names are compared ignoring case, as in
  [manifest.md](manifest.md#stage-names).

A run that stopped partway leaves a clean recording of the edges it reached. A folder that a changed graph recorded
into again usually is not clean: the file numbered before a stage's may then not hold that stage's input. Tools that
promote a recording to an example refuse a folder that is not clean, name the file or files at fault, and write nothing.

## Envelope

```json
{ "correlationId": "20261005-101500-ab12cd", "idempotencyKey": "20261005-101500-ab12cd:scan-source", "orderingKey": null, "schemaVersion": 1, "payload": { ... } }
```

| Field | Meaning |
|---|---|
| `correlationId` | Identifies one run; the same on every edge of it. |
| `idempotencyKey` | `<correlationId>:<edge>`. Names one edge of a run, and is stable across retries of the same message. Delivery is assumed at-least-once everywhere, so consumers must use it to ignore duplicates. |
| `orderingKey` | Optional. Messages with the same key must be processed in order (maps to a partition key on Kafka / Event Hubs). |
| `schemaVersion` | The producing stage's `schemaVersion`. |
| `payload` | The edge's data in the wire format (see [examples.md](examples.md)). |

Stages never see envelopes; hosts create and read them. On a message bus, the envelope fields travel as message
headers (or properties) and `payload` as the body.
