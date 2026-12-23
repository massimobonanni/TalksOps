using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TalksOps.ApiClient.Contracts;

namespace TalksOps.Vote.Pages;

/// <summary>Handles anonymous feedback without reproducing the API's availability rules.</summary>
public sealed class FeedbackModel(IHttpClientFactory clients, ILogger<FeedbackModel> logger) : PageModel
{
    /// <summary>Gets the participant's submitted values.</summary>
    [BindProperty]
    public FeedbackInput Input { get; set; } = new();

    /// <summary>Gets the currently available feedback titles.</summary>
    public PublicFeedbackDto? Feedback { get; private set; }

    /// <summary>Gets the error to show to the participant.</summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>Gets whether the API accepted the feedback.</summary>
    public bool Submitted { get; private set; }

    /// <summary>Loads the public feedback form.</summary>
    public async Task<IActionResult> OnGetAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await this.LoadAsync(sessionId, cancellationToken);
        return this.Page();
    }

    /// <summary>Validates and submits a participant's feedback.</summary>
    public async Task<IActionResult> OnPostAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        if (!this.ModelState.IsValid)
        {
            await this.LoadAsync(sessionId, cancellationToken);
            return this.Page();
        }

        try
        {
            using var client = clients.CreateClient("TalksOpsApi");
            using var response = await client.PostAsJsonAsync($"api/feedback/{sessionId}",
                new SubmitFeedbackRequest(this.Input.SessionRating!.Value, this.Input.SpeakerRating!.Value, this.Input.Comment),
                cancellationToken);
            if (response.StatusCode == HttpStatusCode.Created)
            {
                this.Submitted = true;
            }
            else
            {
                this.SetError(response, isSubmission: true);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Unable to submit public feedback for {SessionId}.", sessionId);
            this.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            this.ErrorMessage = "Unable to send feedback. Please try again later.";
        }

        return this.Page();
    }

    private async Task LoadAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        try
        {
            using var client = clients.CreateClient("TalksOpsApi");
            using var response = await client.GetAsync($"api/feedback/{sessionId}", cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                this.SetError(response, isSubmission: false);
                return;
            }

            var feedback = await response.Content.ReadFromJsonAsync<PublicFeedbackDto>(cancellationToken);
            if (feedback is null)
            {
                throw new JsonException("The feedback response is empty.");
            }

            if (!feedback.Available)
            {
                this.SetUnavailable();
                return;
            }

            if (feedback.EventTitle is null || feedback.Title is null)
            {
                throw new JsonException("The feedback response is missing its titles.");
            }

            this.Feedback = feedback;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Unable to load public feedback for {SessionId}.", sessionId);
            this.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            this.ErrorMessage = "Unable to load feedback. Please try again later.";
        }
    }

    private void SetError(HttpResponseMessage response, bool isSubmission)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            this.SetUnavailable();
            return;
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            this.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            this.ErrorMessage = "Too many requests. Please wait before trying again.";
            if (response.Headers.TryGetValues("Retry-After", out var retryAfter))
            {
                var retryAfterValue = string.Join(", ", retryAfter);
                this.Response.Headers.RetryAfter = retryAfterValue;
                this.ErrorMessage += $" Retry-After: {retryAfterValue}.";
            }

            return;
        }

        this.Response.StatusCode = (int)response.StatusCode is >= 400 and <= 599
            ? (int)response.StatusCode
            : StatusCodes.Status502BadGateway;
        this.ErrorMessage = isSubmission && response.StatusCode == HttpStatusCode.BadRequest
            ? "Feedback was not accepted. Check the ratings and comment."
            : $"Unable to {(isSubmission ? "send" : "load")} feedback (API status {(int)response.StatusCode}).";
    }

    private void SetUnavailable()
    {
        this.Response.StatusCode = StatusCodes.Status404NotFound;
        this.ErrorMessage = "Feedback is not available.";
    }
}

/// <summary>Participant-supplied feedback fields.</summary>
public sealed class FeedbackInput
{
    /// <summary>Gets or sets the session rating.</summary>
    [Required(ErrorMessage = "The session rating is required.")]
    [Range(1, 10, ErrorMessage = "The session rating must be a whole number from 1 to 10.")]
    public int? SessionRating { get; set; }

    /// <summary>Gets or sets the speaker rating.</summary>
    [Required(ErrorMessage = "The speaker rating is required.")]
    [Range(1, 10, ErrorMessage = "The speaker rating must be a whole number from 1 to 10.")]
    public int? SpeakerRating { get; set; }

    /// <summary>Gets or sets the optional comment.</summary>
    [StringLength(4000, ErrorMessage = "The comment cannot exceed 4000 characters.")]
    public string? Comment { get; set; }
}
