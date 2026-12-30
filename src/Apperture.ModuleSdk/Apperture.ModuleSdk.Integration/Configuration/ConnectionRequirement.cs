namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>One connection as a class of connections describes it. See <see cref="ConnectionAttribute"/>.</summary>
public sealed record ConnectionRequirement
{
    public required string Name { get; init; }

    public required string Label { get; init; }

    public string Help { get; init; } = "";

    /// <summary>False when the integration can do without it.</summary>
    public required bool Required { get; init; }

    /// <summary>Full name of the client type that a binding must supply.</summary>
    public required string ContractType { get; init; }

    public string? Kind { get; init; }

    public ConnectionVerificationExpectation Verification { get; init; }
}
