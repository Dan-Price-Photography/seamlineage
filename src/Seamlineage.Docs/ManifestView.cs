using System.Text.Json.Nodes;

namespace Seamlineage.Docs;

/// <summary>
/// A parsed graph.manifest.json (spec/manifest.md), read as JSON only: no implementation's assemblies are needed, so
/// a manifest from any language can be drawn.
/// </summary>
public sealed class ManifestView
{
    private ManifestView(JsonNode root, IReadOnlyList<JsonNode> stages, JsonObject types)
    {
        Root = root;
        Stages = stages;
        Types = types;

        var edgeTypes = new List<string> { Input };
        edgeTypes.AddRange(stages.Select(s => (string)s["output"]!).Where(t => !edgeTypes.Contains(t)));
        EdgeTypes = edgeTypes;
    }

    public JsonNode Root { get; }

    public string Graph => (string)Root["graph"]!;

    public string Input => (string)Root["input"]!;

    /// <summary>The command that regenerates the manifest and its pages, if the manifest records one (optional <c>regenerate</c>).</summary>
    public string? Regenerate { get; private init; }

    /// <summary>Stages in execution order.</summary>
    public IReadOnlyList<JsonNode> Stages { get; }

    /// <summary>Every type reachable from an edge: name → record shape (object) or enum values (array).</summary>
    public JsonObject Types { get; }

    /// <summary>Generic operators used by composed stages: name → { description, phrase }; null when the graph uses none.</summary>
    public JsonObject? Operators => Root["operators"] as JsonObject;

    /// <summary>What an operator does. An entry may also be the description alone, as a string (manifests before phrases).</summary>
    public string? OperatorDescription(string name) => Operators?[name] switch
    {
        JsonObject entry => (string?)entry["description"],
        JsonValue description => (string?)description,
        _ => null,
    };

    /// <summary>The template one of an operator's steps reads as in pipeline text; null when it declares none.</summary>
    public string? OperatorPhrase(string name) => (Operators?[name] as JsonObject)?["phrase"] is JsonValue phrase ? (string?)phrase : null;

    /// <summary>The stage with this name.</summary>
    public JsonNode Stage(string name) =>
        Stages.SingleOrDefault(s => (string)s["name"]! == name)
        ?? throw new InvalidDataException($"The manifest has no stage named '{name}'.");

    /// <summary>The types on edges, in graph order: the graph's input, then each new stage output.</summary>
    public IReadOnlyList<string> EdgeTypes { get; }

    /// <exception cref="InvalidDataException">
    /// The manifest is empty or lacks a required field, two of its stages share a name, or a stage is named <c>input</c>
    /// (names are compared ignoring case).
    /// </exception>
    public static ManifestView Parse(string manifestJson)
    {
        var root = JsonNode.Parse(manifestJson) ?? throw new InvalidDataException("The manifest is empty.");
        foreach (var field in new[] { "graph", "input", "stages", "types" })
            if (root[field] is null)
                throw new InvalidDataException($"The manifest has no '{field}' field (see spec/manifest.md).");

        var stages = root["stages"]!.AsArray().Select(s => s!).ToList();
        foreach (var stage in stages)
        foreach (var field in new[] { "name", "description", "input", "output", "code" })
            if (stage[field] is null)
                throw new InvalidDataException($"A stage in the manifest has no '{field}' field (see spec/manifest.md).");

        CheckStageNames((string)root["graph"]!, [.. stages.Select(s => (string)s["name"]!)]);

        var regenerate = root["regenerate"] switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            _ => throw new InvalidDataException("The manifest's 'regenerate' field is not text (see spec/manifest.md)."),
        };

        return new ManifestView(root, stages, root["types"]!.AsObject()) { Regenerate = regenerate };
    }

    // The rule a .NET Graph also holds (spec/manifest.md), restated here because this package reads manifests from any
    // language and references no other package.
    private static void CheckStageNames(string graph, IReadOnlyList<string> names)
    {
        if (names.FirstOrDefault(n => n.Equals("input", StringComparison.OrdinalIgnoreCase)) is { } reserved)
            throw new InvalidDataException($"The manifest of graph '{graph}' has a stage named '{reserved}'. In any letter case, that name is reserved for the graph's input edge (see spec/manifest.md).");
        if (names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            throw new InvalidDataException($"The manifest of graph '{graph}' has stages with the same name, ignoring case: {string.Join(", ", repeated.Select(n => $"'{n}'"))} (see spec/manifest.md).");
    }
}
