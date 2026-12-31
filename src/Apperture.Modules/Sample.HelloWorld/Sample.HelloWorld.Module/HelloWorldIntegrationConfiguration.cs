using System.Data;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Shared.Kernel.Inputs;
using Sample.HelloWorld.Contracts;

namespace Sample.HelloWorld;

/// <summary>What is saved for each Hello World integration. The settings page, the server check and the steps all use this class.</summary>
[InputSpec("Sample.HelloWorld.settings")]
public sealed class HelloWorldSettings
{
    [Input(
        Name = HelloWorldDemoSettingKeys.EmitNotificationOnComplete,
        Label = "Emit demo event",
        Help = "Writes the demo.completed platform event when a Greet run finishes, unless the run says otherwise.")]
    public bool EmitNotificationOnComplete { get; init; } = true;

    [Input(
        Name = HelloWorldDemoSettingKeys.GreetingPrefix,
        Label = "Greeting prefix",
        Help = "The first word of the message in the demo.completed event.")]
    public string GreetingPrefix { get; init; } = "Hello";
}

/// <summary>The connections each Hello World integration needs.</summary>
public sealed class HelloWorldConnections
{
    public const string DbSlot = "Db";

    [Connection(
        Name = DbSlot,
        Label = "Database",
        Help = "Any SQL database. The sample only opens and closes it.",
        Kind = ConnectionCapabilityKinds.RelationalDb,
        Verification = ConnectionVerificationExpectation.Advisory)]
    public required IDbConnection Db { get; init; }
}

internal static class HelloWorldIntegrationConfiguration
{
    internal static IntegrationConfiguration Create() => IntegrationConfiguration.Empty
        .WithSettings<HelloWorldSettings>()
        .WithConnections<HelloWorldConnections>()
        .ForProcedure(HelloWorldModule.ProcedureGreet, needs => needs.Connection<HelloWorldConnections>(c => c.Db))
        // DoWork does without the database when none is bound.
        .ForProcedure(HelloWorldModule.ProcedurePing, _ => { });
}
