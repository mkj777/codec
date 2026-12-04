using Codec.Services.Importing;

namespace Codec.Notices;

/// <summary>
/// The list of games a scan found but could not add, and how it rides on the scan's result
/// card. Only a scan the player started gets the list: the quiet scan at app start reports the
/// way it always has, and its problems stay in the scan log.
/// </summary>
public static class ScanResultNotice
{
    /// <summary>The rows to show for a finished session, sorted by name, each game once per reason.</summary>
    public static IReadOnlyList<NoticeDetailItem> ProblemsToShow(IEnumerable<ImportIssue> issues, bool startedByUser)
    {
        if (!startedByUser)
            return [];

        return issues
            .Distinct()
            .OrderBy(issue => issue.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(issue => new NoticeDetailItem(issue.Name, issue.ReasonText))
            .ToArray();
    }

    /// <summary>
    /// A result card with problems to show stays until it is closed and says how many there
    /// were; without any it is left exactly as it was.
    /// </summary>
    public static NoticeSpec WithProblems(NoticeSpec result, IReadOnlyList<NoticeDetailItem> problems)
    {
        if (problems.Count == 0)
            return result;

        return result with
        {
            Detail = CountText(problems.Count),
            Items = problems,
            IsDismissible = true,
            AutoHides = false,
        };
    }

    /// <summary>The line under "Library updated": what the scan added, including nothing.</summary>
    public static string AddedText(int count) => count switch
    {
        <= 0 => "No new games added",
        1 => "1 game added",
        _ => $"{count} games added",
    };

    public static string CountText(int count) =>
        count == 1 ? "1 game could not be added" : $"{count} games could not be added";
}
