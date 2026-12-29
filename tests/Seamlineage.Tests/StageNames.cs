namespace Seamlineage.Tests;

/// <summary>
/// Stage names on each side of the kebab-case rule (spec/manifest.md, Stage names). The rule is written twice, for .NET
/// graphs and for manifests; <see cref="GraphTests"/> and <see cref="CliTests"/> hold both to this one list.
/// </summary>
internal static class StageNames
{
    public static readonly string[] Refused =
    [
        "../evil", "..\\evil", "../../evil", "..", ".", "a/b", "a\\b", "/evil", "C:\\evil", "C:evil",
        "", " ", "pick apples", "pick.md", "pick_apples", "PickApples", "pickApples", "Pick",
        "-", "-pick", "pick-", "pick--apples", "pick\n", "\npick", "pick\r\n", "pick\0", "p\u00eache", "pick-\u0663",
    ];

    public static readonly string[] Accepted = ["pick", "pick-2", "input-check", "2", "2-pick", "a-b-c"];
}
