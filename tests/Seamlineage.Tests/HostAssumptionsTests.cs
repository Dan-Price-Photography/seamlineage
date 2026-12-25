using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Seamlineage.Contracts;
using Seamlineage.Hosting.InProc;
using Seamlineage.Testing;

namespace Seamlineage.Tests;

/// <summary>The items of spec/assumptions.md that are cheap to check on the in-process host.</summary>
public class HostAssumptionsTests
{
    private static readonly DateTimeOffset Noon = new(2026, 3, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_replay_with_the_same_input_correlation_id_and_clock_records_identical_lines_and_promotes_the_same_example()
    {
        using var dir = new TempDir();
        var recording = Path.Combine(dir.Path, "run-1");
        // The first stage puts the clock and the correlation id in its output, so a replay that changed either would show.
        var graph = Graph.Start<Garden.Packet>("garden")
            .Then("label", "Writes when and in which run the packet was sown.", new Label())
            .Then("copy", "Copies the label.", new Copy())
            .Build();
        void Run() => new InProcRunner(new EdgeRecorder(recording), new FixedClock(Noon)).Run(graph, Garden.Sample, "run-1");

        Run();
        var first = Lines(recording);
        FixturePromoter.Promote(recording, "copy", "first", dir.Path);
        Run();
        var both = Lines(recording);
        FixturePromoter.Promote(recording, "copy", "replayed", dir.Path);

        Assert.Equal(["00-input.jsonl", "01-label.jsonl", "02-copy.jsonl"], first.Keys);
        Assert.Equal(["run-1:input", "run-1:label", "run-1:copy"], first.Values.Select(lines => Key(Assert.Single(lines))));
        Assert.Equal(first.Keys, both.Keys);
        foreach (var (file, lines) in both)
            Assert.Equal([first[file][0], first[file][0]], lines);
        foreach (var file in new[] { "input.json", "expected.json" })
        {
            Assert.Equal(
                File.ReadAllBytes(Path.Combine(dir.Path, "copy", "first", file)),
                File.ReadAllBytes(Path.Combine(dir.Path, "copy", "replayed", file)));
        }
    }

    [Fact]
    public void Every_stage_of_a_run_sees_the_same_clock_and_correlation_id()
    {
        using var dir = new TempDir();
        var seen = new List<StageContext>();
        var graph = Graph.Start<Garden.Packet>("garden")
            .Then("first", "Notes its context.", new Spy(seen))
            .Then("second", "Notes its context.", new Spy(seen))
            .Build();

        new InProcRunner(new EdgeRecorder(dir.Path), new AdvancingClock(Noon)).Run(graph, Garden.Sample, "run-1");

        Assert.Equal([new StageContext("run-1", Noon), new StageContext("run-1", Noon)], seen);
    }

    [Fact]
    public void An_effect_from_a_later_stage_stops_the_run_with_the_earlier_edges_recorded_and_its_own_not()
    {
        using var dir = new TempDir();
        var graph = Graph.Start<Garden.Packet>("garden")
            .Then("sow", "Decides how big each row is.", new Garden.Sow())
            .Then("water", "Asks for the bed to be watered.", new Water())
            .Build();

        Assert.Throws<InvalidOperationException>(
            () => new InProcRunner(new EdgeRecorder(dir.Path), new FixedClock(Noon)).Run(graph, Garden.Sample, "run-1"));

        Assert.Equal(["00-input.jsonl", "01-sow.jsonl"], Lines(dir.Path).Keys);
    }

    // The lines of each edge file, by file name in edge order.
    private static SortedDictionary<string, string[]> Lines(string recording) =>
        new(Directory.GetFiles(recording).ToDictionary(f => Path.GetFileName(f), File.ReadAllLines), StringComparer.Ordinal);

    private static string? Key(string line)
    {
        using var envelope = JsonDocument.Parse(line);
        return envelope.RootElement.GetProperty("idempotencyKey").GetString();
    }

    private sealed record Tag(string Text);

    private sealed class Label : IStage<Garden.Packet, Tag>
    {
        public StageResult<Tag> Run(Garden.Packet input, StageContext context) =>
            StageResult<Tag>.Pure(new Tag($"{context.CorrelationId} {context.Now:O}"));
    }

    private sealed class Copy : IStage<Tag, Tag>
    {
        public StageResult<Tag> Run(Tag input, StageContext context) => StageResult<Tag>.Pure(input);
    }

    private sealed class Spy(List<StageContext> seen) : IStage<Garden.Packet, Garden.Packet>
    {
        public StageResult<Garden.Packet> Run(Garden.Packet input, StageContext context)
        {
            seen.Add(context);
            return StageResult<Garden.Packet>.Pure(input);
        }
    }

    private sealed record WaterBed : Effect;

    private sealed class Water : IStage<Garden.Bed, Garden.Bed>
    {
        public StageResult<Garden.Bed> Run(Garden.Bed input, StageContext context) => new(input, [new WaterBed()]);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // An hour later on every read, so a host that read the clock twice in a run would be caught.
    private sealed class AdvancingClock(DateTimeOffset start) : TimeProvider
    {
        private int _reads;

        public override DateTimeOffset GetUtcNow() => start.AddHours(_reads++);
    }
}

/// <summary>
/// How <see cref="WireJson.Options"/> decodes a payload whose shape differs from the reader's type. This records
/// today's behaviour only, as evidence for the open point on schema versions in spec/assumptions.md. It is not a
/// compatibility promise: settling that point may change any of it.
/// </summary>
public class SchemaDecodingTodayTests
{
    private sealed record Row(string Name, int Count, Garden.Size Size);

    private static Row Read(string json) => JsonSerializer.Deserialize<Row>(json, WireJson.Options)!;

    [Fact]
    public void Today_an_unknown_extra_field_is_ignored() =>
        Assert.Equal(new Row("pea", 12, Garden.Size.Large), Read("""{ "name": "pea", "count": 12, "size": "large", "colour": "green" }"""));

    [Fact]
    public void Today_a_missing_field_decodes_silently_to_its_types_default() =>
        Assert.Equal(new Row(null!, 0, Garden.Size.Small), Read("{}"));

    [Fact]
    public void Today_a_renamed_field_decodes_silently_to_its_types_default() =>
        Assert.Equal(new Row(null!, 0, Garden.Size.Large), Read("""{ "title": "pea", "total": 12, "size": "large" }"""));

    [Theory]
    [InlineData("""{ "name": 7, "count": 12, "size": "large" }""")]
    [InlineData("""{ "name": "pea", "count": "a dozen", "size": "large" }""")]
    [InlineData("""{ "name": "pea", "count": [12], "size": "large" }""")]
    [InlineData("""{ "name": "pea", "count": 12, "size": "huge" }""")]
    public void Today_some_changed_types_and_an_unknown_enum_name_throw(string json) =>
        Assert.Throws<JsonException>(() => Read(json));

    [Fact]
    public void Today_a_number_in_quotes_and_an_undefined_enum_number_decode_without_an_error() =>
        Assert.Equal(new Row("pea", 12, (Garden.Size)99), Read("""{ "name": "pea", "count": "12", "size": 99 }"""));

    private sealed record Tray(int Cells);

    private sealed record Holder(Tray Item);

    [Fact]
    public void Today_a_field_changed_to_another_record_type_decodes_silently_to_that_records_defaults() =>
        Assert.Equal(new Holder(new Tray(0)), JsonSerializer.Deserialize<Holder>("""{ "item": { "name": "pea" } }""", WireJson.Options));

    private sealed record Sown(DateTimeOffset At);

    // The offset comes from the reading machine's time zone, so only the wall-clock time is the same everywhere.
    [Fact]
    public void Today_a_date_time_without_an_offset_is_accepted_where_an_offset_is_expected() =>
        Assert.Equal(
            new DateTime(2026, 7, 1, 9, 0, 0),
            JsonSerializer.Deserialize<Sown>("""{ "at": "2026-07-01T09:00:00" }""", WireJson.Options)!.At.DateTime);
}

/// <summary>
/// Every test or type cited as enforcing an item of spec/assumptions.md exists. This cannot tell whether the citation
/// covers the statement; a reviewer compares the two.
/// </summary>
public partial class AssumptionCitationTests
{
    private const string StatusStart = "- **Status:** ";

    private static readonly Assembly[] Cited =
        [typeof(Graph).Assembly, typeof(InProcRunner).Assembly, typeof(Architecture).Assembly, typeof(AssumptionCitationTests).Assembly];

    [Fact]
    public void Every_test_or_type_cited_on_a_status_line_exists()
    {
        var doc = Path.Combine(RepoPaths.FindAbove("Seamlineage.slnx"), "spec", "assumptions.md");
        var statuses = File.ReadLines(doc)
            .Where(line => line.StartsWith(StatusStart, StringComparison.Ordinal))
            .Select(line => line[StatusStart.Length..])
            .ToList();

        // A status in any other form would escape the check below.
        Assert.All(statuses, status => Assert.Matches("^(Enforced by `[^`]+`(, `[^`]+`)*|Not yet enforced|Open point)$", status));
        var citations = statuses.SelectMany(status => Citation().Matches(status)).Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(citations);
        Assert.All(citations, c => Assert.True(Exists(c), $"spec/assumptions.md cites `{c}`, which does not exist."));
    }

    // `Class.Test_method`, which must be a test, or a type, written as in C#: `IStage<TIn, TOut>`.
    private static bool Exists(string citation)
    {
        if (citation.Split('.') is [var testClass, var method])
        {
            return typeof(AssumptionCitationTests).Assembly.GetTypes()
                .Where(t => t.Name == testClass)
                .SelectMany(t => t.GetMethods())
                .Any(m => m.Name == method && m.GetCustomAttribute<FactAttribute>() is not null);
        }
        var name = citation.Split('<');
        var clrName = name.Length == 1 ? citation : $"{name[0]}`{name[1].Split(',').Length}";
        return Cited.SelectMany(a => a.GetTypes()).Any(t => t.Name == clrName);
    }

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex Citation();
}
