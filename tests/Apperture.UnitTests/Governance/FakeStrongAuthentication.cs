using Apperture.Core.Application.Services;

namespace Apperture.UnitTests.Governance;

/// <summary>The strong-authentication gate of a session that has recent assurance, or that lacks it with a given stable code.</summary>
internal sealed class FakeStrongAuthentication : IStrongAuthenticationGate
{
    private FakeStrongAuthentication(string? missing) => Missing = missing;

    /// <summary>The code the session is refused with, or null when it is satisfied. A test may change it between steps.</summary>
    public string? Missing { get; set; }

    /// <summary>How often the session was asked to prove itself.</summary>
    public int Asked { get; private set; }

    public static FakeStrongAuthentication Satisfied() => new(null);

    public static FakeStrongAuthentication Lacking(string code = StrongAuthenticationErrorCodes.Required) => new(code);

    public ValueTask<AuthenticationAssurance> GetCurrentAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(AuthenticationAssurance.None);

    public ValueTask RequireRecentStrongAuthenticationAsync(CancellationToken cancellationToken = default)
    {
        Asked++;
        return Missing is null ? ValueTask.CompletedTask : throw StrongAuthenticationException.For(Missing);
    }
}
