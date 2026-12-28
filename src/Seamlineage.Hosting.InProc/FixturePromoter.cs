using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Seamlineage.Contracts;

namespace Seamlineage.Hosting.InProc;

/// <summary>
/// Turns one recorded run into an example: the stage's incoming edge becomes input.json, its outgoing edge
/// expected.json. A promoted expected.json records what the code did, which is only a regression guard until a person
/// agrees it is what the code should do.
/// </summary>
public static partial class FixturePromoter
{
    private static readonly JsonSerializerOptions Output = new(WireJson.Options) { NewLine = "\n" };

    // A duplicated "payload" would otherwise throw ArgumentException on lookup rather than a data error.
    private static readonly JsonDocumentOptions StrictJson = new() { AllowDuplicateProperties = false };

    /// <exception cref="InvalidDataException">
    /// The recording has no output for <paramref name="stage"/> (a misspelt name, or <c>input</c>, which is the graph's
    /// input rather than a stage); the message lists the stages the recording does have. Or the folder is not a clean
    /// recording (spec/recordings.md): it holds a <c>.jsonl</c> file not named <c>NN-&lt;edge&gt;.jsonl</c> (stray files
    /// are refused, not skipped), two files have the same edge name (ignoring case) or number, an edge number is missing,
    /// a stage is named <c>input</c>, or the stage's input or output edge file has no non-empty line, or its last line is
    /// not valid JSON (duplicate properties included) or not an envelope with a payload. Each message is one line and
    /// names the file or files at fault. Nothing is written when it throws.
    /// </exception>
    public static void Promote(string recordingDir, string stage, string caseName, string fixturesRoot)
    {
        var edges = Directory.GetFiles(recordingDir, "*.jsonl").Order(StringComparer.Ordinal).ToList();
        var names = EdgeNames(edges);
        var outIndex = names.IndexOf(stage);
        if (outIndex < 1)
        {
            var recorded = names.Skip(1).ToList();
            throw new InvalidDataException(
                $"No recorded output for stage '{stage}' in {recordingDir}. " +
                (recorded.Count == 0 ? "It recorded no stages." : $"It recorded: {string.Join(", ", recorded)}."));
        }

        // Both payloads are read before anything is written, so a refused promote leaves no partial case behind.
        var input = LastPayload(edges[outIndex - 1]);
        var expected = LastPayload(edges[outIndex]);
        var caseDir = Path.Combine(fixturesRoot, stage, caseName);
        Directory.CreateDirectory(caseDir);
        File.WriteAllText(Path.Combine(caseDir, "input.json"), input);
        File.WriteAllText(Path.Combine(caseDir, "expected.json"), expected);
    }

    // The edge name of each file, in edge order. A repeated name or number, or a gap, means the files are not one run's
    // edges (a changed graph recorded into an old folder, say), so the file before a stage's may not be its input.
    private static List<string> EdgeNames(IReadOnlyList<string> paths)
    {
        var edges = paths.Select(ParseEdge).ToList();
        if (edges.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } sameName)
            throw NotClean($"{Paths(sameName)} have the same edge name, ignoring case");
        if (edges.FirstOrDefault(e => e.Number != 0 && e.Name.Equals(Graph.InputEdge, StringComparison.OrdinalIgnoreCase)) is { } reserved)
            throw NotClean($"{reserved.Path} has the name of the graph's input edge, which is edge 00");
        if (edges.GroupBy(e => e.Number).FirstOrDefault(g => g.Count() > 1) is { } sameNumber)
            throw NotClean($"{Paths(sameNumber)} have the same edge number");
        if (edges.Where((e, i) => e.Number != i).FirstOrDefault() is { } afterGap)
            throw NotClean($"{afterGap.Path} comes after a gap: there is no edge {edges.IndexOf(afterGap):00}");
        return [.. edges.Select(e => e.Name)];

        static string Paths(IEnumerable<Edge> edges) => string.Join(" and ", edges.Select(e => e.Path));
        InvalidDataException NotClean(string fault) => new($"{fault}, so {Path.GetDirectoryName(paths[0])} is not a clean recording.");
    }

    private sealed record Edge(string Path, int Number, string Name);

    // NN-<edge>.jsonl; any other .jsonl file means the folder is not a clean recording.
    private static Edge ParseEdge(string path)
    {
        var match = EdgeFile().Match(Path.GetFileName(path));
        return match.Success
            ? new Edge(path, int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture), match.Groups["edge"].Value)
            : throw new InvalidDataException($"{path} is not named NN-<edge>.jsonl, so {Path.GetDirectoryName(path)} is not a clean recording.");
    }

    private static string LastPayload(string edgeFile)
    {
        var last = File.ReadLines(edgeFile).LastOrDefault(line => !string.IsNullOrWhiteSpace(line))
            ?? throw new InvalidDataException($"{edgeFile} has no envelope: the edge recorded nothing.");
        JsonNode? envelope;
        try
        {
            envelope = JsonNode.Parse(last, documentOptions: StrictJson);
        }
        catch (JsonException)
        {
            throw new InvalidDataException($"The last line of {edgeFile} is not valid JSON.");
        }
        if (envelope is not JsonObject fields || fields["payload"] is not { } payload)
            throw new InvalidDataException($"The last line of {edgeFile} is not an envelope with a payload.");
        return payload.ToJsonString(Output) + "\n";
    }

    [GeneratedRegex("^(?<number>[0-9]{2})-(?<edge>.+)\\.jsonl$", RegexOptions.CultureInvariant)]
    private static partial Regex EdgeFile();
}
