using System.Text.Json;
using System.Text.Json.Nodes;
using Seamlineage.Docs;

namespace Seamlineage.Tests;

/// <summary>
/// Every field the tools read either has the right kind of value or the manifest is refused (spec/manifest.md, Reading):
/// GRAPH.md and the stage pages render, or the reader throws an exception the CLI turns into one line; never a crash.
/// </summary>
public class ManifestFieldKindTests
{
    // Uses every part of the format the tools read, plus fields they do not know ("extra").
    private const string Manifest = """
        {
          "graph": "demo",
          "input": "Seed",
          "regenerate": "make graph",
          "stages": [
            { "name": "grow", "description": "Turns a seed into a tree.", "input": "Seed", "output": "Tree", "schemaVersion": 1, "code": "src/Grow.cs" },
            {
              "name": "pick-trees", "description": "Keeps groups of 3 or more trees.", "input": "Tree", "output": "Forest", "code": "src/PickTrees.cs",
              "items": "trees",
              "steps": [
                { "operator": "group-by", "parameters": { "key": "height" }, "phrase": "gather by {key}" },
                { "operator": "limit", "parameters": {} }
              ],
              "judgments": { "height": "How tall the tree is." },
              "exampleView": {
                "rows": "trees",
                "columns": [ { "label": "tree", "path": "name" }, { "label": "size", "template": "{height} m" } ],
                "outcome": { "from": "groups", "members": "trees", "match": "name", "columns": [ { "label": "group", "path": "height" }, { "label": "of", "template": "{height} m" } ] }
              }
            }
          ],
          "operators": {
            "group-by": { "description": "Splits items into groups by key.", "phrase": "group by {key}" },
            "limit": "Keeps the first items."
          },
          "types": {
            "Forest": { "groups": "Grove[]" },
            "Grove": { "height": "int", "trees": "Tree[]" },
            "Kind": [ "tall", "short" ],
            "Seed": { "name": "string" },
            "Tree": { "name": "string", "height": "int" }
          },
          "extra": { "nested": [ 1 ] }
        }
        """;

    // What a field may hold. Null: what a null value does. Missing: what leaving the field out does ("-": a list item,
    // which cannot be left out).
    private static readonly (string Path, string Kinds, string Null, string Missing)[] Fields =
    [
        ("", "object", "refused", "-"),
        ("graph", "text", "refused", "refused"),
        ("input", "text", "refused", "refused"),
        ("regenerate", "text", "renders", "renders"),
        ("stages", "list", "refused", "refused"),
        .. Stage("stages/0"),
        ("stages/0/schemaVersion", "any", "renders", "renders"),
        .. Stage("stages/1"),
        ("stages/1/items", "text", "renders", "renders"),
        ("stages/1/steps", "list", "renders", "renders"),
        ("stages/1/steps/0", "object", "refused", "-"),
        ("stages/1/steps/0/operator", "text", "refused", "refused"),
        ("stages/1/steps/0/parameters", "object", "refused", "refused"),
        ("stages/1/steps/0/parameters/key", "text", "refused", "renders"),
        ("stages/1/steps/0/phrase", "text", "renders", "renders"),
        ("stages/1/steps/1", "object", "refused", "-"),
        ("stages/1/steps/1/operator", "text", "refused", "refused"),
        ("stages/1/steps/1/parameters", "object", "refused", "refused"),
        ("stages/1/judgments", "object", "renders", "renders"),
        ("stages/1/judgments/height", "text", "refused", "renders"),
        ("stages/1/exampleView", "object", "renders", "renders"),
        ("stages/1/exampleView/rows", "text", "renders", "renders"),
        .. Columns("stages/1/exampleView/columns"),
        ("stages/1/exampleView/outcome", "object", "renders", "renders"),
        ("stages/1/exampleView/outcome/from", "text", "renders", "renders"),
        ("stages/1/exampleView/outcome/members", "text", "renders", "renders"),
        ("stages/1/exampleView/outcome/match", "text", "renders", "renders"),
        .. Columns("stages/1/exampleView/outcome/columns"),
        ("operators", "object", "renders", "renders"),
        ("operators/group-by", "object text", "renders", "renders"),
        ("operators/group-by/description", "text", "renders", "renders"),
        ("operators/group-by/phrase", "text", "renders", "renders"),
        ("operators/limit", "object text", "renders", "renders"),
        ("types", "object", "refused", "refused"),
        ("types/Forest", "object list", "refused", "renders"),
        ("types/Forest/groups", "text", "renders", "renders"),
        ("types/Grove", "object list", "refused", "renders"),
        ("types/Grove/height", "text", "renders", "renders"),
        ("types/Grove/trees", "text", "renders", "renders"),
        ("types/Kind", "object list", "refused", "renders"),
        ("types/Kind/0", "text", "renders", "-"),
        ("types/Kind/1", "text", "renders", "-"),
        ("types/Seed", "object list", "refused", "renders"),
        ("types/Seed/name", "text", "renders", "renders"),
        ("types/Tree", "object list", "refused", "renders"),
        ("types/Tree/name", "text", "renders", "renders"),
        ("types/Tree/height", "text", "renders", "renders"),
        ("extra", "any", "renders", "renders"),
        ("extra/nested", "any", "renders", "renders"),
        ("extra/nested/0", "any", "renders", "-"),
    ];

