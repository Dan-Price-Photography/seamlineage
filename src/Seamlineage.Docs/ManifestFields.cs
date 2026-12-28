using System.Text;
using System.Text.Json;

namespace Seamlineage.Docs;

/// <summary>
/// Refuses a manifest unless every field the tools read holds the right kind of value (spec/manifest.md, Reading), so
/// nothing that draws from it can meet a value it does not expect. Fields the tools do not know are not looked into.
/// </summary>
internal static class ManifestFields
{
    /// <exception cref="InvalidDataException">A field is missing, repeated or of the wrong kind; the message names it.</exception>
    public static void Check(JsonElement manifest)
    {
        var root = Object(manifest, new Place(""));
        root.RequiredText("graph");
        root.RequiredText("input");
        root.OptionalText("regenerate");

        foreach (var (stage, place) in List(root.Required("stages"), root.Place.Field("stages")))
            CheckStage(stage, place);

        if (root.Optional("operators") is { } operators)
            foreach (var (entry, place) in Object(operators, root.Place.Field("operators")).Entries())
                CheckOperator(entry, place);

        foreach (var (type, place) in Object(root.Required("types"), root.Place.Field("types")).Entries())
            CheckType(type, place);
    }

    private static void CheckStage(JsonElement element, Place position)
    {
        // Named by its name as soon as that can be read, whichever of its fields is wrong.
        var stage = Object(element, StageName(element) is { } name ? new Place("", name) : position);
        foreach (var field in new[] { "name", "description", "input", "output", "code" })
            stage.RequiredText(field);
        stage.OptionalText("items");

        if (stage.Optional("steps") is { } steps)
            foreach (var (item, place) in List(steps, stage.Place.Field("steps")))
            {
                var step = Object(item, place);
                step.RequiredText("operator");
                step.OptionalText("phrase");
                foreach (var (value, parameter) in Object(step.Required("parameters"), place.Field("parameters")).Entries())
                    Text(value, parameter);
            }

        if (stage.Optional("judgments") is { } judgments)
            foreach (var (meaning, place) in Object(judgments, stage.Place.Field("judgments")).Entries())
                Text(meaning, place);

        if (stage.Optional("exampleView") is { } exampleView)
        {
            var view = Object(exampleView, stage.Place.Field("exampleView"));
            view.OptionalText("rows");
            CheckColumns(view);
            if (view.Optional("outcome") is { } found)
            {
                var outcome = Object(found, view.Place.Field("outcome"));
                foreach (var field in new[] { "from", "members", "match" })
                    outcome.OptionalText(field);
                CheckColumns(outcome);
            }
        }
    }

    private static void CheckColumns(Fields view)
    {
        if (view.Optional("columns") is not { } columns) return;
        foreach (var (item, place) in List(columns, view.Place.Field("columns")))
        {
            if (item.ValueKind == JsonValueKind.Null) continue; // reads as a column with no fields
            var column = Object(item, place);
            foreach (var field in new[] { "label", "path", "template" })
                column.OptionalText(field);
        }
    }

    // An entry may be the description alone (manifests before phrases); a null one has no description.
    private static void CheckOperator(JsonElement entry, Place place)
    {
        switch (entry.ValueKind)
        {
            case JsonValueKind.Null:
                break;
            case JsonValueKind.String:
                Text(entry, place);
                break;
            case JsonValueKind.Object:
                var fields = Object(entry, place);
                fields.OptionalText("description");
                fields.OptionalText("phrase");
                break;
            default:
                throw place.Refuse("is neither text nor an object");
        }
    }

    // A record (field name → type) or an enum (its values). A null field type or enum value reads as empty.
    private static void CheckType(JsonElement type, Place place)
    {
        var parts = type.ValueKind switch
        {
            JsonValueKind.Object => Object(type, place).Entries(),
            JsonValueKind.Array => List(type, place),
            JsonValueKind.Null => throw place.Refuse("is null"),
            _ => throw place.Refuse("is neither an object nor a list"),
        };
        foreach (var (part, partPlace) in parts)
            if (part.ValueKind != JsonValueKind.Null)
                Text(part, partPlace);
    }

