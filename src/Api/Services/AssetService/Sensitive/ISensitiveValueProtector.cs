namespace RajFinancial.Api.Services.AssetService.Sensitive;

/// <summary>
///     The one place where protected asset values are turned into their stored form and back.
///     Encryption at rest belongs here: nothing else reads or writes the stored form.
/// </summary>
public interface ISensitiveValueProtector
{
    /// <summary>Turns the serialized protected values into the form that is stored.</summary>
    string Protect(string values);

    /// <summary>Turns the stored form back into the serialized protected values.</summary>
    string Unprotect(string stored);
}
