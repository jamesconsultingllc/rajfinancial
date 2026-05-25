using RajFinancial.Shared.Contracts.Ai;
using RajFinancial.Shared.Contracts.Auth;

namespace RajFinancial.Client.Core.Services.Api;

/// <summary>
/// Headless abstraction over the RAJ Financial API. Implementations live in
/// <c>Client.Core</c> (HTTP/MemoryPack) or in test projects (in-memory fake).
/// </summary>
/// <remarks>
/// The Phase 1a completion surface is intentionally tiny — just the round-trip needed
/// to prove the desktop client can sign in and read the authenticated user's profile.
/// Additional endpoints are added one-per-feature as later vertical slices ship.
/// </remarks>
public interface IApiClient
{
    /// <summary>
    /// Retrieves the authenticated user's profile from <c>GET /api/auth/me</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token for the HTTP request.</param>
    /// <returns>The deserialized <see cref="UserProfileResponse"/> from the server.</returns>
    /// <exception cref="ApiClientException">
    /// Thrown when the server responds with a non-success status code, the body fails to
    /// deserialize, or no Entra account is signed in.
    /// </exception>
    Task<UserProfileResponse> GetMeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Submits a natural-language question to the citation-validated AI pipeline via
    /// <c>POST /api/ai/ask</c>.
    /// </summary>
    /// <param name="request">
    /// The question to ask. Server-side validation enforces 1..2000 chars; an
    /// invalid <see cref="AiAskRequest.Question"/> yields a 400 response surfaced
    /// here as an <see cref="ApiClientException"/> with
    /// <see cref="ApiClientException.StatusCode"/> = <see cref="System.Net.HttpStatusCode.BadRequest"/>.
    /// </param>
    /// <param name="cancellationToken">Cancellation token for the HTTP request.</param>
    /// <returns>The structured answer with citations.</returns>
    /// <exception cref="ApiClientException">
    /// Thrown when the server responds with a non-success status code, the body fails
    /// to deserialize, no Entra account is signed in, or token acquisition fails.
    /// The HTTP status — <see cref="System.Net.HttpStatusCode.Unauthorized"/> (re-auth required),
    /// <see cref="System.Net.HttpStatusCode.Forbidden"/> (role gate),
    /// <see cref="System.Net.HttpStatusCode.TooManyRequests"/> (rate limit),
    /// <see cref="System.Net.HttpStatusCode.UnprocessableEntity"/> (AI safety failure) — is
    /// preserved on <see cref="ApiClientException.StatusCode"/> so the UI can branch on it.
    /// </exception>
    Task<AiAnsweredQuestion> AskAsync(AiAskRequest request, CancellationToken cancellationToken = default);
}
