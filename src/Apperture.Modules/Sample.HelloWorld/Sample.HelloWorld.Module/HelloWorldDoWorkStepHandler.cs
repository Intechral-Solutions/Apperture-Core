using System.Data;
using Apperture.Core.Application.Execution;
using Apperture.Shared.Kernel.Inputs;

namespace Sample.HelloWorld;

/// <summary>
/// Minimal module-owned DoWork handler: resolves the "Db" slot and opens/closes the connection.
/// Proves slot-bound resolution without relying on WorkerHost demo handlers.
/// </summary>
public sealed class HelloWorldDoWorkStepHandler : IStepHandler
{
    public async ValueTask<object?> ExecuteAsync(
        IStepExecutionContext context,
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken = default)
    {
        var inputs = parameters.ReadInputs<DoWorkStepInputs>();
        var conn = await context.ResolveSlotAsync<IDbConnection>("Db", cancellationToken);
        if (conn is null)
            return null;

        using (conn)
        {
            conn.Open();
            try
            {
                if (string.Equals(inputs.SuccessMode, "withheld", StringComparison.OrdinalIgnoreCase))
                    return OperatorExecutionResult.SuccessWithheld();

                return OperatorExecutionResult.SuccessInline(new
                {
                    message = string.IsNullOrWhiteSpace(inputs.Name)
                        ? "HelloWorld operation completed."
                        : $"Hello, {inputs.Name}!",
                    step = "DoWork"
                });
            }
            finally
            {
                conn.Close();
            }
        }
    }
}

