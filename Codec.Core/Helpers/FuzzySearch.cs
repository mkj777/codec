namespace Codec.Helpers;

/// <summary>
/// Forgiving matching for the library search. Both sides are expected to be normalised
/// already: lower case, accents stripped, words separated by single spaces.
/// </summary>
public static class FuzzySearch
{
    /// <summary>
    /// How many slips a token of this length is allowed. Short tokens stay exact, because one
    /// slip in three letters matches half the library.
    /// </summary>
    public static int Tolerance(int tokenLength) => tokenLength switch
    {
        <= 3 => 0,
        <= 6 => 1,
        _ => 2,
    };

    /// <summary>True when the token is inside the name as typed.</summary>
    public static bool ContainsExactly(string name, string token)
        => name.Contains(token, StringComparison.Ordinal);

    /// <summary>
    /// True when the token is inside the name, or is within a slip or two of the start of one
    /// of its words, so a half-typed word with a typo still finds its game.
    /// </summary>
    public static bool Matches(string name, string token)
    {
        if (token.Length == 0 || ContainsExactly(name, token))
            return true;

        int allowed = Tolerance(token.Length);
        if (allowed == 0)
            return false;

        foreach (string word in name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            // A word is compared whole and as a prefix of the token's length, so "witcher"
            // still matches "witcjer" and "witch" still matches "wicth" while typing.
            if (Distance(token, word, allowed) <= allowed)
                return true;

            int prefixLength = Math.Min(word.Length, token.Length);
            if (prefixLength < word.Length && Distance(token, word[..prefixLength], allowed) <= allowed)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Optimal string alignment distance, where swapping two neighbours is one slip. Returns
    /// something above <paramref name="limit"/> as soon as it is certain to exceed it.
    /// </summary>
    private static int Distance(string a, string b, int limit)
    {
        if (Math.Abs(a.Length - b.Length) > limit)
            return limit + 1;

        int[] beforePrevious = new int[b.Length + 1];
        int[] previous = new int[b.Length + 1];
        int[] current = new int[b.Length + 1];

        for (int j = 0; j <= b.Length; j++)
            previous[j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            int rowMinimum = current[0];

            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int value = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + cost);

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    value = Math.Min(value, beforePrevious[j - 2] + 1);

                current[j] = value;
                rowMinimum = Math.Min(rowMinimum, value);
            }

            if (rowMinimum > limit)
                return limit + 1;

            (beforePrevious, previous, current) = (previous, current, beforePrevious);
        }

        return previous[b.Length];
    }
}
