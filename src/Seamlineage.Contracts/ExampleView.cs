namespace Seamlineage.Contracts;

/// <summary>
/// One column of an example table: its heading, and either a dot-path to its value or a <paramref name="Template"/>
/// (spec/examples.md): text with <c>{dot.path}</c> placeholders, such as <c>{numerator}/{denominator}</c>, where
/// <c>{{</c> and <c>}}</c> are literal braces. Give one of them: use <see cref="FromTemplate"/> for a template column.
/// </summary>
public sealed record ExampleColumn(string Label, string? Path, string? Template = null)
{
    /// <summary>A column that shows several values of the item in one cell, e.g. <c>{numerator}/{denominator}</c>.</summary>
    public static ExampleColumn FromTemplate(string label, string template) => new(label, null, template);
}

/// <summary>
/// How a row's outcome is read from expected.json: <paramref name="From"/> names the list of output records; a row
/// matches the record holding a member (each item of <paramref name="Members"/>, or the record itself when that is
/// null) whose <paramref name="Match"/> value equals the row's; <paramref name="Columns"/> are read from that record.
/// </summary>
public sealed record ExampleOutcome(string From, string Match, IReadOnlyList<ExampleColumn> Columns, string? Members = null);

/// <summary>
/// How a stage's examples read as tables of input → outcome instead of JSON: one row per item of the
/// <paramref name="Rows"/> list in input.json, with <paramref name="Columns"/> read from each item, then its
/// <paramref name="Outcome"/> columns. Paths are dot-paths (spec/examples.md); no expressions.
/// </summary>
public sealed record ExampleView(string Rows, IReadOnlyList<ExampleColumn> Columns, ExampleOutcome? Outcome = null);

/// <summary>A stage that declares how its examples are tabulated; the view is written into the manifest.</summary>
public interface IHasExampleView
{
    ExampleView ExampleView { get; }
}
