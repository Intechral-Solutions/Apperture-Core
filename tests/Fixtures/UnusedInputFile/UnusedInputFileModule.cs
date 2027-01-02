using Apperture.ModuleSdk;
using Apperture.ModuleSdk.Abstractions;
using Apperture.RuntimePlane.Abstractions;

namespace Apperture.TestFixtures.UnusedInputFile;

/// <summary>A module of its own assembly, because the input files of an assembly are found by looking at all of it.</summary>
public sealed class UnusedInputFileModule : ModuleBase
{
    public override ModuleManifest GetManifest() => new("Test.UnusedInputFile", "Unused input file", "1.0.0", "Test module");

    public override async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield break;
    }
}
