using System.Text.Json;
using Seamlineage.Contracts;
using Seamlineage.Docs;

namespace Seamlineage.Hosting.InProc;

/// <summary>
/// The command line of a product's in-process host, so a product needs only a one-line Program.cs:
/// <c>return InProcHost.Main(args, MyGraph.Define());</c>
/// <list type="bullet">
/// <item><c>manifest [path] [--graph GRAPH.md [--fixtures dir]]</c> writes graph.manifest.json and, with <c>--graph</c>,
/// GRAPH.md and the stage pages in graph/ beside it, drawn from the new manifest (what <c>seamlineage graph</c> draws).</item>
/// <item><c>run &lt;input&gt; [recordingsRoot]</c> runs the graph on an input and records every edge.</item>
/// <item><c>promote &lt;recordingDir&gt; &lt;stage&gt; &lt;case&gt; [fixturesRoot]</c> turns a recorded stage into an example.</item>
/// </list>
/// An I/O failure (a missing path, a file that is not JSON, a folder that cannot be written), a <c>promote</c> of a
/// stage the recording does not have (a misspelt name, or <c>input</c>), or a <c>promote</c> from a folder that is not a
/// clean recording (a stray <c>.jsonl</c> not named <c>NN-&lt;edge&gt;.jsonl</c>, an edge name or
/// number that repeats, a missing edge number, an empty edge file, or a last line that is not an envelope with a
/// payload; the message names the file or files) is one line on stderr,
/// <c>&lt;command&gt;: &lt;message&gt;</c>, and exit code 2.
/// </summary>
public static class InProcHost
{
    public const string Usage =
        "usage: manifest [path] [--graph GRAPH.md [--fixtures <dir>]] | run <input> [recordingsRoot] | promote <recordingDir> <stage> <caseName> [fixturesRoot]";

    /// <param name="codePath">Where each stage class's source lives (see <see cref="GraphManifest.Generate"/>).</param>
    /// <param name="readInput">
    /// Reads <c>run</c>'s input argument as the graph's input, so a host can run on something other than a JSON file
    /// (a folder, say). Return null to fall back to reading the argument as a JSON file of the graph's input type.
    /// </param>
    /// <param name="summarize">Describes <c>run</c>'s graph output in one line, printed before the recordings line.</param>
    /// <param name="regenerate">
    /// The command that regenerates the manifest and its pages, recorded in the manifest so the pages' header names it
    /// and <c>seamlineage check</c> accepts it. Null: none is recorded and pages name <c>seamlineage graph</c>.
    /// </param>
    public static int Main(
        string[] args,
        Graph graph,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        Func<Type, string>? codePath = null,
        Func<string, object?>? readInput = null,
        Func<object, string?>? summarize = null,
        string? regenerate = null)
    {
        stdout ??= Console.Out;
        stderr ??= Console.Error;
        try
        {
            switch (args)
            {
                case ["manifest", .. var rest] when ManifestOptions(rest) is { } options:
                {
                    if (options.Fixtures is { } dir && !Directory.Exists(dir))
                        throw new DirectoryNotFoundException($"No examples folder at {dir}.");
                    File.WriteAllText(options.Path, GraphManifest.Generate(graph, codePath, regenerate));
                    stdout.WriteLine($"Wrote {options.Path}");
                    if (options.Graph is { } graphMd)
                    {
                        var pages = GraphDocs.Write(options.Path, options.Fixtures, graphMd);
                        stdout.WriteLine($"Wrote {graphMd} and {pages} stage page{(pages == 1 ? "" : "s")} in {Path.Combine(Path.GetDirectoryName(graphMd) ?? "", GraphDocs.PagesFolder)}");
                    }
                    return 0;
                }
                case ["run", var inputPath, .. var rest] when rest.Length <= 1:
                {
                    var input = readInput?.Invoke(inputPath) ?? ReadJson(inputPath, graph.InputType);
                    if (!graph.InputType.IsInstanceOfType(input))
                        throw new InvalidOperationException($"The input hook returned a {input.GetType().Name}, not the graph's input type {graph.InputType.Name}.");
                    var runId = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
                    var recordings = Path.Combine(rest.FirstOrDefault() ?? "recordings", runId);
                    var output = new InProcRunner(new EdgeRecorder(recordings)).Run(graph, input, runId);
                    if (summarize?.Invoke(output) is { } summary) stdout.WriteLine(summary);
                    stdout.WriteLine($"Ran {graph.Stages.Count} stages. Recorded to {recordings}");
                    return 0;
                }
                case ["promote", var recordingDir, var stage, var caseName, .. var rest] when rest.Length <= 1:
                {
                    var fixtures = rest.FirstOrDefault() ?? "fixtures";
                    FixturePromoter.Promote(recordingDir, stage, caseName, fixtures);
                    stdout.WriteLine($"Wrote {fixtures}/{stage}/{caseName}/. Check expected.json before committing: it records what the code did.");
                    return 0;
                }
                default:
                    stderr.WriteLine(Usage);
                    return 2;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            stderr.WriteLine($"{args[0]}: {ex.Message}");
            return 2;
        }
    }

    private static object ReadJson(string path, Type type) =>
        JsonSerializer.Deserialize(File.ReadAllText(path), type, WireJson.Options)
        ?? throw new InvalidDataException($"{path} holds no {type.Name}.");

    private sealed record ManifestArgs(string Path, string? Graph, string? Fixtures);

    // manifest [path] [--graph GRAPH.md] [--fixtures dir]; null when the arguments are not that.
    private static ManifestArgs? ManifestOptions(string[] args)
    {
        string? path = null, graph = null, fixtures = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--graph" when i + 1 < args.Length && graph is null:
                    graph = args[++i];
                    break;
                case "--fixtures" when i + 1 < args.Length && fixtures is null:
                    fixtures = args[++i];
                    break;
                case var arg when !arg.StartsWith("--", StringComparison.Ordinal) && path is null && graph is null && fixtures is null:
                    path = arg;
                    break;
                default:
                    return null;
            }
        }
        if (fixtures is not null && graph is null) return null; // examples only matter to the pages
        return new ManifestArgs(path ?? "graph.manifest.json", graph, fixtures);
    }
}