    private static (string, string, string, string)[] Stage(string path) =>
    [
        (path, "object", "refused", "-"),
        .. new[] { "name", "description", "input", "output", "code" }.Select(f => ($"{path}/{f}", "text", "refused", "refused")),
    ];

    private static (string, string, string, string)[] Columns(string path) =>
    [
        (path, "list", "renders", "renders"),
        ($"{path}/0", "object", "renders", "-"),
        ($"{path}/0/label", "text", "renders", "renders"),
        ($"{path}/0/path", "text", "renders", "renders"),
        ($"{path}/1", "object", "renders", "-"),
        ($"{path}/1/label", "text", "renders", "renders"),
        ($"{path}/1/template", "text", "renders", "renders"),
    ];

    private static readonly (string Kind, string Json)[] Values =
    [
        ("number", "5"), ("boolean", "true"), ("boolean", "false"), ("text", "\"words\""), ("object", "{}"), ("list", "[]"),
        ("broken text", "\"\\ud800\""), ("broken text", "\"a\\udc00b\""),
    ];

    public static TheoryData<string> Paths => [.. Fields.Select(f => f.Path)];

    public static TheoryData<string> ObjectPaths =>
        [.. Fields.Where(f => At(JsonNode.Parse(Manifest)!, f.Path) is JsonObject && f.Kinds != "any").Select(f => f.Path)];

    [Fact]
    public void The_table_lists_every_field_of_the_manifest()
    {
        Assert.Equal(Walk("", JsonNode.Parse(Manifest)).Order(StringComparer.Ordinal), Fields.Select(f => f.Path).Order(StringComparer.Ordinal));

        static IEnumerable<string> Walk(string path, JsonNode? node) => node switch
        {
            JsonObject o => o.SelectMany(f => Walk($"{path}/{f.Key}", f.Value)).Prepend(path.TrimStart('/')),
            JsonArray a => a.SelectMany((item, i) => Walk($"{path}/{i}", item)).Prepend(path.TrimStart('/')),
            _ => [path.TrimStart('/')],
        };
    }

    [Fact]
    public void The_manifest_as_written_renders() => Assert.Null(Refusal(Manifest));

    [Theory]
    [MemberData(nameof(Paths))]
    public void A_value_of_the_wrong_kind_is_refused_and_the_right_kind_never_crashes(string path)
    {
        var kinds = Fields.Single(f => f.Path == path).Kinds.Split(' ');
        foreach (var (kind, json) in Values)
        {
            var refusal = Refusal(With(path, json)); // throws on any other exception
            if (kinds is ["any"]) Assert.True(refusal is null, $"{path} = {json}: {refusal}");
            else if (!kinds.Contains(kind)) AssertRefused(refusal, path, json);
        }
    }

    [Theory]
    [MemberData(nameof(Paths))]
    public void Null_and_missing_values_render_or_are_refused_as_the_table_says(string path)
    {
        var (_, _, whenNull, whenMissing) = Fields.Single(f => f.Path == path);

        AssertOutcome(whenNull, With(path, "null"), "null");
        if (whenMissing != "-") AssertOutcome(whenMissing, Without(path), "missing");

        void AssertOutcome(string expected, string manifest, string what)
        {
            var refusal = Refusal(manifest);
            if (expected == "refused") AssertRefused(refusal, path, what);
            else Assert.True(refusal is null, $"{path} {what}: {refusal}");
        }
    }

    [Theory]
    [MemberData(nameof(ObjectPaths))]
    public void A_repeated_field_or_a_field_name_with_a_broken_escape_is_refused(string path)
    {
        AssertRefused(Refusal(WithField(path, "\"\\ud800\"")), path, "a broken field name");
        AssertRefused(Refusal(WithField(path, "\"twice\"", "\"twice\"")), path, "a repeated field");
        AssertRefused(Refusal(WithField(path, "\"twice\"", "\"\\u0074wice\"")), path, "a repeated field, escaped");
    }

