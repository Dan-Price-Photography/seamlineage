using Seamlineage.Cli;
using Seamlineage.Contracts;

namespace Seamlineage.Tests;

public class CliTests
{
    // A repo for the garden graph: manifest, code and an example for each stage.
    private static TempDir Repo()
    {
        var repo = new TempDir();
        repo.Write("graph.manifest.json", GraphManifest.Generate(Garden.Define()));
        repo.Write("src/Seamlineage.Tests/Sow.cs", "");
        repo.Write("src/Seamlineage.Tests/Count.cs", "");
        repo.Write("fixtures/sow/a/input.json", "{}");
        repo.Write("fixtures/count/a/input.json", "{}");
        return repo;
    }

    private static (int Exit, string Out, string Err) Run(params string[] args)
    {
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        var exit = CliApp.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private static string[] Args(TempDir repo, string command, string outName = "GRAPH.md") =>
    [
        command,
        "--manifest", Path.Combine(repo.Path, "graph.manifest.json"),
        "--fixtures", Path.Combine(repo.Path, "fixtures"),
        "--out", Path.Combine(repo.Path, outName),
    ];

    [Fact]
    public void Graph_writes_the_page_drawn_from_the_manifest_without_the_products_assemblies()
    {
        using var repo = Repo();

        var (exit, _, _) = Run(Args(repo, "graph"));

        Assert.Equal(0, exit);
        var page = File.ReadAllText(Path.Combine(repo.Path, "GRAPH.md"));
        Assert.StartsWith("# garden graph\n", page);
        Assert.Contains("| [**sow**](graph/sow.md) | Decides how big each row is: 10 or more seeds is large. | [Sow.cs](src/Seamlineage.Tests/Sow.cs) | [1 case](fixtures/sow/) |", page);
    }

    [Fact]
    public void Graph_writes_a_page_per_stage_and_removes_pages_of_stages_that_are_gone()
    {
        using var repo = Repo();
        repo.Write("graph/sprout.md", "# sprout\n");
        repo.Write("graph/notes.txt", "kept");

        var (exit, stdout, _) = Run(Args(repo, "graph"));

        Assert.Equal(0, exit);
        Assert.StartsWith("# sow\n", File.ReadAllText(Path.Combine(repo.Path, "graph", "sow.md")));
        Assert.StartsWith("# count\n", File.ReadAllText(Path.Combine(repo.Path, "graph", "count.md")));
        Assert.False(File.Exists(Path.Combine(repo.Path, "graph", "sprout.md")));
        Assert.True(File.Exists(Path.Combine(repo.Path, "graph", "notes.txt")));
        Assert.Contains("and 2 stage pages", stdout);
    }

    [Fact]
    public void Check_exits_1_when_a_stage_page_is_stale()
    {
        using var repo = Repo();
        Run(Args(repo, "graph"));
        File.AppendAllText(Path.Combine(repo.Path, "graph", "sow.md"), "edited\n");

        var (exit, _, stderr) = Run(Args(repo, "check"));

        Assert.Equal(1, exit);
        Assert.Contains("sow.md is stale", stderr);
    }

    [Fact]
    public void Check_passes_on_a_page_just_written()
    {
        using var repo = Repo();
        Run(Args(repo, "graph"));

        var (exit, stdout, _) = Run(Args(repo, "check"));

        Assert.Equal(0, exit);
        Assert.Contains("is current", stdout);
    }

    [Fact]
    public void Check_exits_1_when_the_page_is_stale()
    {
        using var repo = Repo();
        Run(Args(repo, "graph"));
        repo.Write("fixtures/sow/b/input.json", "{}");

        var (exit, _, stderr) = Run(Args(repo, "check"));

        Assert.Equal(1, exit);
        Assert.Contains("is stale. Regenerate it with: seamlineage graph", stderr);
    }

    [Fact]
    public void Check_exits_1_when_a_link_does_not_resolve()
    {
        using var repo = Repo();
        Run(Args(repo, "graph"));
        File.Delete(Path.Combine(repo.Path, "src/Seamlineage.Tests/Count.cs"));

        var (exit, _, stderr) = Run(Args(repo, "check"));

        Assert.Equal(1, exit);
        Assert.Contains("links to src/Seamlineage.Tests/Count.cs, which does not exist", stderr);
    }

    [Fact]
    public void Check_exits_1_when_a_stage_has_no_examples()
    {
        using var repo = Repo();
        Directory.Delete(Path.Combine(repo.Path, "fixtures/count"), recursive: true);
        Run(Args(repo, "graph"));

        var (exit, _, stderr) = Run(Args(repo, "check"));

        Assert.Equal(1, exit);
        Assert.Contains("Stage 'count' has no examples", stderr);
    }

    [Fact]
    public void Graph_links_relative_to_a_page_written_elsewhere()
    {
        using var repo = Repo();

        Run(Args(repo, "graph", outName: "docs/GRAPH.md"));

        var page = File.ReadAllText(Path.Combine(repo.Path, "docs", "GRAPH.md"));
        Assert.Contains("[Sow.cs](../src/Seamlineage.Tests/Sow.cs) | [1 case](../fixtures/sow/)", page);
        Assert.Equal(0, Run(Args(repo, "check", outName: "docs/GRAPH.md")).Exit);
    }

    [Fact]
    public void Works_without_an_examples_folder()
    {
        using var repo = Repo();
        var args = new[] { "graph", "--manifest", Path.Combine(repo.Path, "graph.manifest.json"), "--out", Path.Combine(repo.Path, "GRAPH.md") };

        Assert.Equal(0, Run(args).Exit);
        Assert.Contains("| none |", File.ReadAllText(Path.Combine(repo.Path, "GRAPH.md")));
    }

    [Fact]
    public void Exits_2_with_usage_for_an_unknown_command_or_option()
    {
        Assert.Equal(2, Run("draw").Exit);
        var (exit, _, stderr) = Run("graph", "--colour", "blue");
        Assert.Equal(2, exit);
        Assert.Contains("Unknown option '--colour'", stderr);
        Assert.Contains("usage: seamlineage", stderr);
    }

    [Fact]
    public void Exits_2_when_the_manifest_is_missing_or_invalid()
    {
        using var repo = new TempDir();
        var missing = Run("graph", "--manifest", Path.Combine(repo.Path, "none.json"));
        var invalid = Run("graph", "--manifest", repo.Write("bad.json", """{ "graph": "x" }"""), "--out", Path.Combine(repo.Path, "GRAPH.md"));

        Assert.Equal(2, missing.Exit);
        Assert.Contains("No manifest at", missing.Err);
        Assert.Equal(2, invalid.Exit);
        Assert.Contains("no 'input' field", invalid.Err);
    }

    [Theory]
    [InlineData("graph", "sow", "'sow'", "'sow'")]
    [InlineData("graph", "Sow", "'sow'", "'Sow'")]
    [InlineData("graph", "input", "'input'", "reserved for the graph's input edge")]
    [InlineData("graph", "Input", "'Input'", "reserved for the graph's input edge")]
    [InlineData("check", "sow", "'sow'", "'sow'")]
    [InlineData("check", "Sow", "'sow'", "'Sow'")]
    [InlineData("check", "input", "'input'", "reserved for the graph's input edge")]
    [InlineData("check", "Input", "'Input'", "reserved for the graph's input edge")]
    public void A_manifest_with_a_repeated_or_reserved_stage_name_is_one_line_exit_2_and_nothing_written(
        string command, string secondStage, string named, string alsoNamed)
    {
        using var repo = Repo();
        var manifest = GraphManifest.Generate(Garden.Define());
        repo.Write("graph.manifest.json", manifest.Replace("\"name\": \"count\"", $"\"name\": \"{secondStage}\""));
        string[] Files() => [.. Directory.GetFileSystemEntries(repo.Path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
        var before = Files();

        var (exit, stdout, stderr) = Run(Args(repo, command));

        Assert.Equal(2, exit);
        Assert.Equal("", stdout);
        var line = Assert.Single(stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith($"seamlineage {command}: ", line);
        Assert.Contains("'garden'", line);
        Assert.Contains(named, line);
        Assert.Contains(alsoNamed, line);
        Assert.Equal(before, Files());
    }

    // The garden manifest with its first stage renamed.
    private static string Renamed(string name) => GraphManifest.Generate(Garden.Define())
        .Replace("\"name\": \"sow\"", $"\"name\": {System.Text.Json.JsonSerializer.Serialize(name)}");

    // Every folder, and every file with its content.
    private static string[] Snapshot(TempDir repo) =>
    [
        .. Directory.GetFileSystemEntries(repo.Path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => File.Exists(f) ? $"{f}: {File.ReadAllText(f)}" : f),
    ];

    public static TheoryData<string, string> CommandsAndNames(bool accepted)
    {
        var data = new TheoryData<string, string>();
        foreach (var command in new[] { "graph", "check" })
            foreach (var name in accepted ? StageNames.Accepted : [.. StageNames.Refused, "<repo>/evil"])
                data.Add(command, name);
        return data;
    }

    [Theory]
    [MemberData(nameof(CommandsAndNames), false)]
    public void A_manifest_with_a_stage_name_that_is_not_kebab_case_is_one_line_exit_2_and_nothing_written_changed_or_deleted(
        string command, string name)
    {
        using var repo = Repo();
        // An absolute path no other test shares, and one the test may write to if it is not refused.
        name = name.Replace("<repo>", repo.Path);
        // The pages go two folders down, so what a name reaches outside graph/ is still in the snapshot.
        Run(Args(repo, "graph", outName: "docs/GRAPH.md"));
        repo.Write("docs/GRAPH.md", "a page graph would change\n");
        repo.Write("docs/graph/sprout.md", "# a page graph would delete\n");
        repo.Write("docs/evil.md", "a file beside the output folder\n");
        repo.Write("graph.manifest.json", Renamed(name));
        var before = Snapshot(repo);

        var (exit, stdout, stderr) = Run(Args(repo, command, outName: "docs/GRAPH.md"));

        Assert.Equal(before, Snapshot(repo));
        Assert.Equal(2, exit);
        Assert.Equal("", stdout);
        var line = Assert.Single(stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.DoesNotContain(line, char.IsControl);
        Assert.StartsWith($"seamlineage {command}: ", line);
        Assert.Contains("'garden'", line);
        Assert.Contains($"'{name.Replace("\n", "\\u000A").Replace("\r", "\\u000D").Replace("\0", "\\u0000")}'", line);
        Assert.Contains("kebab-case", line);
        Assert.Contains("spec/manifest.md", line);
    }

    [Theory]
    [MemberData(nameof(CommandsAndNames), true)]
    public void A_manifest_with_a_kebab_case_stage_name_is_drawn_and_checked(string command, string name)
    {
        using var repo = Repo();
        Directory.Move(Path.Combine(repo.Path, "fixtures", "sow"), Path.Combine(repo.Path, "fixtures", name));
        repo.Write("graph.manifest.json", Renamed(name));
        Run(Args(repo, "graph"));

        var (exit, _, stderr) = Run(Args(repo, command));

        Assert.Equal("", stderr);
        Assert.Equal(0, exit);
        Assert.True(File.Exists(Path.Combine(repo.Path, "graph", $"{name}.md")));
    }

    public static TheoryData<string, string, string, string> InvalidFields()
    {
        var data = new TheoryData<string, string, string, string>();
        foreach (var command in new[] { "graph", "check" })
        {
            foreach (var value in new[] { "5", "true", "{}", "[]", "null", "\"\\ud800\"" })
            {
                data.Add(command, "\"name\": \"sow\"", $"\"name\": {value}", "name'");
                data.Add(command, "\"output\": \"Bed\"", $"\"output\": {value}", "'output'");
            }
            data.Add(command, "\"output\": \"Bed\"", "\"output\": \"Bed\", \"output\": \"Bed\"", "'output'");
            data.Add(command, "\"output\": \"Bed\"", "\"output\": \"Bed\", \"steps\": 5", "'steps'");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public void A_manifest_with_an_invalid_field_is_one_line_exit_2_and_nothing_written_changed_or_deleted(
        string command, string valid, string invalid, string named)
    {
        using var repo = Repo();
        Run(Args(repo, "graph"));
        repo.Write("graph/sprout.md", "# a page graph would delete\n");
        repo.Write("GRAPH.md", "a page graph would change\n");
        File.Delete(Path.Combine(repo.Path, "graph", "count.md"));
        var manifest = GraphManifest.Generate(Garden.Define());
        var at = manifest.IndexOf(valid, StringComparison.Ordinal);
        Assert.True(at >= 0, $"the garden manifest has no {valid}");
        repo.Write("graph.manifest.json", manifest[..at] + invalid + manifest[(at + valid.Length)..]);
        string[] Files() =>
        [
            .. Directory.GetFiles(repo.Path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => $"{f}: {File.ReadAllText(f)}"),
        ];
        var before = Files();

        var (exit, stdout, stderr) = Run(Args(repo, command));

        Assert.Equal(2, exit);
        Assert.Equal("", stdout);
        var line = Assert.Single(stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith($"seamlineage {command}: ", line);
        Assert.Contains(named, line);
        Assert.Equal(before, Files());
    }

    [Theory]
    [InlineData("graph")]
    [InlineData("check")]
    public void A_manifest_that_is_not_an_object_is_one_line_and_exit_2(string command)
    {
        using var repo = Repo();
        repo.Write("graph.manifest.json", "[]");

        var (exit, _, stderr) = Run(Args(repo, command));

        Assert.Equal(2, exit);
        Assert.StartsWith($"seamlineage {command}: The manifest is not an object", Assert.Single(stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
    }

    [Fact]
    public void Help_lists_the_commands()
    {
        var (exit, stdout, _) = Run("--help");

        Assert.Equal(0, exit);
        Assert.Contains("  graph ", stdout);
        Assert.Contains("  check ", stdout);
        Assert.Contains("the manifest's 'regenerate' field", stdout);
    }
}
