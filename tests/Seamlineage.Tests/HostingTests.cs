using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Seamlineage.Cli;
using Seamlineage.Contracts;
using Seamlineage.Hosting.InProc;
using Seamlineage.Testing;

namespace Seamlineage.Tests;

public class InProcRunnerTests
{
    [Fact]
    public void Runs_every_stage_and_returns_the_last_output()
    {
        using var dir = new TempDir();

        var output = new InProcRunner(new EdgeRecorder(dir.Path)).Run(Garden.Define(), Garden.Sample, "run-1");

        Assert.Equal(new Garden.Tally(Rows: 2, Large: 1), output);
    }

    [Fact]
    public void Records_one_envelope_per_edge_in_graph_order()
    {
        using var dir = new TempDir();

        new InProcRunner(new EdgeRecorder(dir.Path)).Run(Garden.Define(), Garden.Sample, "run-1");

        Assert.Equal(
            ["00-input.jsonl", "01-sow.jsonl", "02-count.jsonl"],
            Directory.GetFiles(dir.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var envelope = JsonNode.Parse(File.ReadAllLines(Path.Combine(dir.Path, "01-sow.jsonl")).Single())!;
        Assert.Equal("run-1", (string?)envelope["correlationId"]);
        Assert.Equal("run-1:sow", (string?)envelope["idempotencyKey"]);
        Assert.Null(envelope["orderingKey"]);
        Assert.Equal(1, (int?)envelope["schemaVersion"]);
        Assert.Equal(2, envelope["payload"]!["rows"]!.AsArray().Count);
    }

    [Fact]
    public void Stamps_each_edge_with_its_stage_schema_version()
    {
        using var dir = new TempDir();

        new InProcRunner(new EdgeRecorder(dir.Path)).Run(Garden.Define(), Garden.Sample, "run-1");

        var envelope = JsonNode.Parse(File.ReadAllLines(Path.Combine(dir.Path, "02-count.jsonl")).Single())!;
        Assert.Equal(2, (int?)envelope["schemaVersion"]);
        Assert.Equal("""{"rows":2,"large":1}""", envelope["payload"]!.ToJsonString());
    }

    [Fact]
    public void Gives_stages_the_hosts_clock_and_the_correlation_id()
    {
        using var dir = new TempDir();
        var clock = new FixedClock(new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero));
        var graph = Graph.Start<Garden.Packet>("test").Then("stamp", "Notes when and in which run it ran.", new Stamp()).Build();

        var output = new InProcRunner(new EdgeRecorder(dir.Path), clock).Run(graph, Garden.Sample, "run-7");

        Assert.Equal("run-7 2026-03-04T05:06:07.0000000+00:00", output);
    }

    [Fact]
    public void Refuses_to_continue_when_a_stage_emits_an_effect_no_handler_exists_for()
    {
        using var dir = new TempDir();
        var graph = Graph.Start<Garden.Packet>("test").Then("noisy", "Emits an effect nothing handles.", new EmitsEffect()).Build();

        var ex = Assert.Throws<InvalidOperationException>(
            () => new InProcRunner(new EdgeRecorder(dir.Path)).Run(graph, Garden.Sample, "run-1"));

        Assert.Contains(nameof(UnhandledEffect), ex.Message);
    }

    private sealed record UnhandledEffect : Effect;

    private sealed class EmitsEffect : IStage<Garden.Packet, Garden.Packet>
    {
        public StageResult<Garden.Packet> Run(Garden.Packet input, StageContext context) => new(input, [new UnhandledEffect()]);
    }

    private sealed class Stamp : IStage<Garden.Packet, string>
    {
        public StageResult<string> Run(Garden.Packet input, StageContext context) =>
            StageResult<string>.Pure($"{context.CorrelationId} {context.Now:O}");
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

public class FixturePromoterTests
{
    [Fact]
    public void Turns_a_stages_recorded_input_and_output_into_a_fixture_case()
    {
        using var recordings = new TempDir();
        using var fixtures = new TempDir();
        new InProcRunner(new EdgeRecorder(recordings.Path)).Run(Garden.Define(), Garden.Sample, "run-1");

        FixturePromoter.Promote(recordings.Path, "count", "from-recording", fixtures.Path);

        var caseDir = Path.Combine(fixtures.Path, "count", "from-recording");
        var recordedInput = JsonNode.Parse(File.ReadAllLines(Path.Combine(recordings.Path, "01-sow.jsonl")).Last())!["payload"];
        var recordedOutput = JsonNode.Parse(File.ReadAllLines(Path.Combine(recordings.Path, "02-count.jsonl")).Last())!["payload"];
        Assert.True(JsonNode.DeepEquals(recordedInput, JsonNode.Parse(File.ReadAllText(Path.Combine(caseDir, "input.json")))));
        Assert.True(JsonNode.DeepEquals(recordedOutput, JsonNode.Parse(File.ReadAllText(Path.Combine(caseDir, "expected.json")))));
    }

    [Fact]
    public void A_promoted_case_passes_as_an_example()
    {
        using var recordings = new TempDir();
        using var fixtures = new TempDir();
        new InProcRunner(new EdgeRecorder(recordings.Path)).Run(Garden.Define(), Garden.Sample, "run-1");

        FixturePromoter.Promote(recordings.Path, "sow", "from-recording", fixtures.Path);

        Seamlineage.Testing.Fixtures.Verify(Garden.Define(), fixtures.Path, "sow", "from-recording");
    }

    [Fact]
    public void Promotes_the_first_stage_from_the_graph_input()
    {
        using var recordings = new TempDir();
        using var fixtures = new TempDir();
        new InProcRunner(new EdgeRecorder(recordings.Path)).Run(Garden.Define(), Garden.Sample, "run-1");

        FixturePromoter.Promote(recordings.Path, "sow", "first", fixtures.Path);

        var input = JsonNode.Parse(File.ReadAllText(Path.Combine(fixtures.Path, "sow", "first", "input.json")))!;
        Assert.Equal("pea", (string?)input["seeds"]![0]!["name"]);
    }

    [Fact]
    public void Refuses_a_stage_the_recording_does_not_have()
    {
        using var recordings = new TempDir();
        using var fixtures = new TempDir();
        new InProcRunner(new EdgeRecorder(recordings.Path)).Run(Garden.Define(), Garden.Sample, "run-1");

        var prune = Assert.Throws<InvalidDataException>(() => FixturePromoter.Promote(recordings.Path, "prune", "x", fixtures.Path));
        Assert.Throws<InvalidDataException>(() => FixturePromoter.Promote(recordings.Path, "input", "x", fixtures.Path));

        Assert.Equal($"No recorded output for stage 'prune' in {recordings.Path}. It recorded: sow, count.", prune.Message);
        Assert.Empty(Directory.GetFileSystemEntries(fixtures.Path));
    }

    [Theory]
    [MemberData(nameof(MalformedRecording.Shapes), MemberType = typeof(MalformedRecording))]
    public void Refuses_a_folder_that_is_not_a_clean_recording_naming_the_file_and_writing_nothing(string shape)
    {
        using var dir = new TempDir();
        var recordings = Path.Combine(dir.Path, "run-1");
        var fixtures = Path.Combine(dir.Path, "fixtures");
        var faulty = MalformedRecording.Make(shape, recordings);

        var error = Assert.Throws<InvalidDataException>(() => FixturePromoter.Promote(recordings, "count", "x", fixtures));

        Assert.All(faulty, file => Assert.Contains(Path.Combine(recordings, file), error.Message));
        Assert.DoesNotContain("\n", error.Message);
        Assert.DoesNotContain("(Parameter", error.Message);
        Assert.False(Directory.Exists(fixtures));
    }

    [Fact]
    public void Promotes_a_recorded_stage_of_a_run_that_stopped_partway()
    {
        using var dir = new TempDir();
        var recordings = Path.Combine(dir.Path, "run-1");
        var graph = Graph.Start<Garden.Packet>("garden")
            .Then("sow", "Decides how big each row is.", new Garden.Sow())
            .Then("fail", "Stops the run.", new Fails())
            .Build();
        Assert.Throws<InvalidOperationException>(() => new InProcRunner(new EdgeRecorder(recordings)).Run(graph, Garden.Sample, "run-1"));

        FixturePromoter.Promote(recordings, "sow", "partway", dir.Path);

        Seamlineage.Testing.Fixtures.Verify(Garden.Define(), dir.Path, "sow", "partway");
    }

    private sealed class Fails : IStage<Garden.Bed, Garden.Bed>
    {
        public StageResult<Garden.Bed> Run(Garden.Bed input, StageContext context) => throw new InvalidOperationException("Stopped.");
    }
}

public class InProcHostTests
{
    [Fact]
    public void Manifest_writes_the_graphs_manifest()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "graph.manifest.json");

        var exit = InProcHost.Main(["manifest", path], Garden.Define(), TextWriter.Null, TextWriter.Null);

        Assert.Equal(0, exit);
        Assert.Equal(GraphManifest.Generate(Garden.Define()), File.ReadAllText(path));
    }

    [Fact]
    public void Run_records_a_run_from_an_input_file_and_promote_turns_it_into_an_example()
    {
        using var dir = new TempDir();
        var input = dir.Write("input.json", """{ "seeds": [ { "name": "pea", "count": 12 } ] }""");
        var recordings = Path.Combine(dir.Path, "recordings");
        var fixtures = Path.Combine(dir.Path, "fixtures");

        Assert.Equal(0, InProcHost.Main(["run", input, recordings], Garden.Define(), TextWriter.Null, TextWriter.Null));
        var run = Assert.Single(Directory.GetDirectories(recordings));
        Assert.Equal(0, InProcHost.Main(["promote", run, "count", "one-large-row", fixtures], Garden.Define(), TextWriter.Null, TextWriter.Null));

        Assert.Equal("""{"rows":1,"large":1}""", JsonNode.Parse(File.ReadAllText(Path.Combine(fixtures, "count", "one-large-row", "expected.json")))!.ToJsonString());
    }

    [Fact]
    public void Prints_usage_and_exits_2_for_an_unknown_command()
    {
        var stderr = new StringWriter();

        Assert.Equal(2, InProcHost.Main(["frobnicate"], Garden.Define(), TextWriter.Null, stderr));
        Assert.Contains("usage:", stderr.ToString());
    }
    private static (int Exit, string Out, string Err) Host(string[] args, Func<string, object?>? readInput = null,
        Func<object, string?>? summarize = null, string? regenerate = null, Func<Type, string>? codePath = null)
    {
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        var exit = InProcHost.Main(args, Garden.Define(), stdout, stderr, codePath, readInput, summarize, regenerate);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    // A host that also accepts a folder: the hook lists it; anything else falls back to reading JSON.
    private static object? ListFolder(string path) =>
        Directory.Exists(path)
            ? new Garden.Packet([.. Directory.GetFiles(path).Order(StringComparer.Ordinal).Select(f => new Garden.Seed(Path.GetFileName(f), 12))])
            : null;

    private static string Summary(object output) => $"{((Garden.Tally)output).Rows} rows, {((Garden.Tally)output).Large} large";

    [Fact]
    public void Run_with_an_input_hook_records_a_folder_under_its_run_id_and_prints_the_summary_before_the_recordings_line()
    {
        using var dir = new TempDir();
        dir.Write("garden/pea", "");
        dir.Write("garden/bean", "");
        var recordings = Path.Combine(dir.Path, "recordings");

        var (exit, stdout, stderr) = Host(["run", Path.Combine(dir.Path, "garden"), recordings], ListFolder, Summary);

        Assert.Equal(0, exit);
        Assert.Equal("", stderr);
        var run = Assert.Single(Directory.GetDirectories(recordings));
        Assert.Matches(new Regex(@"^\d{8}-\d{6}-[0-9a-f]{6}$"), Path.GetFileName(run));
        var input = JsonNode.Parse(File.ReadAllLines(Path.Combine(run, "00-input.jsonl")).Single())!;
        Assert.Equal(Path.GetFileName(run), (string?)input["correlationId"]);
        Assert.Equal(["bean", "pea"], input["payload"]!["seeds"]!.AsArray().Select(s => (string)s!["name"]!));
        Assert.Equal(["2 rows, 2 large", $"Ran 2 stages. Recorded to {run}"], Lines(stdout));
    }

    [Fact]
    public void Run_with_an_input_hook_still_reads_a_json_argument_the_hook_declines()
    {
        using var dir = new TempDir();
        var input = dir.Write("input.json", """{ "seeds": [ { "name": "pea", "count": 12 }, { "name": "bean", "count": 3 } ] }""");
        var recordings = Path.Combine(dir.Path, "recordings");

        var (exit, stdout, _) = Host(["run", input, recordings], ListFolder, Summary);

        Assert.Equal(0, exit);
        var run = Assert.Single(Directory.GetDirectories(recordings));
        Assert.Equal("""{"rows":2,"large":1}""", JsonNode.Parse(File.ReadAllLines(Path.Combine(run, "02-count.jsonl")).Single())!["payload"]!.ToJsonString());
        Assert.Equal(["2 rows, 1 large", $"Ran 2 stages. Recorded to {run}"], Lines(stdout));
    }

    [Fact]
    public void Run_without_a_summary_prints_only_the_recordings_line()
    {
        using var dir = new TempDir();
        var input = dir.Write("input.json", """{ "seeds": [] }""");
        var recordings = Path.Combine(dir.Path, "recordings");

        var (_, stdout, _) = Host(["run", input, recordings]);

        Assert.Equal([$"Ran 2 stages. Recorded to {Assert.Single(Directory.GetDirectories(recordings))}"], Lines(stdout));
    }

    [Fact]
    public void Run_on_a_missing_path_prints_one_line_and_exits_2()
    {
        using var dir = new TempDir();
        var missing = Path.Combine(dir.Path, "offline-share");

        var (exit, stdout, stderr) = Host(["run", missing, Path.Combine(dir.Path, "recordings")], ListFolder);

        Assert.Equal(2, exit);
        Assert.Equal("", stdout);
        var line = Assert.Single(Lines(stderr));
        Assert.StartsWith("run: ", line);
        Assert.Contains("offline-share", line);
        Assert.False(Directory.Exists(Path.Combine(dir.Path, "recordings")));
    }

    [Fact]
    public void Run_on_input_that_is_not_json_prints_one_line_and_exits_2()
    {
        using var dir = new TempDir();
        var input = dir.Write("input.json", "not json");

        var (exit, _, stderr) = Host(["run", input, Path.Combine(dir.Path, "recordings")]);

        Assert.Equal(2, exit);
        Assert.StartsWith("run: ", Assert.Single(Lines(stderr)));
    }

    [Fact]
    public void Manifest_and_promote_io_failures_print_one_line_and_exit_2()
    {
        using var dir = new TempDir();

        var manifest = Host(["manifest", Path.Combine(dir.Path, "no-such-folder", "graph.manifest.json")]);
        var promote = Host(["promote", Path.Combine(dir.Path, "no-such-recording"), "count", "x", Path.Combine(dir.Path, "fixtures")]);

        Assert.Equal(2, manifest.Exit);
        Assert.StartsWith("manifest: ", Assert.Single(Lines(manifest.Err)));
        Assert.Equal(2, promote.Exit);
        Assert.StartsWith("promote: ", Assert.Single(Lines(promote.Err)));
        Assert.DoesNotContain(" at ", manifest.Err + promote.Err);
    }

    [Theory]
    [InlineData("prune")]
    [InlineData("input")]
    public void Promote_of_a_stage_the_recording_does_not_have_prints_one_line_and_exits_2(string stage)
    {
        using var dir = new TempDir();
        var recordings = Path.Combine(dir.Path, "run-1");
        var fixtures = Path.Combine(dir.Path, "fixtures");
        new InProcRunner(new EdgeRecorder(recordings)).Run(Garden.Define(), Garden.Sample, "run-1");

        var (exit, _, stderr) = Host(["promote", recordings, stage, "x", fixtures]);

        Assert.Equal(2, exit);
        var line = Assert.Single(Lines(stderr));
        Assert.StartsWith("promote: ", line);
        Assert.Contains($"'{stage}'", line);
        Assert.Contains("It recorded: sow, count.", line);
        Assert.DoesNotContain(" at ", stderr);
        Assert.DoesNotContain("(Parameter", stderr);
        Assert.False(Directory.Exists(fixtures));
    }

    [Theory]
    [MemberData(nameof(MalformedRecording.Shapes), MemberType = typeof(MalformedRecording))]
    public void Promote_of_a_folder_that_is_not_a_clean_recording_prints_one_line_and_exits_2(string shape)
    {
        using var dir = new TempDir();
        var recordings = Path.Combine(dir.Path, "run-1");
        var fixtures = Path.Combine(dir.Path, "fixtures");
        var faulty = MalformedRecording.Make(shape, recordings);

        var (exit, stdout, stderr) = Host(["promote", recordings, "count", "x", fixtures]);

        Assert.Equal(2, exit);
        var line = Assert.Single(Lines(stderr));
        Assert.StartsWith("promote: ", line);
        Assert.All(faulty, file => Assert.Contains(file, line));
        Assert.DoesNotContain(" at ", stderr);
        Assert.DoesNotContain("(Parameter", stderr);
        Assert.Equal("", stdout);
        Assert.False(Directory.Exists(fixtures));
    }

    // A repo for the garden graph: code for each stage and an example of each.
    private static TempDir Repo()
    {
        var repo = new TempDir();
        repo.Write("src/Garden.cs", "");
        repo.Write("fixtures/sow/a/input.json", "{}");
        repo.Write("fixtures/count/a/input.json", "{}");
        return repo;
    }

    private static string GardenCode(Type _) => "src/Garden.cs";

    private static string[] Check(TempDir repo) =>
    [
        "check",
        "--manifest", Path.Combine(repo.Path, "graph.manifest.json"),
        "--fixtures", Path.Combine(repo.Path, "fixtures"),
        "--out", Path.Combine(repo.Path, "GRAPH.md"),
    ];

    private static string[] ManifestWithGraph(TempDir repo) =>
    [
        "manifest", Path.Combine(repo.Path, "graph.manifest.json"),
        "--graph", Path.Combine(repo.Path, "GRAPH.md"),
        "--fixtures", Path.Combine(repo.Path, "fixtures"),
    ];

    [Fact]
    public void Manifest_with_the_graph_options_writes_the_manifest_graph_md_and_the_stage_pages_in_one_command()
    {
        using var repo = Repo();

        var (exit, stdout, stderr) = Host(ManifestWithGraph(repo), codePath: GardenCode);

        Assert.Equal(0, exit);
        Assert.Equal("", stderr);
        Assert.Equal(GraphManifest.Generate(Garden.Define(), GardenCode), File.ReadAllText(Path.Combine(repo.Path, "graph.manifest.json")));
        Assert.StartsWith("# garden graph\n", File.ReadAllText(Path.Combine(repo.Path, "GRAPH.md")));
        Assert.StartsWith("# sow\n", File.ReadAllText(Path.Combine(repo.Path, "graph", "sow.md")));
        Assert.StartsWith("# count\n", File.ReadAllText(Path.Combine(repo.Path, "graph", "count.md")));
        Assert.Contains("and 2 stage pages", stdout);
        Assert.Equal(0, CliApp.Run(Check(repo), TextWriter.Null, TextWriter.Null));
    }

    [Fact]
    public void Manifest_with_only_the_graph_option_draws_without_examples()
    {
        using var repo = Repo();
        var graphMd = Path.Combine(repo.Path, "GRAPH.md");

        var (exit, _, _) = Host(["manifest", Path.Combine(repo.Path, "graph.manifest.json"), "--graph", graphMd], codePath: GardenCode);

        Assert.Equal(0, exit);
        Assert.Contains("| none |", File.ReadAllText(graphMd));
    }

    [Fact]
    public void Manifest_refuses_fixtures_without_graph_and_a_missing_examples_folder()
    {
        using var repo = Repo();
        var manifest = Path.Combine(repo.Path, "graph.manifest.json");

        var withoutGraph = Host(["manifest", manifest, "--fixtures", Path.Combine(repo.Path, "fixtures")]);
        var missing = Host(["manifest", manifest, "--graph", Path.Combine(repo.Path, "GRAPH.md"), "--fixtures", Path.Combine(repo.Path, "nope")]);

        Assert.Equal(2, withoutGraph.Exit);
        Assert.Contains("usage:", withoutGraph.Err);
        Assert.Equal(2, missing.Exit);
        Assert.StartsWith("manifest: ", Assert.Single(Lines(missing.Err)));
        Assert.Contains("nope", missing.Err);
        Assert.False(File.Exists(manifest));
    }

    private const string Regenerate = "dotnet run --project src/Garden.Host -- manifest --graph GRAPH.md --fixtures fixtures";

    [Fact]
    public void A_regenerate_command_is_recorded_in_the_manifest_and_named_by_every_page_and_check_accepts_it_untold()
    {
        using var repo = Repo();

        var (exit, _, _) = Host(ManifestWithGraph(repo), regenerate: Regenerate, codePath: GardenCode);

        Assert.Equal(0, exit);
        var manifest = Path.Combine(repo.Path, "graph.manifest.json");
        Assert.Equal(Regenerate, (string?)JsonNode.Parse(File.ReadAllText(manifest))!["regenerate"]);
        var header = $"Generated from `graph.manifest.json` by `{Regenerate}`. Do not edit.";
        Assert.Contains(header, File.ReadAllText(Path.Combine(repo.Path, "GRAPH.md")));
        Assert.Contains(header, File.ReadAllText(Path.Combine(repo.Path, "graph", "sow.md")));
        Assert.Equal(0, CliApp.Run(Check(repo), TextWriter.Null, TextWriter.Null));
        GeneratedFiles.DiagramIsCurrent(manifest, Path.Combine(repo.Path, "fixtures"), Path.Combine(repo.Path, "GRAPH.md"));
    }

    [Fact]
    public void A_page_whose_header_names_another_command_is_stale_and_the_message_names_the_recorded_one()
    {
        using var repo = Repo();
        Host(ManifestWithGraph(repo), regenerate: Regenerate, codePath: GardenCode);
        var graphMd = Path.Combine(repo.Path, "GRAPH.md");
        File.WriteAllText(graphMd, File.ReadAllText(graphMd).Replace($"`{Regenerate}`", "`seamlineage graph`"));

        var stderr = new StringWriter();
        var exit = CliApp.Run(Check(repo), TextWriter.Null, stderr);

        Assert.Equal(1, exit);
        Assert.Contains($"GRAPH.md is stale. Regenerate it with: {Regenerate}", stderr.ToString());
        var ex = Assert.Throws<CheckFailedException>(() =>
            GeneratedFiles.DiagramIsCurrent(Path.Combine(repo.Path, "graph.manifest.json"), Path.Combine(repo.Path, "fixtures"), graphMd));
        Assert.Contains($"is stale. Regenerate it with: {Regenerate}", ex.Message);
    }

    [Fact]
    public void Manifest_without_a_regenerate_command_writes_no_field_and_pages_name_seamlineage_graph()
    {
        using var repo = Repo();

        Host(ManifestWithGraph(repo), codePath: GardenCode);

        Assert.Null(JsonNode.Parse(File.ReadAllText(Path.Combine(repo.Path, "graph.manifest.json")))!["regenerate"]);
        Assert.Contains("by `seamlineage graph`. Do not edit.", File.ReadAllText(Path.Combine(repo.Path, "GRAPH.md")));
    }
}

// A recording of the garden graph (00-input, 01-sow, 02-count) spoilt in one way, so it is not a clean recording
// (spec/recordings.md) when promoting "count", whose input edge is 01-sow and output edge 02-count.
internal static class MalformedRecording
{
    public static TheoryData<string> Shapes() =>
    [
        "stray short-named file", "stray file without an NN- prefix", "empty input edge", "blank output edge",
        "last line null", "last line without payload", "last line with null payload", "last line not an object",
        "last line not json", "last line with duplicate payload",
        "repeated edge name", "edge names differing only in case", "stage named input", "stage named input without an input edge",
        "repeated edge number", "missing edge number", "missing edge number after the stage", "missing edge 00",
    ];

    // Records a clean run into dir, spoils it, and returns the names of the files at fault.
    public static string[] Make(string shape, string dir)
    {
        new InProcRunner(new EdgeRecorder(dir)).Run(Garden.Define(), Garden.Sample, "run-1");
        switch (shape)
        {
            case "repeated edge name":
                Copy("02-count.jsonl", "03-count.jsonl");
                return ["02-count.jsonl", "03-count.jsonl"];
            case "edge names differing only in case":
                Copy("02-count.jsonl", "03-Count.jsonl");
                return ["02-count.jsonl", "03-Count.jsonl"];
            case "stage named input":
                Copy("02-count.jsonl", "03-Input.jsonl");
                return ["00-input.jsonl", "03-Input.jsonl"];
            case "stage named input without an input edge":
                Copy("02-count.jsonl", "03-Input.jsonl");
                File.Move(Path.Combine(dir, "00-input.jsonl"), Path.Combine(dir, "00-packet.jsonl"));
                return ["03-Input.jsonl"];
            case "repeated edge number":
                Copy("02-count.jsonl", "02-tally.jsonl");
                return ["02-count.jsonl", "02-tally.jsonl"];
            case "missing edge number":
                File.Delete(Path.Combine(dir, "01-sow.jsonl"));
                return ["02-count.jsonl"];
            case "missing edge number after the stage":
                Copy("02-count.jsonl", "04-tally.jsonl");
                return ["04-tally.jsonl"];
            case "missing edge 00":
                File.Delete(Path.Combine(dir, "00-input.jsonl"));
                return ["01-sow.jsonl"];
        }

        var (file, append, content) = shape switch
        {
            "stray short-named file" => ("a.jsonl", false, File.ReadAllText(Path.Combine(dir, "02-count.jsonl"))),
            "stray file without an NN- prefix" => ("notes.jsonl", false, File.ReadAllText(Path.Combine(dir, "02-count.jsonl"))),
            "empty input edge" => ("01-sow.jsonl", false, ""),
            "blank output edge" => ("02-count.jsonl", false, "\n  \n\n"),
            "last line null" => ("02-count.jsonl", true, "null\n"),
            "last line without payload" => ("02-count.jsonl", true, """{"correlationId":"run-1","schemaVersion":1}""" + "\n"),
            "last line with null payload" => ("02-count.jsonl", true, """{"correlationId":"run-1","payload":null}""" + "\n"),
            "last line not an object" => ("01-sow.jsonl", true, "[1, 2]\n"),
            "last line with duplicate payload" => ("02-count.jsonl", true, """{"payload":1,"payload":2}""" + "\n"),
            "last line not json" => ("02-count.jsonl", true, "{ not json\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };
        if (append) File.AppendAllText(Path.Combine(dir, file), content);
        else File.WriteAllText(Path.Combine(dir, file), content);
        return [file];

        void Copy(string from, string to) => File.Copy(Path.Combine(dir, from), Path.Combine(dir, to));
    }
}
