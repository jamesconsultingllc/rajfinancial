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
}