    [Theory]
    [InlineData("""{ "\ud800": 1 }""")]
    [InlineData("""{ "a": 1, "a": 2 }""")]
    [InlineData("""{ "a": "\ud800" }""")]
    public void What_a_field_the_tools_do_not_know_holds_is_not_checked(string json) =>
        Assert.Null(Refusal(With("extra", json)));

    [Theory]
    [InlineData("stages/0/name", "5", "'stages[0].name' field is not text")]
    [InlineData("stages/1", "null", "'stages[1]' field is null")]
    [InlineData("stages/0/output", "5", "'output' field of stage 'grow' is not text")]
    [InlineData("stages/0/output", "\"\\ud800\"", "'output' field of stage 'grow' has a broken Unicode escape")]
    [InlineData("stages/0/output", "null", "Stage 'grow' in the manifest has no 'output' field")]
    [InlineData("stages/1/steps", "5", "'steps' field of stage 'pick-trees' is not a list")]
    [InlineData("stages/1/steps/0/parameters", "[]", "'steps[0].parameters' field of stage 'pick-trees' is not an object")]
    [InlineData("stages/1/steps/0/parameters/key", "null", "'steps[0].parameters.key' field of stage 'pick-trees' is null")]
    [InlineData("types/Forest", "5", "'types.Forest' field is neither an object nor a list")]
    [InlineData("types/Kind/1", "5", "'types.Kind[1]' field is not text")]
    [InlineData("operators/limit", "5", "'operators.limit' field is neither text nor an object")]
    [InlineData("", "5", "The manifest is not an object")]
    [InlineData("types/Forest", """{ "a\nb": 1 }""", """'types.Forest.a\u000Ab' field is not text""")]
    [InlineData("types/Forest", """{ "a\nb": "int", "a\nb": "int" }""", """'types.Forest.a\u000Ab' field is written more than once""")]
    [InlineData("stages/0", """{ "name": "grow", "code": "a", "code": "b" }""", "'code' field of stage 'grow' is written more than once")]
    public void The_message_names_the_field_and_the_stage_on_one_line(string path, string json, string expected)
    {
        var message = Refusal(With(path, json))?.Message ?? "not refused";

        Assert.Contains(expected, message);
        Assert.EndsWith("(see spec/manifest.md).", message);
        Assert.DoesNotContain('\n', message);
    }

    private static void AssertRefused(Exception? refusal, string path, string what) =>
        Assert.True(refusal is not null, $"{(path == "" ? "the root" : path)} with {what} was not refused");

    // Null when GRAPH.md and every stage page render; the exception when the manifest is refused as invalid. Any other
    // exception is a crash, and fails the test.
    private static Exception? Refusal(string manifest)
    {
        using var repo = new TempDir();
        var path = repo.Write("graph.manifest.json", manifest);
        repo.Write("fixtures/grow/a/input.json", """{ "name": "oak" }""");
        repo.Write("fixtures/pick-trees/a/input.json", """{ "trees": [ { "name": "oak", "height": 3 } ] }""");
        repo.Write("fixtures/pick-trees/a/expected.json", """{ "groups": [ { "height": 3, "trees": [ { "name": "oak", "height": 3 } ] } ] }""");
        try
        {
            GraphDocs.RenderAll(path, Path.Combine(repo.Path, "fixtures"), Path.Combine(repo.Path, "GRAPH.md"));
            return null;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            return ex;
        }
    }

    private static JsonNode? At(JsonNode root, string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries).Aggregate((JsonNode?)root, (node, segment) =>
            node is JsonArray list ? list[int.Parse(segment)] : node![segment]);

    private static (JsonNode Root, JsonNode Parent, string Last) Locate(string path)
    {
        var root = JsonNode.Parse(Manifest)!;
        var split = path.LastIndexOf('/');
        return (root, At(root, split < 0 ? "" : path[..split])!, path[(split + 1)..]);
    }

    // The JSON is spliced in as text: a JsonNode cannot hold a broken escape or a repeated field.
    private static string With(string path, string json)
    {
        if (path == "") return json;
        var (root, parent, last) = Locate(path);
        if (parent is JsonArray list) list[int.Parse(last)] = "@value@";
        else parent[last] = "@value@";
        return root.ToJsonString().Replace("\"@value@\"", json);
    }

    private static string Without(string path)
    {
        var (root, parent, last) = Locate(path);
        Assert.True(parent.AsObject().Remove(last));
        return root.ToJsonString();
    }

    // Adds fields to an object, each with a text value, which every map of the format allows.
    private static string WithField(string path, params string[] names)
    {
        var root = JsonNode.Parse(Manifest)!;
        At(root, path)!["@fields@"] = "";
        return root.ToJsonString().Replace("\"@fields@\":\"\"", string.Join(",", names.Select(n => $"{n}:\"words\"")));
    }
}
