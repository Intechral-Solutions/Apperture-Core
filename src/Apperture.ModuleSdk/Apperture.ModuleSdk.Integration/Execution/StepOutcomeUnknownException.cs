namespace Apperture.Core.Application.Execution;

/// <summary>
/// Thrown by a step that cannot tell whether its work was done, for example when a call to another system got no answer. The run is held
/// until an operator checks and decides, also when the step is safe to repeat. A step that knows that its work failed throws another exception.
/// </summary>
/// <param name="message">What the operator should check. It is shown as it is, so it must not contain secrets.</param>
public sealed class StepOutcomeUnknownException(string message, Exception? inner = null) : Exception(message, inner);