    private static void Text(JsonElement value, Place place)
    {
        if (value.ValueKind == JsonValueKind.Null) throw place.Refuse("is null");
        if (value.ValueKind != JsonValueKind.String) throw place.Refuse("is not text");
        if (Decode(value.GetString) is null) throw place.Refuse("has a broken Unicode escape");
    }

    private static IEnumerable<(JsonElement Value, Place Place)> List(JsonElement value, Place place) =>
        value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select((item, i) => (item, place.Item(i)))
            : throw place.Refuse("is not a list");

    private static Fields Object(JsonElement value, Place place)
    {
        if (value.ValueKind == JsonValueKind.Null) throw place.Refuse("is null");
        if (value.ValueKind != JsonValueKind.Object) throw place.Refuse("is not an object");
        var values = new OrderedDictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var field in value.EnumerateObject())
        {
            var name = Decode(() => field.Name) ?? throw place.Refuse("has a field name with a broken Unicode escape");
            if (!values.TryAdd(name, field.Value)) throw place.Field(name).Refuse("is written more than once");
        }
        return new Fields(place, values);
    }

    private static string? StageName(JsonElement stage)
    {
        if (stage.ValueKind != JsonValueKind.Object) return null;
        foreach (var field in stage.EnumerateObject())
            if (field.Value.ValueKind == JsonValueKind.String && Decode(() => field.Name) == "name")
                return Decode(field.Value.GetString);
        return null;
    }

    // Null for text with a broken Unicode escape (a lone surrogate such as \ud800): valid JSON that is not valid text,
    // which .NET reports only by throwing when it is read.
    private static string? Decode(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>An object's fields by name. A <c>null</c> value counts as missing, except in <see cref="Entries"/>.</summary>
    private sealed record Fields(Place Place, OrderedDictionary<string, JsonElement> Values)
    {
        public JsonElement? Optional(string name) =>
            Values.TryGetValue(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

        public JsonElement Required(string name) => Optional(name) ?? throw Place.Missing(name);

        public void OptionalText(string name)
        {
            if (Optional(name) is { } value) Text(value, Place.Field(name));
        }

        public void RequiredText(string name) => Text(Required(name), Place.Field(name));

        /// <summary>Every field, for an object that maps names the manifest chooses.</summary>
        public IEnumerable<(JsonElement Value, Place Place)> Entries() => Values.Select(v => (v.Value, Place.Field(v.Key)));
    }

    /// <summary>Where a value is: its path from the manifest's root, or from its stage once the stage's name is known.</summary>
    private sealed record Place(string Path, string? Stage = null)
    {
        public Place Field(string name) => this with { Path = Path == "" ? name : $"{Path}.{name}" };

        public Place Item(int index) => this with { Path = $"{Path}[{index}]" };

        public InvalidDataException Missing(string field) => Invalid($"{Owner} has no '{Field(field).Path}' field");

        public InvalidDataException Refuse(string problem) => Invalid(
            Path == "" ? $"{Owner} {problem}"
            : Stage is null ? $"The manifest's '{Path}' field {problem}"
            : $"The manifest's '{Path}' field of stage '{Stage}' {problem}");

        private string Owner => Stage is null ? "The manifest" : $"Stage '{Stage}' in the manifest";

        private static InvalidDataException Invalid(string message) => new($"{OneLine(message)} (see spec/manifest.md).");
    }

    /// <summary>Text on one line whatever names it quotes: control characters and line separators as JSON escapes.</summary>
    internal static string OneLine(string text)
    {
        var line = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsControl(c) || c is '\u2028' or '\u2029') line.Append($"\\u{(int)c:X4}");
            else line.Append(c);
        }
        return line.ToString();
    }
}
