namespace Seamlineage.Contracts;

/// <summary>
/// One node of a graph, type-erased so hosts can run any graph generically. <see cref="Steps"/> and
/// <see cref="Items"/> are set when the stage is composed from generic operators (<see cref="IComposedStage"/>), and
/// null for a plain stage; <see cref="ExampleView"/> when the stage declares one (<see cref="IHasExampleView"/>).
/// </summary>
public sealed record StageNode(
    string Name,
    string Description,
    Type StageType,
    Type InputType,
    Type OutputType,
    int SchemaVersion,
    Func<object, StageContext, StageResult<object>> Invoke,
    IReadOnlyList<StepInfo>? Steps = null,
    string? Items = null,
    ExampleView? ExampleView = null);

/// <summary>
/// A linear pipeline: the product's description of what happens, independent of where it runs. However it is made, every
/// stage has its own name and none is named <see cref="InputEdge"/>, ignoring case, so an edge's name (and with it the
/// idempotency key) names one edge. Every stage's name is kebab-case, so it is safe as a file and folder name.
/// </summary>
/// <exception cref="ArgumentException">Two stages share a name, a stage is named <see cref="InputEdge"/>, or a stage's name is not kebab-case.</exception>
public sealed record Graph(string Name, Type InputType, IReadOnlyList<StageNode> Stages)
{
    /// <summary>The name of the edge that carries the graph's input. No stage may have it, in any letter case.</summary>
    public const string InputEdge = "input";

    private readonly IReadOnlyList<StageNode> _stages = Checked(Name, Stages);

    /// <summary>The stages in execution order, copied from the list given, so a later change to that list changes nothing here.</summary>
    public IReadOnlyList<StageNode> Stages
    {
        get => _stages;
        init => _stages = Checked(Name, value);
    }

    public static GraphBuilder<T> Start<T>(string name) => new(name, typeof(T), []);

    // Names are compared ignoring case: names that differ only in case would share one examples folder on Windows.
    private static IReadOnlyList<StageNode> Checked(string graph, IReadOnlyList<StageNode> given)
    {
        ArgumentNullException.ThrowIfNull(given, nameof(Stages));
        IReadOnlyList<StageNode> stages = [.. given];
        if (stages.FirstOrDefault(s => string.Equals(s.Name, InputEdge, StringComparison.OrdinalIgnoreCase)) is { } reserved)
            throw new ArgumentException($"Graph '{graph}' has a stage named '{reserved.Name}'. In any letter case, that name is reserved for the graph's input edge.");
        if (stages.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            throw new ArgumentException($"Graph '{graph}' has stages with the same name, ignoring case: {string.Join(", ", repeated.Select(s => $"'{s.Name}'"))}. Every stage needs its own name.");
        if (stages.FirstOrDefault(s => !IsKebabCase(s.Name)) is { } invalid)
            throw new ArgumentException($"Graph '{graph}' has a stage named '{invalid.Name}', which is not kebab-case: lowercase letters a-z and digits, in groups joined by single hyphens.");
        return stages;
    }

    // Groups of ASCII lowercase letters or digits joined by single hyphens. Checked character by character: a regex's $
    // would let a trailing newline through.
    private static bool IsKebabCase(string? name) =>
        name is not null && name.Split('-').All(group => group.Length > 0 && group.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)));
}

public sealed class GraphBuilder<TCurrent>
{
    private readonly string _name;
    private readonly Type _inputType;
    private readonly List<StageNode> _stages;

    internal GraphBuilder(string name, Type inputType, List<StageNode> stages)
    {
        _name = name;
        _inputType = inputType;
        _stages = stages;
    }

    /// <param name="name">kebab-case (lowercase letters a-z and digits, in groups joined by single hyphens); also the folder name of the stage's examples. Unique in the graph and not <c>input</c>, ignoring case.</param>
    /// <param name="description">One sentence a reviewer reads in the manifest: what this stage decides.</param>
    public GraphBuilder<TNext> Then<TNext>(string name, string description, IStage<TCurrent, TNext> stage, int schemaVersion = 1)
        where TNext : notnull
    {
        var composed = stage as IComposedStage;
        var node = new StageNode(name, description, stage.GetType(), typeof(TCurrent), typeof(TNext), schemaVersion, (input, ctx) =>
        {
            var result = stage.Run((TCurrent)input, ctx);
            return new StageResult<object>(result.Output, result.Effects);
        }, composed?.Steps, composed?.Items, (stage as IHasExampleView)?.ExampleView);
        return new GraphBuilder<TNext>(_name, _inputType, [.. _stages, node]);
    }

    /// <exception cref="ArgumentException">Two stages share a name or a stage is named <see cref="Graph.InputEdge"/>, ignoring case, or a stage's name is not kebab-case.</exception>
    public Graph Build() => new(_name, _inputType, _stages);
}
