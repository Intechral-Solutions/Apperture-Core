using System.Data;
using Apperture.Persistence.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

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

    /// <summary>
    /// Asks whether an earlier attempt was saved. While that has no answer, whatever the error is, the attempt is neither a success nor a
    /// refusal. A database that is starting refuses the login, for example.
    /// </summary>
    public static async Task<T> CheckAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (SqlContactLostException or OperationCanceledException))
        {
            throw new SqlContactLostException(ex);
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> in a transaction that it commits itself, through the function it is given. Whatever happens, the context is
    /// left without a transaction, so the next attempt can begin its own.
    /// </summary>
    public static async Task<T> InTransactionAsync<T>(
        AppertureDbContext db, Func<Func<Task>, Task<T>> work, CancellationToken cancellationToken)
    {
        var transaction = await BeginAsync(db, cancellationToken).ConfigureAwait(false);
        db.SavingChanges += RefuseWithoutTransaction;
        try
        {
            return await work(CommitAsync).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (SqlContactLostException or OperationCanceledException) && (IsLost(ex) || TransactionIsGone()))
        {
            throw new SqlContactLostException(ex);
        }
        finally
        {
            db.SavingChanges -= RefuseWithoutTransaction;
            await EndAsync().ConfigureAwait(false);
        }

        // Whatever goes wrong with a commit, it may still have happened.
        async Task CommitAsync()
        {
            try
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new SqlContactLostException(ex);
            }
        }

        // When the connection breaks between two statements, EF opens another one for the next statement and drops the transaction. Any error
        // after that, even one from the server, is about the lost transaction and not about the data.
        bool TransactionIsGone() =>
            db.Database.CurrentTransaction != transaction || db.Database.GetDbConnection().State != ConnectionState.Open;

        // Without the transaction, a change would be saved with nothing keeping other claims out.
        void RefuseWithoutTransaction(object? sender, SavingChangesEventArgs e)
        {
            if (TransactionIsGone())
                throw new SqlContactLostException(new InvalidOperationException("The connection was replaced during a transaction."));
        }

        // Ending a transaction on a broken connection can throw. That must neither hide the first error nor leave the transaction behind.
        async Task EndAsync()
        {
            try
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                if (db.Database.CurrentTransaction is not null)
                    await db.Database.UseTransactionAsync(null, CancellationToken.None).ConfigureAwait(false);
                await db.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Nothing about the change has been sent yet, so no failure here is about it. A database that is starting or recovering refuses the login,
    /// for example.
    /// </summary>
    private static async Task<IDbContextTransaction> BeginAsync(AppertureDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            return await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new SqlContactLostException(ex);
        }
    }

    /// <summary>The client's own numbers (time-out, transport, broken stream) are zero or less. The server's refusals are above zero.</summary>
    private static bool IsLost(Exception ex) => FindSqlException(ex) is { } sql && IsLost(sql.Number, sql.Class);

    internal static bool IsLost(int number, byte severity) => number <= 0 || severity >= ConnectionClosedClass;

    private static SqlException? FindSqlException(Exception? ex)
    {
        while (ex is not (null or SqlException))
            ex = ex.InnerException;
        return (SqlException?)ex;
    }
}
