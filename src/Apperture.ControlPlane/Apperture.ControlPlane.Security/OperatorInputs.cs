using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ControlPlane.Security;

internal static class OperatorInputs
{
    /// <summary>What a form asks a person for. Null when there is nothing to ask, also when Apperture supplies every input itself.</summary>
    public static InputSpecification? AskedOfOperator(this InputSpecification? inputs) =>
        inputs?.ForOperator() is { Fields.Count: > 0 } asked ? asked : null;
}
