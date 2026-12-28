using System.Data;
using Apperture.Core.Application.Execution;
using Apperture.Shared.Kernel.Inputs;

namespace Sample.HelloWorld;

/// <summary>
/// Minimal worker-side Validate step: proves the step pipeline is executed and step instances are recorded.
/// </summary>
public sealed class HelloWorldValidateStepHandler : IStepHandler
{
    public async ValueTask<object?> ExecuteAsync(
        IStepExecutionContext context,
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken = default)
    {
        var inputs = parameters.ReadInputs<GreetInputs>();
        if (string.Equals(inputs.FailureMode, "inline", StringComparison.OrdinalIgnoreCase))
            throw OperatorExecutionResult.FailInline("HelloWorld validation failed with inline diagnostics.", new { reason = "validation.inline" });

        if (string.Equals(inputs.FailureMode, "withheld", StringComparison.OrdinalIgnoreCase))
            throw OperatorExecutionResult.FailWithheld("HelloWorld validation failed with withheld diagnostics.");

        if (inputs.SimulateFailure)
            throw OperatorExecutionResult.FailSummaryOnly("HelloWorld validation failed by declared module intent.");

        var conn = await context.ResolveSlotAsync<IDbConnection>("Db", cancellationToken);
        if (conn is null)
            return null;

        using (conn)
        {
            conn.Open();
            try
            {
                return null;
            }
            finally
            {
                conn.Close();
            }
        }
    }
}

