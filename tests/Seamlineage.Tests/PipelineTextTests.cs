using Seamlineage.Contracts;
using Seamlineage.Docs;
using Seamlineage.Operators;

namespace Seamlineage.Tests;

/// <summary>A composed stage's steps as plain words, one line per step, rendered from the manifest alone.</summary>
public class PipelineTextTests
{
    private static string Phrase(string? template, params (string Key, string Value)[] parameters) =>
        PipelineText.Phrase("an-operator", template, [.. parameters.Select(p => KeyValuePair.Create(p.Key, p.Value))]);

    [Fact]
    public void Replaces_each_placeholder_with_its_parameter_as_written()
    {
        Assert.Equal("group by row", Phrase("group by {key}", ("key", "row")));
        Assert.Equal("order by picked-at, then id", Phrase("order by {by}", ("by", "picked-at, then id")));
    }

    [Fact]
    public void Keeps_an_optional_part_only_when_every_parameter_in_it_is_given()
    {
        const string template = "split when more than {maxGap} apart[, or {breakWhen}]";

        Assert.Equal("split when more than 5 min apart, or variety-changes", Phrase(template, ("maxGap", "5 min"), ("breakWhen", "variety-changes")));
        Assert.Equal("split when more than 5 min apart", Phrase(template, ("maxGap", "5 min")));
    }

    [Fact]
    public void Shows_a_parameter_the_template_does_not_mention_rather_than_hiding_it()
    {
        Assert.Equal("group by row (limit: 3, note: a)", Phrase("group by {key}", ("key", "row"), ("limit", "3"), ("note", "a")));
    }

    [Fact]
    public void A_parameter_in_a_dropped_optional_part_is_still_shown()
    {
        Assert.Equal("keep (a: 1)", Phrase("keep[ {a} and {b}]", ("a", "1")));
    }

    [Fact]
    public void Falls_back_to_the_operator_name_and_its_parameters_without_a_template()
    {
        Assert.Equal("an-operator (minimum: 3)", Phrase(null, ("minimum", "3")));
        Assert.Equal("an-operator", Phrase(null));
    }

    [Fact]
    public void Leaves_a_placeholder_with_no_parameter_visible_outside_an_optional_part()
    {
        Assert.Equal("group by {key}", Phrase("group by {key}"));
    }

    [Fact]
    public void Doubled_braces_and_brackets_are_literal()
    {
        Assert.Equal("keep {all} [x] of row", Phrase("keep {{all}} [[x]] of {key}", ("key", "row")));
    }

    private const string Manifest = """
        {
          "graph": "demo", "input": "Seed",
          "stages": [
            {
              "name": "pick-trees", "description": "Keeps tall trees.", "input": "Seed", "output": "Forest", "schemaVersion": 1, "code": "src/Demo/PickTrees.cs",
              "items": "trees",
              "steps": [
                { "operator": "group-by", "parameters": { "key": "height" } },
                { "operator": "partition-by-size", "parameters": { "minimum": "3" } }
              ],
              "judgments": { "height": "How tall the tree is." }
            },
            { "name": "count", "description": "Counts.", "input": "Forest", "output": "Seed", "schemaVersion": 1, "code": "src/Demo/Count.cs" }
          ],
          "operators": {
            "group-by": { "description": "Splits items into groups by key.", "phrase": "group by {key}" },
            "partition-by-size": "Keeps groups of at least minimum items."
          },
          "types": { "Seed": { "name": "string" }, "Forest": { "trees": "string[]" } }
        }
        """;

    [Fact]
    public void Starts_with_what_the_steps_run_over_then_one_line_per_step()
    {
        var manifest = ManifestView.Parse(Manifest);

        Assert.Equal(
            "trees\n| group by height\n| partition-by-size (minimum: 3)",
            PipelineText.Render(manifest, manifest.Stages[0]));
    }

