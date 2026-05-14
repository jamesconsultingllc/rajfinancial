namespace RajFinancial.Api.Services.Ai.Safety;

/// <summary>
/// Classifies an AI tool by intent. Drives host-level safety enforcement —
/// see <c>SafetyAIFunction</c> + <c>AiToolRegistry</c> validation gates.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Unknown"/> is the explicit non-default zero value. A descriptor
/// left with default-constructed metadata fails registry validation at
/// startup with a remediation message, NEVER at runtime. This keeps
/// "forgotten metadata" from silently degrading to a permissive default.
/// </para>
/// </remarks>
internal enum AiToolKind
{
    /// <summary>
    /// Default value. Reserved as a sentinel — registry rejects any descriptor
    /// whose Kind is <see cref="Unknown"/>.
    /// </summary>
    Unknown = 0,

    /// <summary>Idempotent read-only tool. Cannot mutate domain state.</summary>
    Read = 1,

    /// <summary>
    /// Write-intent tool that returns a structured preview + confirmation token
    /// instead of executing. Must declare a partner <see cref="Confirm"/> tool via
    /// <c>AiToolDescriptor.ConfirmToolName</c>.
    /// </summary>
    WritePreview = 2,

    /// <summary>
    /// Confirmation tool that consumes a token previously produced by a
    /// matching <see cref="WritePreview"/> tool and performs the actual write.
    /// </summary>
    Confirm = 3,

    /// <summary>
    /// Host-only diagnostic tool (ping/echo/health). Allowed to use
    /// <c>EntityScopeRequirement.None</c>; cannot mutate domain state.
    /// </summary>
    Diagnostic = 4,
}
