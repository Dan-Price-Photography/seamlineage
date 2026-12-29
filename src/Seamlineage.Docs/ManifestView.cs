using System.Text.Json;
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
    /// The manifest is empty, a field the tools read is missing though required, repeated or of the wrong kind
    /// (spec/manifest.md, Reading), two of its stages share a name or a stage is named <c>input</c> (names are compared
    /// ignoring case), or a stage's name is not kebab-case (spec/manifest.md, Stage names).
    /// </exception>
    /// <exception cref="JsonException">The text is not JSON.</exception>
    public static ManifestView Parse(string manifestJson)
    {
        var root = JsonNode.Parse(manifestJson) ?? throw new InvalidDataException("The manifest is empty.");
        using (var document = JsonDocument.Parse(manifestJson))
            ManifestFields.Check(document.RootElement);

        // Everything read from here on, by any caller, has the kind it is read as.
        var stages = root["stages"]!.AsArray().Select(s => s!).ToList();
        CheckStageNames((string)root["graph"]!, [.. stages.Select(s => (string)s["name"]!)]);
        return new ManifestView(root, stages, root["types"]!.AsObject()) { Regenerate = (string?)root["regenerate"] };
    }

    // The rules a .NET Graph also holds (spec/manifest.md), restated here because this package reads manifests from any
    // language and references no other package.
    private static void CheckStageNames(string graph, IReadOnlyList<string> names)
    {
        if (names.FirstOrDefault(n => n.Equals("input", StringComparison.OrdinalIgnoreCase)) is { } reserved)
            throw new InvalidDataException(ManifestFields.OneLine($"The manifest of graph '{graph}' has a stage named '{reserved}'. In any letter case, that name is reserved for the graph's input edge (see spec/manifest.md)."));
        if (names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            throw new InvalidDataException(ManifestFields.OneLine($"The manifest of graph '{graph}' has stages with the same name, ignoring case: {string.Join(", ", repeated.Select(n => $"'{n}'"))} (see spec/manifest.md)."));
        // The name becomes a file and folder name, so nothing may be drawn, counted or written before this holds.
        if (names.FirstOrDefault(n => !IsKebabCase(n)) is { } invalid)
            throw new InvalidDataException(ManifestFields.OneLine($"The manifest of graph '{graph}' has a stage named '{invalid}', which is not kebab-case: lowercase letters a-z and digits, in groups joined by single hyphens (see spec/manifest.md)."));
    }

    // Groups of ASCII lowercase letters or digits joined by single hyphens. Checked character by character: a regex's $
    // would let a trailing newline through.
    private static bool IsKebabCase(string name) =>
        name.Split('-').All(group => group.Length > 0 && group.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)));
}
