using Codec.Models;
using Codec.Services.Logging;
using System.Collections.Generic;

namespace Codec.Services.Importing
{
    public enum ImportEnqueueResultStatus
    {
        Accepted,
        Duplicate,
        Invalid,
        /// <summary>The path was fine but the file is no longer there.</summary>
        Missing,
        Error
    }

    public sealed record ImportEnqueueResult(ImportEnqueueResultStatus Status, string Message)
    {
        public bool IsAccepted => Status == ImportEnqueueResultStatus.Accepted;
    }

    public enum GameImportResultStatus
    {
        Added,
        Duplicate,
        Invalid,
        Failed
    }

    public sealed record GameImportResult(GameImportResultStatus Status, string Message, Game? Game)
    {
        /// <summary>
        /// Why a game that was found did not make it in, when that is worth telling the player.
        /// Null for an added game, a duplicate, and anything judged not to be a game.
        /// </summary>
        public ImportIssueReason? Issue { get; init; }

        /// <summary>True for a game that has its name and its cover, while everything else about it is still to come.</summary>
        public bool DetailsFollow { get; init; }

        public static GameImportResult Added(Game game, string message) => new(GameImportResultStatus.Added, message, game);
        public static GameImportResult Duplicate(string message) => new(GameImportResultStatus.Duplicate, message, null);
        public static GameImportResult Invalid(string message, ImportIssueReason? issue = null) => new(GameImportResultStatus.Invalid, message, null) { Issue = issue };
        public static GameImportResult Failed(string message, ImportIssueReason issue = ImportIssueReason.Unexpected) => new(GameImportResultStatus.Failed, message, null) { Issue = issue };
    }

    /// <summary>
    /// The few reasons a found game can fail to be added, as the player is told them. The
    /// technical detail stays in the scan log.
    /// </summary>
    public enum ImportIssueReason
    {
        ArtworkMissing,
        FilesMissing,
        CouldNotCheckOnline,
        Unreadable,
        Unexpected
    }

    /// <summary>One game a scan found but could not add.</summary>
    public sealed record ImportIssue(string Name, ImportIssueReason Reason)
    {
        public string ReasonText => Describe(Reason);

        /// <summary>The same line for when nobody could be asked and Sundown does it again without the player.</summary>
        public string ReasonTextWithRetry => Reason is ImportIssueReason.ArtworkMissing or ImportIssueReason.CouldNotCheckOnline
            ? "Could not be loaded just now. Sundown tries again by itself in a moment"
            : ReasonText;

        /// <summary>One plain line per reason, for someone who does not care how Sundown works.</summary>
        public static string Describe(ImportIssueReason reason) => reason switch
        {
            ImportIssueReason.ArtworkMissing => "Artwork could not be downloaded. Check your connection and scan again",
            ImportIssueReason.FilesMissing => "A file this game needs is missing. Check its folder and scan again",
            ImportIssueReason.CouldNotCheckOnline => "Could not be checked online. Check your connection and scan again",
            ImportIssueReason.Unreadable => "This game could not be read. Check its folder and scan again",
            _ => "Something went wrong while adding it. Try scanning again",
        };
    }

    public sealed record GameImportRequest(
        string ExecutablePath,
        string FolderLocation,
        string NameHint,
        string ImportSource,
        int? SteamAppId = null,
        int? RawgId = null,
        bool IsManual = false,
        string? LaunchScriptPath = null,
        int? IgdbId = null,
        string? EpicAppId = null,
        ScanLogBatch? LogBatch = null,
        string? MetadataLookupName = null,
        bool IsLookupOpen = false);

    public enum ImportNotificationSeverity
    {
        Informational,
        Success,
        Warning,
        Error
    }

    /// <summary>
    /// ResultStatus carries why a manual import ended, so the view can tell a file that is not
    /// a game from an import that failed on the network or on artwork.
    /// </summary>
    public sealed record ImportNotification(
        string Title,
        string Message,
        ImportNotificationSeverity Severity,
        bool AutoHide = true,
        bool IsManual = false,
        GameImportResultStatus? ResultStatus = null);

    /// <summary>How the last scan of an import session ended. None while running or when no scan ran.</summary>
    public enum ScanOutcome
    {
        None,
        Completed,
        /// <summary>Ran to the end, but a source could not be checked or some games could not be added.</summary>
        Incomplete,
        /// <summary>Stopped on an error before it reached the end.</summary>
        Stopped,
        Cancelled
    }

    public sealed record GameImportStatusSnapshot(
        bool IsActive,
        bool IsScanning,
        string Message,
        int QueuedCount,
        int ProcessingCount,
        int AddedCount,
        int SkippedCount,
        int FailedCount,
        ScanOutcome Outcome = ScanOutcome.None,
        IReadOnlyList<ImportIssue>? Issues = null)
    {
        /// <summary>What the session found but could not add, in the order it happened.</summary>
        public IReadOnlyList<ImportIssue> Issues { get; init; } = Issues ?? [];
    }
}
