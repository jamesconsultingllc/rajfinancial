// Copyright (c) RAJ Financial. All rights reserved.

namespace RajFinancial.Client.App.ViewModels;

using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RajFinancial.Client.Core.Services.Api;
using RajFinancial.Shared.Contracts.Ai;

/// <summary>
/// View-model for the "Ask" tab. Submits a natural-language question to
/// <c>POST /api/ai/ask</c> via <see cref="IApiClient"/> and exposes the structured
/// <see cref="AiAnsweredQuestion"/> response as bindable properties.
/// </summary>
/// <remarks>
/// <para>
/// The desktop client uses whatever AI provider the API is currently configured for;
/// in local dev that is Ollama via <c>OllamaChatClientProvider</c> against
/// <c>http://localhost:11434</c>. Replacing the provider is a server-side concern —
/// the client only knows about the typed envelope.
/// </para>
/// <para>
/// Question length matches the server-side validator (1..<see cref="MaxQuestionLength"/>
/// chars). Client-side enforcement keeps the submit command disabled until the input
/// is well-formed, but the server remains the source of truth.
/// </para>
/// </remarks>
public sealed partial class AiAskViewModel : ObservableObject
{
    /// <summary>
    /// Mirrors <c>AiAskRequestValidator.MaxQuestionLength</c>; kept as a literal here
    /// so the VM does not take a hard dependency on the API validator assembly.
    /// </summary>
    public const int MaxQuestionLength = 2000;

    private readonly IApiClient apiClient;
    private readonly ILogger<AiAskViewModel> logger;

    /// <summary>Creates the Ask view-model.</summary>
    public AiAskViewModel(IApiClient apiClient, ILogger<AiAskViewModel> logger)
    {
        this.apiClient = apiClient;
        this.logger = logger;
        Citations = [];
    }

    /// <summary>The user's pending question.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    private string question = string.Empty;

    /// <summary>The natural-language answer from the most recent successful response.</summary>
    [ObservableProperty]
    private string answer = string.Empty;

    /// <summary>The question the server echoed back with the answer (for display pairing).</summary>
    [ObservableProperty]
    private string echoedQuestion = string.Empty;

    /// <summary>
    /// Numeric citations from the most recent successful response. Empty for
    /// qualitative answers; populated when the model returns values backed by data.
    /// </summary>
    public ObservableCollection<AiCitation> Citations { get; }

    /// <summary>True while an HTTP request is in flight.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyCanExecuteChangedFor(nameof(AskCommand))]
    private bool isBusy;

    /// <summary>User-visible error message, set when <see cref="HasError"/> is true.</summary>
    [ObservableProperty]
    private string errorMessage = string.Empty;

    /// <summary>True when the most recent submission failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private bool hasError;

    /// <summary>True once the first answer has been received in this session.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    private bool hasAnswer;

    /// <summary>
    /// True when <see cref="Citations"/> has at least one entry. Bound by the View so
    /// the citations panel can show/hide via a real <see cref="bool"/> binding —
    /// Avalonia's <c>IsVisible</c> does not coerce <see cref="int"/> to <see cref="bool"/>.
    /// </summary>
    [ObservableProperty]
    private bool hasCitations;

    /// <summary>
    /// True before the first question (nothing asked, nothing loading, no error),
    /// so the chat panel can show its welcome prompt.
    /// </summary>
    public bool ShowEmptyState => !IsBusy && !HasAnswer && !HasError;

    /// <summary>Submit the current question.</summary>
    [RelayCommand(CanExecute = nameof(CanAsk))]
    private async Task AskAsync(CancellationToken cancellationToken)
    {
        var trimmed = (Question ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        IsBusy = true;
        HasError = false;
        ErrorMessage = string.Empty;

        // Clear the previous answer up-front so a failed (or in-flight) submission
        // never leaves the prior question's answer visible alongside an error banner
        // for the *new* question — that's a misleading-information bug. The
        // OperationCanceledException handler therefore lands in the same cleared
        // state, which is the correct outcome for a user-aborted ask.
        Answer = string.Empty;
        EchoedQuestion = string.Empty;
        Citations.Clear();
        HasAnswer = false;
        HasCitations = false;

        try
        {
            var response = await apiClient.AskAsync(
                new AiAskRequest { Question = trimmed },
                cancellationToken).ConfigureAwait(true);

            Answer = response.Answer;
            EchoedQuestion = response.Question;
            foreach (var citation in response.Citations)
            {
                Citations.Add(citation);
            }
            HasCitations = Citations.Count > 0;
            HasAnswer = true;
            LogAskAnswered(response.Citations.Count);
        }
        catch (OperationCanceledException)
        {
            // Cancellation is user-driven (window closing, navigation away). Error
            // state was already cleared at the top of the try block; the previous
            // answer was also cleared at submission start, so the UI lands in the
            // empty/idle state — which is the correct outcome for a user-aborted ask.
        }
        catch (ApiClientException ex)
        {
            HasError = true;
            ErrorMessage = MapErrorMessage(ex.StatusCode);
            LogAskFailedApi(ex, (int?)ex.StatusCode ?? 0);
        }
        catch (Exception ex)
        {
            HasError = true;
            ErrorMessage = "Could not reach the AI service — see logs.";
            LogAskFailedUnexpected(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanAsk()
    {
        if (IsBusy)
        {
            return false;
        }
        if (string.IsNullOrWhiteSpace(Question))
        {
            return false;
        }
        return Question.Trim().Length <= MaxQuestionLength;
    }

    private static string MapErrorMessage(HttpStatusCode? statusCode) => statusCode switch
    {
        HttpStatusCode.Unauthorized => "Session expired — please sign in again.",
        HttpStatusCode.Forbidden => "Your account is not allowed to use AI Ask.",
        HttpStatusCode.BadRequest => "The question is empty or too long.",
        HttpStatusCode.UnprocessableEntity => "The AI response could not be verified — please try a different question.",
        HttpStatusCode.TooManyRequests => "You've hit the AI rate limit — try again in a moment.",
        _ => "The AI service is unavailable — see logs.",
    };
}
