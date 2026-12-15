namespace TalksOps.Core.Domain;

/// <summary>Summarizes the feedback submitted for a session.</summary>
public sealed record SessionFeedbackSummary
{
    /// <summary>Gets the total number of feedback responses.</summary>
    public int FeedbackCount { get; init; }

    /// <summary>Gets the number of responses containing a non-whitespace comment.</summary>
    public int CommentCount { get; init; }

    /// <summary>Gets the unrounded average session rating.</summary>
    public double AverageSessionRating { get; init; }

    /// <summary>Gets the unrounded average speaker rating.</summary>
    public double AverageSpeakerRating { get; init; }
}
