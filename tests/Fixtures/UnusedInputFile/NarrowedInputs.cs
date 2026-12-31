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

/// <summary>Faulty by itself. Its input file only changes a label.</summary>
[InputSpec("Test.UnusedInputFile.faulty")]
public sealed class FaultyInputs
{
    public IReadOnlyList<FaultyLine> Lines { get; init; } = [new FaultyLine { Copies = 9 }];
}

public sealed class FaultyLine
{
    [InputRange(1, 5)]
    public int Copies { get; init; }
}
