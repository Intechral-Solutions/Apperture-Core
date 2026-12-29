using Microsoft.Data.SqlClient;

namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>
/// The connection broke, or no answer came in time. Whether the server did the work is unknown, which is different from a refusal. It is a
/// <see cref="TimeoutException"/> because the retry strategy tries those again, after asking whether the earlier attempt was saved.
/// </summary>
internal sealed class SqlContactLostException(Exception inner) : TimeoutException("The database did not answer.", inner);

/// <summary>Tells a database that could not be reached from one that said no.</summary>
internal static class SqlContact
{
    /// <summary>Severity from which SQL Server closes the connection.</summary>
    private const byte ConnectionClosedClass = 20;

    public static async Task<T> TalkAsync<T>(Func<Task<T>> work)
    {
        try
        {
            return await work().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not SqlContactLostException && IsLost(ex))
        {
            throw new SqlContactLostException(ex);
        }
    }

    /// <summary>Whatever goes wrong with a commit, it may still have happened.</summary>
    public static async Task CommitAsync(Func<CancellationToken, Task> commit, CancellationToken cancellationToken)
    {
        try
        {
            await commit(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SqlContactLostException(ex);
        }
    }

    /// <summary>The client's own numbers (time-out, transport, broken stream) are zero or less. The server's refusals are above zero.</summary>
    internal static bool IsLost(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
        {
            if (ex is SqlException sql && IsLost(sql.Number, sql.Class))
                return true;
        }

        return false;
    }

    internal static bool IsLost(int number, byte severity) => number <= 0 || severity >= ConnectionClosedClass;
}
