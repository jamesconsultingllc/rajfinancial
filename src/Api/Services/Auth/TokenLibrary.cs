using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace RajFinancial.Api.Services.Auth;

/// <summary>
///     What a read of a token gave: the value, or the type of a failure that the token library has no
///     answer of its own for.
/// </summary>
internal readonly record struct TokenRead<T>(T? Value, string? FailureType)
    where T : class;

/// <summary>One way to call the token library, so that every reader sorts what it throws alike.</summary>
internal static class TokenLibrary
{
    /// <exception cref="SecurityTokenException">The library does not accept the token.</exception>
    /// <exception cref="ArgumentException">The library does not accept the token.</exception>
    public static TokenRead<T> Read<T>(Func<T> read)
        where T : class
    {
        try
        {
            return new TokenRead<T>(read(), null);
        }
        // A header member of the wrong JSON type: the token's fault.
        catch (JsonException)
        {
            throw new SecurityTokenMalformedException("The token could not be read.");
        }
        // The library throws other kinds for some tokens, a NullReferenceException among them, and
        // so does a fault of our own, a disposed key for one. The kind is handed back to be recorded.
        // Cancellation and a lack of memory say nothing about the token, so they pass.
        catch (System.Exception ex) when (ex is not (SecurityTokenException or ArgumentException
            or OutOfMemoryException or OperationCanceledException))
        {
            return new TokenRead<T>(null, ex.GetType().Name);
        }
    }
}
