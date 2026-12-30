namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>
/// Describes one connection an integration needs. The type of the property is the client that a step resolves, and a property
/// that can be null is a connection the integration can do without.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ConnectionAttribute : Attribute
{
    /// <summary>The slot that steps and bindings use. Defaults to the property name. Changing it orphans existing bindings.</summary>
    public string? Name { get; init; }

    /// <summary>What the operator sees. Defaults to the name.</summary>
    public string? Label { get; init; }

    public string? Help { get; init; }

    /// <summary>What sort of system it is, from <see cref="ConnectionCapabilityKinds"/>. Shown to operators.</summary>
    public string? Kind { get; init; }

    public ConnectionVerificationExpectation Verification { get; init; } = ConnectionVerificationExpectation.Required;
}

/// <summary>Well-known values for <see cref="ConnectionAttribute.Kind"/> (not a complete list of connectors).</summary>
public static class ConnectionCapabilityKinds
{
    public const string HttpApi = "http-api";

    public const string RelationalDb = "relational-db";

    public const string Sftp = "sftp";
}
