using System.Globalization;

namespace Lightlag.Sim.Core;

/// <summary>Small helpers for the texts a player reads.</summary>
public static class Wording
{
    /// <summary>"1 ship", "3 ships".</summary>
    public static string Count(int n, string thing) => $"{n} {thing}{(n == 1 ? "" : "s")}";

    /// <summary>The day a game hour falls on: "Day 72".</summary>
    public static string Day(double hour) => $"Day {GameTime.DayOf((long)Math.Max(0, hour))}";

    /// <summary>
    /// Numbers are written the same way on every computer ("1,234.5", "60 %"). Event texts and reports are part of the
    /// game's state, so on a PC set to another language the same game came out different and its replay "failed".
    /// Every new or loaded game sets it, and the game program as it starts.
    /// </summary>
    public static void UseOneCulture()
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    /// <summary>Starts with a vowel but is said with a "you": a uranium mine, a unit.</summary>
    private static readonly string[] SaidWithYou = { "ura", "unit", "uniq", "unif", "univ", "unio", "use" };

    /// <summary>The word with its article: "a mine", "an orbital platform".</summary>
    public static string A(string noun) =>
        noun.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(noun[0])) && !SaidWithYou.Any(s => noun.StartsWith(s, StringComparison.OrdinalIgnoreCase))
            ? $"an {noun}" : $"a {noun}";

    /// <summary>The text with its first letter in capitals, for the start of a line.</summary>
    public static string Start(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
