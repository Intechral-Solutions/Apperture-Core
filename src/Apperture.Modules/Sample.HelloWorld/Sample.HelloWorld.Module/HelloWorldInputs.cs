using Apperture.Shared.Kernel.Inputs;

namespace Sample.HelloWorld;

/// <summary>What the Greet procedure asks for. The form, the server check and the steps all use this class.</summary>
[InputSpec("Sample.HelloWorld.greet")]
public sealed class GreetInputs
{
    [Input(Help = "Shown in the result of the run.")]
    public string Name { get; init; } = "";

    [Input(Label = "Emit demo event", Help = "Writes the demo.completed platform event when the run finishes.")]
    [FromSetting(typeof(HelloWorldSettings), nameof(HelloWorldSettings.EmitNotificationOnComplete))]
    public bool EmitDemoPlatformEvent { get; init; } = true;

    [Input(Help = "Hides the result of the DoWork step, to show how a withheld result looks.")]
    [InputChoices("withheld")]
    public string? SuccessMode { get; init; }

    [Input(Help = "Fails the Validate step, with its details either shown or withheld.")]
    [InputChoices("inline", "withheld")]
    public string? FailureMode { get; init; }

    [Input(Help = "Fails the Validate step with a summary only.")]
    public bool SimulateFailure { get; init; }
}

/// <summary>What the Operation ping procedure asks for.</summary>
[InputSpec("Sample.HelloWorld.opPing")]
public sealed class PingInputs
{
    [Input(Help = "Persisted on the operation start request.")]
    public string Message { get; init; } = "";

    [Input(Help = "Shown in the operation result.")]
    public string? Name { get; init; }

    [Input(Help = "Hides the result, to show how a withheld result looks.")]
    [InputChoices("withheld")]
    public string? SuccessMode { get; init; }
}

/// <summary>What the DoWork operation accepts when it is started directly.</summary>
[InputSpec("Sample.HelloWorld.DoWork")]
public sealed class DoWorkInputs
{
    public string? Message { get; init; }

    [Input(Help = "Shown in the operation result.")]
    public string? Name { get; init; }

    [Input(Help = "Hides the result, to show how a withheld result looks.")]
    [InputChoices("withheld")]
    public string? SuccessMode { get; init; }
}

/// <summary>
/// The part of the inputs that the DoWork step reads. The step runs for Greet, for Operation ping and for the operation on its
/// own, and all three declare these names.
/// </summary>
internal sealed class DoWorkStepInputs
{
    public string? Name { get; init; }

    public string? SuccessMode { get; init; }
}
