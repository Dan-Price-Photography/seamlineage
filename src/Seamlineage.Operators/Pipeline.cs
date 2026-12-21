using Seamlineage.Contracts;

namespace Seamlineage.Operators;

/// <summary>
/// A chain of generic operators that both runs and describes itself: <see cref="Run"/> applies the steps in order,
/// and <see cref="Steps"/> lists them as data for the manifest. Built once; holds no state between runs.
/// </summary>
public sealed class Pipeline<TIn, TOut>
{
    private readonly Func<TIn, TOut> _run;

    internal Pipeline(Func<TIn, TOut> run, IReadOnlyList<StepInfo> steps, string items)
    {
        _run = run;
        Steps = steps;
        Items = items;
    }

    public IReadOnlyList<StepInfo> Steps { get; }

    /// <summary>What the pipeline runs over, as a reviewer reads it: the first line of its pipeline text.</summary>
    public string Items { get; }

    public TOut Run(TIn input) => _run(input);

    /// <summary>
    /// Words the last step in the stage's own terms: <paramref name="phrase"/> is a phrase template over that step's
    /// parameters (<c>{name}</c>, <c>[...]</c>; spec/manifest.md) that replaces its operator's phrase in the pipeline
    /// text. What the step does, its operator and its parameters are unchanged, and a parameter the phrase does not
    /// show is still appended to the line.
    /// </summary>
    public Pipeline<TIn, TOut> ReadsAs(string phrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phrase);
        if (Steps.Count == 0) throw new InvalidOperationException("ReadsAs words the last step; the pipeline has no steps yet.");
        return new Pipeline<TIn, TOut>(_run, [.. Steps.Take(Steps.Count - 1), Steps[^1] with { Phrase = phrase }], Items);
    }

    internal Pipeline<TIn, TNext> Then<TNext>(StepInfo step, Func<TOut, TNext> next)
    {
        var run = _run;
        return new Pipeline<TIn, TNext>(input => next(run(input)), [.. Steps, step], Items);
    }
}

public static class Pipeline
{
    /// <summary>An empty pipeline over a list of items; add operators to it.</summary>
    /// <param name="items">What the items are, as a reviewer reads it (e.g. "accepted picks").</param>
    public static Pipeline<IReadOnlyList<T>, IReadOnlyList<T>> Of<T>(string items = "items") => new(list => list, [], items);
}