    [Fact]
    public void A_plain_stage_has_no_pipeline_text()
    {
        var manifest = ManifestView.Parse(Manifest);

        Assert.Null(PipelineText.Render(manifest, manifest.Stages[1]));
    }

    [Fact]
    public void A_composed_stage_that_names_no_items_starts_with_items()
    {
        var manifest = ManifestView.Parse(Manifest.Replace("\"items\": \"trees\",", ""));

        Assert.StartsWith("items\n| group by", PipelineText.Render(manifest, manifest.Stages[0]));
    }

    // Steps as the C# operators write them, read back as a manifest would: operator, its generic phrase, the step's own phrase and parameters.
    private static string Line(StepInfo step) =>
        PipelineText.Phrase(step.Operator, step.Phrase ?? step.OperatorPhrase, step.Parameters);

    private sealed record Shot(string Key, DateTime? Time);

    private static readonly Judgment<Func<Shot, DateTime?>> T = Judgment.Of("t", "When the shot was taken.", (Shot s) => s.Time);

    private static Judgment<Func<IReadOnlyList<Shot>, Shot, bool>>[] Breaks(params string[] names) =>
        [.. names.Select(n => Judgment.Of(n, "Breaks.", (IReadOnlyList<Shot> _, Shot _) => false))];

    private static StepInfo SessionStep(string? groupsAre, params string[] breakWhen)
    {
        var start = Pipeline.Of<Shot>().GroupBy(Judgment.Of("all", "One group.", (Shot _) => 0));
        var pipeline = groupsAre is null
            ? start.Session(T, TimeSpan.FromSeconds(2), Breaks(breakWhen))
            : start.Session(T, TimeSpan.FromSeconds(2), groupsAre, Breaks(breakWhen));
        return pipeline.Steps[^1];
    }

    [Fact]
    public void A_session_step_reads_with_the_noun_the_stage_gives_its_groups()
    {
        Assert.Equal("start a new group when: a, b, c, or more than 2 s since the previous t", Line(SessionStep("group", "a", "b", "c")));
        Assert.Equal("start a new session when: a, b, c, or more than 2 s since the previous t", Line(SessionStep(null, "a", "b", "c")));
    }

    [Fact]
    public void A_session_steps_break_judgments_read_as_a_list_for_any_count()
    {
        Assert.Equal("start a new session when: a, b, c, or more than 2 s since the previous t", Line(SessionStep(null, "a", "b", "c")));
        Assert.Equal("start a new session when: a, b, or more than 2 s since the previous t", Line(SessionStep(null, "a", "b")));
        Assert.Equal("start a new session when: a, or more than 2 s since the previous t", Line(SessionStep(null, "a")));
        Assert.Equal("start a new session when: more than 2 s since the previous t", Line(SessionStep(null)));
    }

    [Fact]
    public void A_reworded_split_small_groups_step_reads_in_the_stages_words()
    {
        var step = Pipeline.Of<Shot>().GroupBy(Judgment.Of("all", "One group.", (Shot _) => 0))
            .SplitSmallGroups(minimum: 3, keptAs: "bracket", splitAs: "single")
            .ReadsAs("groups of {minimum} or more are a {keptAs}; split the rest into {splitAs}s")
            .Steps[^1];

        Assert.Equal("groups of 3 or more are a bracket; split the rest into singles", Line(step));
    }

