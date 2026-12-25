namespace RajFinancial.Api.Tests.Services.Storage;

/// <summary>
/// Non-scalar shapes of a configured selector. The configuration binder never hands these to the
/// selector's converter, so each must be detected and rejected separately.
/// </summary>
public enum SelectorShape
{
    /// <summary>The key is present with an explicit null value.</summary>
    ExplicitNull,

    /// <summary>The key has child keys and no value of its own.</summary>
    ChildKeysOnly,

    /// <summary>The key has a value and child keys.</summary>
    ValueWithChildKeys,
}
