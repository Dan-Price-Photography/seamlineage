using System.Globalization;
using Seamlineage.Contracts;

namespace Seamlineage.Operators;

public static class SessionOperator
{
    public const string Description =
        "Splits each ordered group into sessions: an item joins the current session when its time is at most maxGap "
        + "after the time of the previous item and no breakWhen judgment holds; otherwise it starts a new one. "
        + "An item with no time is a session of its own.";

    public const string Phrase = "start a new {groups} when: [{breakWhen}, or ]more than {maxGap} since the previous {at}";

    /// <summary>What a session is called when the stage names nothing better.</summary>
    public const string DefaultGroups = "session";

    /// <param name="at">The item's time; null means it can't be placed, so it stands alone.</param>
    /// <param name="breakWhen">Each is asked (session so far, next item); any true starts a new session.</param>
    public static Pipeline<TIn, IReadOnlyList<IReadOnlyList<T>>> Session<TIn, T>(
        this Pipeline<TIn, IReadOnlyList<IReadOnlyList<T>>> pipeline,
        Judgment<Func<T, DateTime?>> at,
        TimeSpan maxGap,
        params Judgment<Func<IReadOnlyList<T>, T, bool>>[] breakWhen) =>
        pipeline.Session(at, maxGap, DefaultGroups, breakWhen);

    /// <param name="at">The item's time; null means it can't be placed, so it stands alone.</param>
    /// <param name="groupsAre">
    /// What one of these sessions is called in the stage's words, a singular noun (e.g. "group", "basket"). It only
    /// changes how the step reads (the <c>groups</c> parameter); the sessions are the same.
    /// </param>
    /// <param name="breakWhen">Each is asked (session so far, next item); any true starts a new session.</param>
    public static Pipeline<TIn, IReadOnlyList<IReadOnlyList<T>>> Session<TIn, T>(
        this Pipeline<TIn, IReadOnlyList<IReadOnlyList<T>>> pipeline,
        Judgment<Func<T, DateTime?>> at,
        TimeSpan maxGap,
        string groupsAre,
        params Judgment<Func<IReadOnlyList<T>, T, bool>>[] breakWhen)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupsAre);
        List<KeyValuePair<string, string>> parameters = [new("at", at.Name), new("maxGap", Duration(maxGap))];
        // A list reads as a list: names separated by ", ", so the phrase can end it with ", or ..." (spec/manifest.md).
        if (breakWhen.Length > 0) parameters.Add(new("breakWhen", string.Join(", ", breakWhen.Select(b => b.Name))));
        parameters.Add(new("groups", groupsAre));
        var step = new StepInfo("session", Description, parameters, [at.Info, .. breakWhen.Select(b => b.Info)], Phrase);

        return pipeline.Then(step, groups =>
        {
            var sessions = new List<IReadOnlyList<T>>();
            foreach (var group in groups)
            {
                var current = new List<T>();
                DateTime? previous = null;
                foreach (var item in group)
                {
                    var time = at.Apply(item);
                    var joins = current.Count > 0
                        && time is { } t && previous is { } p && t - p <= maxGap
                        && !breakWhen.Any(b => b.Apply(current, item));
                    if (!joins && current.Count > 0)
                    {
                        sessions.Add(current);
                        current = [];
                    }
                    current.Add(item);
                    previous = time;
                }
                if (current.Count > 0) sessions.Add(current);
            }
            return (IReadOnlyList<IReadOnlyList<T>>)sessions;
        });
    }

    // As a reviewer reads it: whole hours in h, whole minutes in min, anything else in seconds.
    private static string Duration(TimeSpan span) =>
        span > TimeSpan.Zero && span.Ticks % TimeSpan.TicksPerHour == 0 ? $"{(long)span.TotalHours} h"
        : span > TimeSpan.Zero && span.Ticks % TimeSpan.TicksPerMinute == 0 ? $"{(long)span.TotalMinutes} min"
        : span.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s";
}
