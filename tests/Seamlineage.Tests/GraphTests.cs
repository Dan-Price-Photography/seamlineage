using Seamlineage.Contracts;

namespace Seamlineage.Tests;

public class GraphTests
{
    [Fact]
    public void Builds_a_linear_graph_of_named_stages_in_order()
    {
        var graph = Garden.Define();

        Assert.Equal("garden", graph.Name);
        Assert.Equal(typeof(Garden.Packet), graph.InputType);
        Assert.Equal(["sow", "count"], graph.Stages.Select(s => s.Name));
        Assert.Equal(typeof(Garden.Bed), graph.Stages[0].OutputType);
        Assert.Equal(typeof(Garden.Bed), graph.Stages[1].InputType);
        Assert.Equal(2, graph.Stages[1].SchemaVersion);
    }

    [Fact]
    public void Invokes_a_stage_through_its_type_erased_node()
    {
        var node = Garden.Define().Stages[0];

        var result = node.Invoke(Garden.Sample, new StageContext("test", DateTimeOffset.UnixEpoch));

        var bed = Assert.IsType<Garden.Bed>(result.Output);
        Assert.Equal([Garden.Size.Large, Garden.Size.Small], bed.Rows.Select(r => r.Size));
        Assert.Empty(result.Effects);
    }

    [Fact]
    public void A_plain_stage_has_no_steps()
    {
        Assert.All(Garden.Define().Stages, s => Assert.Null(s.Steps));
    }

    [Fact]
    public void Wire_json_uses_camel_case_names_and_enum_values()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new Garden.Sown("pea", Garden.Size.Large), WireJson.Options);

        Assert.Contains("\"name\": \"pea\"", json);
        Assert.Contains("\"size\": \"large\"", json);
    }

    // Every public way to make a graph of stages with these names.
    public static TheoryData<string> Ways() => ["builder", "constructor", "with"];

    private static Graph Make(string way, params string[] names)
    {
        var node = Garden.Define().Stages[0];
        StageNode[] stages = [.. names.Select(name => node with { Name = name })];
        return way switch
        {
            "builder" => names.Aggregate(Graph.Start<Garden.Packet>("orchard"), (b, name) => b.Then(name, "Passes the packet on.", new Pass())).Build(),
            "constructor" => new Graph("orchard", typeof(Garden.Packet), stages),
            "with" => new Graph("orchard", typeof(Garden.Packet), []) with { Stages = stages },
            _ => throw new ArgumentOutOfRangeException(nameof(way), way, null),
        };
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void Refuses_two_stages_with_the_same_name_however_the_graph_is_made(string way)
    {
        var error = Assert.Throws<ArgumentException>(() => Make(way, "pick", "weigh", "pick"));

        Assert.Contains("'orchard'", error.Message);
        Assert.Contains("'pick'", error.Message);
        Assert.DoesNotContain("'weigh'", error.Message);
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void Refuses_stage_names_that_differ_only_in_case_showing_both_spellings(string way)
    {
        var error = Assert.Throws<ArgumentException>(() => Make(way, "pick", "Pick"));

        Assert.Contains("'orchard'", error.Message);
        Assert.Contains("'pick'", error.Message);
        Assert.Contains("'Pick'", error.Message);
    }

    [Theory]
    [InlineData("builder", "input")]
    [InlineData("builder", "Input")]
    [InlineData("builder", "INPUT")]
    [InlineData("constructor", "input")]
    [InlineData("constructor", "Input")]
    [InlineData("constructor", "INPUT")]
    [InlineData("with", "input")]
    [InlineData("with", "Input")]
    [InlineData("with", "INPUT")]
    public void Refuses_a_stage_named_input_in_any_letter_case(string way, string name)
    {
        var error = Assert.Throws<ArgumentException>(() => Make(way, "pick", name));

        Assert.Contains("'orchard'", error.Message);
        Assert.Contains($"'{name}'", error.Message);
        Assert.Contains("reserved for the graph's input edge", error.Message);
    }

    public static TheoryData<string, string> WaysAndNames(bool accepted)
    {
        var data = new TheoryData<string, string>();
        foreach (var way in new[] { "builder", "constructor", "with" })
            foreach (var name in accepted ? StageNames.Accepted : StageNames.Refused)
                data.Add(way, name);
        return data;
    }

    [Theory]
    [MemberData(nameof(WaysAndNames), false)]
    public void Refuses_a_stage_name_that_is_not_kebab_case_however_the_graph_is_made(string way, string name)
    {
        var error = Assert.Throws<ArgumentException>(() => Make(way, "weigh", name));

        Assert.Contains("'orchard'", error.Message);
        Assert.Contains($"'{name}'", error.Message);
        Assert.Contains("kebab-case", error.Message);
        Assert.DoesNotContain("'weigh'", error.Message);
    }

    [Theory]
    [MemberData(nameof(WaysAndNames), true)]
    public void Accepts_a_kebab_case_stage_name(string way, string name) =>
        Assert.Equal(["weigh", name], Make(way, "weigh", name).Stages.Select(s => s.Name));

    [Theory]
    [MemberData(nameof(Ways))]
    public void Accepts_different_names_including_ones_that_contain_input(string way) =>
        Assert.Equal(["pick", "pick-2", "input-check"], Make(way, "pick", "pick-2", "input-check").Stages.Select(s => s.Name));

    [Fact]
    public void Changing_the_list_a_graph_was_made_from_does_not_change_the_graph()
    {
        var stages = Garden.Define().Stages.ToList();
        var graph = new Graph("garden", typeof(Garden.Packet), stages);

        stages.Add(stages[0]);

        Assert.Equal(["sow", "count"], graph.Stages.Select(s => s.Name));
    }

    private sealed class Pass : IStage<Garden.Packet, Garden.Packet>
    {
        public StageResult<Garden.Packet> Run(Garden.Packet input, StageContext context) => StageResult<Garden.Packet>.Pure(input);
    }
}
