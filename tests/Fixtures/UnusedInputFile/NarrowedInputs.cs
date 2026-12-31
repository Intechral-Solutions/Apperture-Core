using Apperture.Shared.Kernel.Inputs;

namespace Apperture.TestFixtures.UnusedInputFile;

public enum OnFailure
{
    Skip,
    Stop,
}

/// <summary>Its input file takes a choice away. The module of this assembly does not use the class.</summary>
[InputSpec("Test.UnusedInputFile.narrowed")]
public sealed class NarrowedInputs
{
    public OnFailure? OnFailure { get; init; }
}
