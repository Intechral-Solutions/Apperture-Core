namespace Apperture.Persistence.SqlServer;

/// <summary>The claim on a start request: which worker holds it, since when, until when, and which claim of the row it is.</summary>
public interface IClaimableStartRequest
{
    string RunId { get; }
    string Status { get; set; }
    DateTimeOffset? ClaimedAt { get; set; }
    string? ClaimedBy { get; set; }

    /// <summary>
    /// Goes up by one with every claim, also when the same worker claims the row again. A save for a run is accepted only while the
    /// number is still the one that worker was given, so a worker that lost its claim cannot write over its successor.
    /// </summary>
    long ClaimGeneration { get; set; }

    /// <summary>
    /// When another worker may take a running request. The database clock sets and compares it. Null while nobody holds the row, and on a
    /// running row left by a release that did not have this column, which any worker may take.
    /// </summary>
    DateTimeOffset? ClaimExpiresAt { get; set; }

    string? LastError { get; set; }
}

public static class ClaimableStartRequestExtensions
{
    /// <summary>Gives the claim up. The generation stays: it only ever goes up.</summary>
    public static void ReleaseClaim(this IClaimableStartRequest request)
    {
        request.ClaimedAt = null;
        request.ClaimedBy = null;
        request.ClaimExpiresAt = null;
    }
}