    private const string Reworded = """
        {
          "graph": "demo", "input": "Seed",
          "stages": [
            {
              "name": "pick-trees", "description": "Keeps tall trees.", "input": "Seed", "output": "Seed", "schemaVersion": 1, "code": "src/Demo/PickTrees.cs",
              "items": "trees",
              "steps": [
                { "operator": "group-by", "parameters": { "key": "height" }, "phrase": "put trees of one {key} together" },
                { "operator": "split-small-groups", "parameters": { "minimum": "3", "keptAs": "stand", "splitAs": "lone" }, "phrase": "groups of {minimum} or more are a {keptAs}" },
                { "operator": "group-by", "parameters": { "key": "girth" } }
              ],
              "judgments": { "height": "How tall the tree is.", "girth": "How wide the tree is." }
            }
          ],
          "operators": {
            "group-by": { "description": "Splits items into groups by key.", "phrase": "group by {key}" },
            "split-small-groups": { "description": "Keeps big groups.", "phrase": "keep groups of {minimum} or more whole as {keptAs}; split the rest into groups of one, each {splitAs}" }
          },
          "types": { "Seed": { "name": "string" } }
        }
        """;

    [Fact]
    public void A_steps_own_phrase_replaces_its_operators_phrase_for_that_step_only_and_hides_no_parameter()
    {
        var manifest = ManifestView.Parse(Reworded);

        Assert.Equal(
            "trees\n| put trees of one height together\n| groups of 3 or more are a stand (splitAs: lone)\n| group by girth",
            PipelineText.Render(manifest, manifest.Stages[0]));
    }

    // A manifest exactly as Seamlineage 0.1.0 wrote it: its own operator phrases, breakWhen joined with " or ", no
    // groups parameter and no step phrases. It must read exactly as it did under 0.1.0.
    private const string Manifest010 = """
        {
          "graph": "harvest",
          "input": "PickLog",
          "stages": [
            {
              "name": "group-baskets",
              "description": "Groups picks into baskets.",
              "input": "PickLog",
              "output": "Baskets",
              "schemaVersion": 1,
              "code": "src/Harvest/GroupBaskets.cs",
              "items": "accepted picks",
              "steps": [
                {
                  "operator": "group-by",
                  "parameters": {
                    "key": "row"
                  }
                },
                {
                  "operator": "order-by",
                  "parameters": {
                    "by": "picked-at, then id"
                  }
                },
                {
                  "operator": "session",
                  "parameters": {
                    "at": "picked-at",
                    "maxGap": "5 min",
                    "breakWhen": "variety-changes or basket-full"
                  }
                },
                {
                  "operator": "split-small-groups",
                  "parameters": {
                    "minimum": "3",
                    "keptAs": "basket",
                    "splitAs": "loose"
                  }
                }
              ],
              "judgments": {
                "row": "The row part of the tree id.",
                "picked-at": "When the fruit was picked.",
                "id": "The pick's id.",
                "variety-changes": "The pick is a different variety from the one before it.",
                "basket-full": "The basket holds 20 picks."
              }
            }
          ],
          "operators": {
            "group-by": {
              "description": "Splits the items into groups that share a key, in the order each key first appears.",
              "phrase": "group by {key}"
            },
            "order-by": {
              "description": "Sorts the items within each group by the keys in turn.",
              "phrase": "order each group by {by}"
            },
            "session": {
              "description": "Splits each ordered group into sessions.",
              "phrase": "start a new session when: more than {maxGap} since the previous {at}[, or {breakWhen}]"
            },
            "split-small-groups": {
              "description": "Keeps each group of at least minimum items whole.",
              "phrase": "keep groups of {minimum} or more whole as {keptAs}; split the rest into groups of one, each {splitAs}"
            }
          },
          "types": {
            "Baskets": { "groups": "string[]" },
            "PickLog": { "picks": "string[]" }
          }
        }
        """;

    [Fact]
    public void A_manifest_written_by_0_1_0_reads_exactly_as_before()
    {
        var manifest = ManifestView.Parse(Manifest010);

        Assert.Equal(
            "accepted picks\n"
            + "| group by row\n"
            + "| order each group by picked-at, then id\n"
            + "| start a new session when: more than 5 min since the previous picked-at, or variety-changes or basket-full\n"
            + "| keep groups of 3 or more whole as basket; split the rest into groups of one, each loose",
            PipelineText.Render(manifest, manifest.Stages[0]));
    }
}
