using System.Data;
using Apperture.Core.Application.Execution;
using Apperture.ModuleSdk.Abstractions.Signals;
using Apperture.Shared.Kernel.Inputs;

namespace Sample.HelloWorld;

/// <summary>
/// Minimal worker-side Complete step: emits <c>demo.completed</c> then proves Db slot resolution.
/// The procedure cannot start without a Db binding. If the binding goes while the run is on its way, the event is still sent.
/// </summary>
public sealed class HelloWorldCompleteStepHandler : IStepHandler
{
    public async ValueTask<object?> ExecuteAsync(
        IStepExecutionContext context,
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken = default)
    {
        context.Signals.Logs.LogOperational(
            OperationalLogLevel.Information,
            "helloworld.complete.started",
            "HelloWorld Complete step executing.");

        var inputs = parameters.ReadInputs<GreetInputs>();
        if (inputs.EmitDemoPlatformEvent)
        {
            var settings = await context.ReadSettingsAsync<HelloWorldSettings>(cancellationToken).ConfigureAwait(false);
            var message = string.IsNullOrWhiteSpace(inputs.Name)
                ? $"{settings.GreetingPrefix}. HelloWorld demo platform event completed."
                : $"{settings.GreetingPrefix}, {inputs.Name}. HelloWorld demo completed.";

            var emitResult = await context.Signals.Events.EmitAsync(
                context.Signals.Correlation,
                "demo.completed",
                new Dictionary<string, object?> { ["message"] = message },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!emitResult.Emitted)
            {
                var reason = !string.IsNullOrWhiteSpace(emitResult.SkipReason)
                    ? emitResult.SkipReason
                    : emitResult.SkippedBecauseDisabled
                        ? "PlatformEvents:Enabled=false"
                        : "emit returned Emitted=false";
                throw OperatorExecutionResult.FailSummaryOnly(
                    "HelloWorld demo.completed platform event was not written. "
                    + reason
                    + " Enable PlatformEvents on Worker Host, confirm IModulePlatformEventEmitter is registered (not Null), and re-run.");
            }

            context.Signals.Logs.LogOperational(
                OperationalLogLevel.Information,
                "helloworld.demo.completed",
                "Emitted demo.completed module signal.",
                new Dictionary<string, object?>
                {
                    ["signal"] = "demo.completed",
                    ["eventId"] = emitResult.EventId,
                });
        }

        var conn = await context.ResolveSlotAsync<IDbConnection>("Db", cancellationToken).ConfigureAwait(false);
        if (conn is null)
        {
            throw OperatorExecutionResult.FailSummaryOnly(
                "HelloWorld Complete could not resolve the Db slot. Bind an Active connection to Sample.HelloWorld / Db on this integration.");
        }

        using (conn)
        {
            conn.Open();
            try
            {
                context.Signals.Telemetry.RecordCounter("helloworld.complete", 1);
                return OperatorExecutionResult.SuccessSummaryOnly(new
                {
                    message = string.IsNullOrWhiteSpace(inputs.Name)
                        ? "HelloWorld workflow completed."
                        : $"HelloWorld workflow completed for {inputs.Name}.",
                    step = "Complete"
                });
            }
            finally
            {
                conn.Close();
            }
        }
    }
}
