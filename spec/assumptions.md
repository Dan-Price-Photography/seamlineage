# Host assumptions (draft v0)

The contract between stages and hosts: what a stage may assume, what every host must provide, and what no host
promises. It is written before a second host exists, so that a distributed host (roadmap step 7 in the
[README](../README.md#roadmap)) is built against it rather than against whatever the in-process host happens to do.

The envelope's fields are defined in [recordings.md](recordings.md#envelope); this page says what may be relied on.

## How to read an item

Each item has an id (`S1`, `H3`, `N2`) that does not change, so code, issues and other documents can cite it. Then:

- **Status** is exactly one of:
  - `Enforced by` and the tests or types that hold it today. A test checks that each one named exists, not that it
    covers the statement; reviewers compare the two.
  - `Not yet enforced`: the statement is the rule, but nothing fails when it is broken. Items under
    [Not guaranteed](#not-guaranteed) have this status because no check catches a stage that relies on them.
  - `Open point`: not decided. The item gives facts and consequences, and no rule.
- **Covers** says which part an `Enforced by` status covers, and which part it does not.
- **In-process** is what the in-process host (`Seamlineage.Hosting.InProc`) does today.
- **Kafka** and **Event Hubs** say how the item maps to Apache Kafka and to the Kafka endpoint of Azure Event Hubs.
  These are descriptions for whoever builds that host. No such host exists, and nothing here has been tested against
  either product. `Check before relying on it` marks what the linked vendor documentation does not settle.

### The mapping in short

| Envelope | Kafka record, on both products |
|---|---|
| `payload` | The record's value (its body), in the wire format |
| `correlationId`, `idempotencyKey`, `orderingKey`, `schemaVersion` | Record headers |
| `orderingKey` | Also the record's key, which picks the partition; `null` means no key and no ordering promise |

A header is a string key and a **byte array** value on both products, so a host must write header values as text it
can read back. On Event Hubs, a consumer using AMQP rather than Kafka sees those headers as untyped bytes
([exchanging events between protocols](https://learn.microsoft.com/en-us/azure/event-hubs/event-hubs-exchange-events-different-protocols#event-user-properties)).

## A stage may assume

### S1. Its input and its context are all it needs, and all it may use

A stage is a pure function: the same input and the same context give the same output and the same effects, in the same
order. It does no I/O, reads no clock, and uses no randomness. In return it may assume that nothing else affects its
result: not the host, the machine, or what ran before.

- **Status:** Not yet enforced
- **In-process:** Nothing stops an impure stage. The architecture check (`Architecture` in `Seamlineage.Testing`) looks
  at **assembly references** only. It keeps hosting and third-party packages out of product code, but the base class
  library is always allowed, and that includes the system clock, GUIDs, `Random`, files and the network. Examples run
  with a fixed context, so they catch an impurity only when it changes the output of a case.
- **Kafka:** Nothing to map. Purity is what makes it safe to run a stage again on a redelivered message (H3, H5).
- **Event Hubs:** As Kafka.

### S2. It is given payloads, never envelopes

A stage's input is the payload of its incoming edge and its output is the payload of its outgoing edge. Hosts create
and read envelopes. Of the envelope's fields, a stage sees only the correlation id, through its context (S3).

- **Status:** Enforced by `IStage<TIn, TOut>`
- **Covers:** The whole statement, by its signature: `Run` takes the input and a `StageContext`, and neither carries an
  envelope.
- **In-process:** The host wraps each payload in an envelope only to record it. The next stage gets the previous
  stage's output object itself.
- **Kafka:** The host decodes the record's value into the stage's input type and keeps the headers to itself.
- **Event Hubs:** As Kafka.

### S3. The clock and the correlation id come from its context

`StageContext` holds the correlation id of the run and the time, `Now`. Both are the same for every stage of a run in
one process. A stage that needs the time uses `Now`.

- **Status:** Enforced by `HostAssumptionsTests.Every_stage_of_a_run_sees_the_same_clock_and_correlation_id`, `InProcRunnerTests.Gives_stages_the_hosts_clock_and_the_correlation_id`
- **Covers:** What the in-process host supplies. Not covered: a stage that reads the system clock anyway (S1), and the
  clock of a run spread over several processes (S4).
- **In-process:** The host reads its `TimeProvider` once, before the first stage, and gives every stage the same
  context. `Now` is therefore when the run started, not when the stage did.
- **Kafka:** The correlation id travels in the `correlationId` header, so every process can supply it. The clock does
  not travel: see S4.
- **Event Hubs:** As Kafka.

### S4. The clock across processes

May a stage assume that `Now` is the same for every stage of a run when the stages run in different processes, or the
same when its message is redelivered? This is undecided, so a stage may not assume it.

- **Status:** Open point
- **In-process:** The question does not arise within a run: there is one process, and one reading of the clock (S3).
- **Facts:** The envelope has no time field, so a host that receives a message cannot tell what `Now` was for the
  earlier stages, or for an earlier attempt at the same message. A distributed host cannot promise either today.
- **Consequence:** Under the effects rule (H5) a failed message is redelivered and the stage runs again. If that second
  run sees a different `Now`, a pure stage may still return a different output, or different effects, **under the same
  idempotency key and the same effect keys**. A consumer or handler that ignores repeats would keep one version while
  another part of the system has acted on the other. This must be settled before roadmap step 7 (the Kafka host).
- **Kafka:** A record has a timestamp of its own ([introduction](https://kafka.apache.org/intro/)). This spec gives it
  no meaning, and it is not the run's `Now`.
- **Event Hubs:** An event also has a service-side timestamp of when it was accepted
  ([features](https://learn.microsoft.com/en-us/azure/event-hubs/event-hubs-features#partitions)). The same applies.
  Which timestamp a Kafka client sees on this endpoint: check before relying on it.

## Every host must provide

### H1. Deterministic serialization

Payloads and envelopes are written in the one wire format ([examples.md](examples.md#wire-format)). The same value
written twice by the same implementation gives the same bytes. Between implementations the promise is weaker: the
same value gives JSON-equal documents, not identical bytes.

- **Status:** Enforced by `HostAssumptionsTests.A_replay_with_the_same_input_correlation_id_and_clock_records_identical_lines_and_promotes_the_same_example`, `GraphTests.Wire_json_uses_camel_case_names_and_enum_values`, `WireJsonTests.Writes_apostrophes_html_characters_and_non_ascii_text_as_themselves`
- **Covers:** The C# implementation: identical envelope lines when a run is replayed in one process, and the wire
  format's names, enum values and escaping. Not covered: other languages (there are none yet), another .NET version,
  and a payload that holds an unordered collection, whose items are written in whatever order it gives them.
- **In-process:** Everything is written with `WireJson.Options`; recordings use the same options on one line.
- **Kafka:** The value is the payload's JSON as UTF-8 bytes. Kafka treats it as opaque bytes, so it arrives as written.
- **Event Hubs:** The body is likewise uninterpreted bytes
  ([exchanging events between protocols](https://learn.microsoft.com/en-us/azure/event-hubs/event-hubs-exchange-events-different-protocols#event-body)).
  Size differs: Microsoft says to keep the client's `max.request.size` below 1,046,528 bytes, which is less than its
  default, because the connection is closed when a request exceeds it
  ([client configurations](https://learn.microsoft.com/en-us/azure/event-hubs/apache-kafka-configurations#producer-only)).

### H2. An idempotency key that is stable across retries

Every message carries the key `<correlationId>:<edge>`, where `<edge>` is `input` or the name of the stage that
produced it. Handling the same message again, or replaying a run with the same correlation id, gives the same key.
Within a run a key names exactly one edge, because every stage of a graph has its own name and none is called `input`,
ignoring case ([manifest.md](manifest.md#stage-names)).

- **Status:** Enforced by `HostAssumptionsTests.A_replay_with_the_same_input_correlation_id_and_clock_records_identical_lines_and_promotes_the_same_example`, `InProcRunnerTests.Records_one_envelope_per_edge_in_graph_order`, `GraphTests.Refuses_two_stages_with_the_same_name_however_the_graph_is_made`, `GraphTests.Refuses_stage_names_that_differ_only_in_case_showing_both_spellings`, `GraphTests.Refuses_a_stage_named_input_in_any_letter_case`, `CliTests.A_manifest_with_a_repeated_or_reserved_stage_name_is_one_line_exit_2_and_nothing_written`, `FixturePromoterTests.Refuses_a_folder_that_is_not_a_clean_recording_naming_the_file_and_writing_nothing`
- **Covers:** The form of the key, that a replay repeats it, and the stage names: a .NET `Graph` that breaks the rule
  cannot be made, and a manifest or a recording that breaks it is refused when it is read. Not covered: that the caller
  gives each run its own correlation id. Two runs that share one share their keys.
- **In-process:** The key is derived from the correlation id the caller passes. The `run` command makes a **new** run id
  each time and uses it as the correlation id, so running the command again is a new run with new keys, not a retry.
- **Kafka:** The key travels in the `idempotencyKey` header. It is not the record's key, which is the ordering key (H4).
  Kafka's idempotent producer is something else: it stops the producer's own resends from being stored twice
  ([design](https://kafka.apache.org/41/design/design/)) and knows nothing of this key.
- **Event Hubs:** As Kafka.

### H3. At-least-once delivery, with repeats ignored by key

A message is never lost, but may arrive more than once. The host must therefore handle a repeat safely, using the
idempotency key (H2). It may skip a message as a repeat only when it **finished** handling it before. One that failed
part-way must be handled again, as H5 says.

- **Status:** Not yet enforced
- **In-process:** Nothing is delivered: each output is handed to the next stage by a method call, once. There is no
  retry, and nothing looks for repeats. A run that fails is not resumed.
- **Kafka:** At-least-once is what a consumer gets when it saves its position (commits its offset) after processing
  ([design](https://kafka.apache.org/41/design/design/)). The Java consumer's default, `enable.auto.commit=true`,
  commits periodically in the background
  ([consumer configuration](https://kafka.apache.org/41/configuration/consumer-configs/)), so a host turns that off and
  commits as H5 says. "Redelivered" means a consumer reads again from the last committed offset, which can repeat later
  messages of that partition too. "Never lost" holds only while the topic's retention outlasts the consumer's
  delay (N3).
- **Event Hubs:** Delivery is at-least-once, and Microsoft tells consumers to expect repeats
  ([overview](https://learn.microsoft.com/en-us/azure/event-hubs/azure-event-hubs-apache-kafka-overview#idempotency)).
  Kafka consumer groups store their offsets in the service, separately from Event Hubs' own consumer groups
  ([FAQ](https://learn.microsoft.com/en-us/azure/event-hubs/apache-kafka-frequently-asked-questions)).

### H4. Order within an ordering key, and only there

Messages on one edge with the same `orderingKey` are processed in the order they were produced. Messages with
different keys, or with none (`null`), have no order between them (N2).

- **Status:** Not yet enforced
- **In-process:** The ordering key is always `null`, and there is no way for a graph to declare one. Stages run one
  after another on one message, so nothing can be out of order, but that is not a promise about any other host.
- **Kafka:** The ordering key is the record's key. Records with the same key go to the same partition, and a partition
  is read in the order it was written ([introduction](https://kafka.apache.org/intro/)). Adding partitions can change
  which partition a key goes to ([operations](https://kafka.apache.org/41/operations/basic-kafka-operations/)), so order
  across that change is not kept. The host must also process a partition's messages in order; reading them in order is
  not enough.
- **Event Hubs:** The same, by partition key. The partition count can be raised only in the premium and dedicated tiers,
  and raising it changes the mapping of keys to partitions
  ([features](https://learn.microsoft.com/en-us/azure/event-hubs/event-hubs-features#number-of-partitions)). Whether a
  Kafka client and an AMQP client put the same key in the same partition: check before relying on it.

### H5. Effects are carried out before the output is published

This is the rule for every host that executes effects. For each message, in this order:

1. the stage runs and returns its output and its effects;
2. the host carries out the effects;
3. the host publishes the output;
4. the host commits its position in the input.

If any step fails, the whole message is redelivered and the stage runs again. Effects may therefore repeat, including
ones that succeeded the first time. So each effect carries a stable key, `<correlationId>:<stage>:<effect index>`, where
the index is the effect's place in the list the stage returned, and its handler must be **idempotent by that key**.

The key names the same effect each time only if the stage returns the same effects in the same order, which depends on
purity (S1) and on the open point about the clock (S4).

- **Status:** Not yet enforced
- **In-process:** Today's behaviour is different, because the host has no effect handlers. A stage that returns any
  effect makes the run throw, before that stage's edge is recorded. The edges of earlier stages stay recorded. Nothing
  is carried out, no effect key is made, and there is no redelivery. Both halves are tested
  (`InProcRunnerTests.Refuses_to_continue_when_a_stage_emits_an_effect_no_handler_exists_for` and
  `HostAssumptionsTests.An_effect_from_a_later_stage_stops_the_run_with_the_earlier_edges_recorded_and_its_own_not`),
  but they hold today's refusal, not the rule above.
- **Kafka:** Step 3 is a produce that the broker has acknowledged, and step 4 is an offset commit made by the host, not
  automatically (H3). A failure between 3 and 4 publishes the output twice, with the same idempotency key (H2). A Kafka
  transaction can join steps 3 and 4 but not step 2, so it does not remove the need for idempotent handlers; see N1.
- **Event Hubs:** The same steps.

### H6. Shared state changes only by compare-and-swap

The only shared state a graph may use is keyed and versioned. A write names the version it expects to replace (0 means
the key must not exist yet) and is refused, changing nothing, if the stored version is different.

- **Status:** Not yet enforced
- **In-process:** `IStateStore` states this contract, but nothing implements it and no test covers it. How a stage gets
  state is not defined either: `IStage` receives only its input and its context, and no host reads or writes state.
- **Kafka:** Not provided by the message bus. A host needs a separate store with a conditional write, for example
  Postgres or Cosmos DB. A compacted topic keeps the latest value of each key, but that is not a compare-and-swap.
- **Event Hubs:** As Kafka. [Log compaction](https://learn.microsoft.com/en-us/azure/event-hubs/event-hubs-features#log-compaction)
  exists there too, with the same limit.

### H7. What a host does with the schema version

What must a host do when a message's `schemaVersion` is not the one the reader was built for? This is undecided.

- **Status:** Open point
- **In-process:** The version is stamped on the envelope of every stage's output. The `input` edge is always stamped 1.
  Nothing reads it. Payloads pass between stages as objects, so nothing is decoded on the way; JSON is decoded only when
  the `run` command reads its input and when examples are run.
- **Facts:** [manifest.md](manifest.md) says a stage's version is bumped on breaking changes only, so an added field
  need not change it. When a payload does not match the reader's type, `WireJson.Options` behaves like this **today**:

  | The payload has | What happens |
  |---|---|
  | An unknown extra field | Ignored |
  | A missing field, or one that was renamed | **Silent**: the field gets its type's default, 0 or `null`, even when it is declared non-nullable |
  | A field whose type changed | Often throws, for example text where a number is expected, but not always: see the known silent cases below |
  | An enum name the reader does not know | Throws |
  | A number where an enum name is expected | **Silent**: accepted, even when no enum value has that number |

  Known type changes that decode **silently** (there may be others):

  - A number in quotes, read by a number field, is read as the number.
  - A field changed from one record type to another decodes as the new record. Fields the payload does not have get
    their defaults, as in the "missing field" row, so all of the old data can be lost.
  - A `localdatetime` field changed to `datetime` is accepted. The payload has no offset, so the offset is taken from
    the reading machine's time zone, and the same payload can give different values on different machines.

  `SchemaDecodingTodayTests` holds these facts. They record what the code does now and are **not a compatibility
  promise**.
- **Consequence:** An added field is safe for an older reader. The other changes are not safe by themselves: some stop
  the reader, and the silent ones can give it wrong data, or data that differs from one machine to another. A type
  change can do either, so the absence of an error does not show that a payload was read correctly. A
  newer reader given an older payload is the "missing field" case.
- **Kafka:** The version travels in the `schemaVersion` header. Records stay in a topic after they are read, for as long
  as the topic's retention says ([introduction](https://kafka.apache.org/intro/)), so a new reader can meet old versions.
- **Event Hubs:** The same. Retention is at most 7 days in the standard tier and 90 days in premium and dedicated
  ([features](https://learn.microsoft.com/en-us/azure/event-hubs/event-hubs-features#event-retention)).

### H8. Every edge can be recorded

A host can record the envelope of every edge of a run, in the format of [recordings.md](recordings.md), so any output
can be traced back and any stage's input and output promoted to an example.

- **Status:** Enforced by `InProcRunnerTests.Records_one_envelope_per_edge_in_graph_order`, `InProcRunnerTests.Stamps_each_edge_with_its_stage_schema_version`, `HostAssumptionsTests.An_effect_from_a_later_stage_stops_the_run_with_the_earlier_edges_recorded_and_its_own_not`, `HostAssumptionsTests.A_replay_with_the_same_input_correlation_id_and_clock_records_identical_lines_and_promotes_the_same_example`
- **Covers:** The in-process host: a finished run, a run stopped by an effect, and a replay into the same recording. Not
  covered: any other host.
- **In-process:** Recording is not optional. Each edge is recorded as soon as its stage returns, so a failed run leaves
  the edges before the failure. Recording into a folder that already holds a recording **adds** lines to it, and promote
  reads the last non-empty line of each file. After a replay that is the replay's line; if different runs of the
  same graph share a folder, it is the latest run's. If the graph's stages changed in between, an edge number or name
  usually repeats, and promote then refuses the folder ([recordings.md](recordings.md#a-clean-recording)).
- **Kafka:** A recorder can be one more consumer group on each edge's topic, writing key, headers and value back into an
  envelope. Redelivery means it can record the same message twice (H3); the idempotency key tells the copies apart from
  new messages. The topics alone are not a lasting record, because retention removes old records (H7).
- **Event Hubs:** The same. [Capture](https://learn.microsoft.com/en-us/azure/event-hubs/event-hubs-capture-overview)
  can archive events to storage, but in its own file format, not as a recording.

## Not guaranteed

### N1. Exactly-once

No host promises that a stage runs once per message, that an effect is carried out once, or that an output is published
once. What replaces it is at-least-once delivery with stable keys (H2, H3, H5).

- **Status:** Not yet enforced
- **In-process:** A stage does run once per run, because there is no retry. Nothing warns a stage or an effect type that
  would break if repeated.
- **Kafka:** Kafka offers exactly-once processing for work that stays inside Kafka, through its transactional producer
  and consumers that read only committed messages ([design](https://kafka.apache.org/41/design/design/)). An effect on
  the outside world is not part of that transaction. Do not rely on these features.
- **Event Hubs:** Do not rely on them here either. Microsoft's own pages disagree: one says transactions are in public
  preview in the premium and dedicated tiers
  ([transactions](https://learn.microsoft.com/en-us/azure/event-hubs/apache-kafka-transactions)), another lists
  transactions and exactly-once as not supported
  ([client configurations](https://learn.microsoft.com/en-us/azure/event-hubs/apache-kafka-configurations#configuration-not-supported)).

### N2. Global ordering

No host promises an order between messages with different ordering keys, between messages with no key, between runs, or
between edges.

- **Status:** Not yet enforced
- **In-process:** One run is strictly in order, one stage after another. A stage that relies on that will break on
  another host.
- **Kafka:** Order holds within a partition only, not across a topic's partitions
  ([introduction](https://kafka.apache.org/intro/)).
- **Event Hubs:** The same. Without a partition key, events are spread over the partitions in turn
  ([features](https://learn.microsoft.com/en-us/azure/event-hubs/event-hubs-features#mapping-of-events-to-partitions)).

### N3. Timing

No host promises when a stage runs, how long after the previous one, how long a message waits, or how close `Now` is to
the real time when the stage runs.

- **Status:** Not yet enforced
- **In-process:** Each stage starts as soon as the previous one returns, with no time limit. `Now` is when the run
  started, so it falls further behind the longer a run takes (S3).
- **Kafka:** A message can wait for as long as its consumer is behind or stopped, and is lost to that consumer if
  retention removes it first.
- **Event Hubs:** The same, with the retention limits given in H7.
