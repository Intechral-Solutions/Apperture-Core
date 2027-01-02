using Xunit;

namespace Apperture.ArchTests;

/// <summary>
/// The form library draws inputs from their description and reports what was entered. It must stay usable outside the console, so
/// it knows neither the Management API nor where a page leads. The console in turn leaves the drawing of described inputs to it.
/// </summary>
public sealed class InputFormLibraryDependencies
{
    private static readonly System.Reflection.Assembly Library = typeof(Apperture.Management.Ui.Forms.InputFormModel).Assembly;

    [Fact]
    public void The_library_knows_only_the_input_descriptions()
    {
        var apperture = Library.GetReferencedAssemblies().Select(a => a.Name!).Where(n => n.StartsWith("Apperture.", StringComparison.Ordinal));

        Assert.Equal(["Apperture.Shared.Kernel"], apperture);
    }

    [Fact]
    public void The_library_neither_navigates_nor_calls_a_server()
    {
        var offenders = Files("Apperture.Management.Ui.Forms")
            .Where(f => new[] { "NavigationManager", "HttpClient", "IManagementClient", "@inject" }.Any(f.Text.Contains))
            .Select(f => f.Path);

        Assert.Empty(offenders);
    }

    /// <summary>A second place that chooses a control by input type would drift away from the library.</summary>
    [Fact]
    public void Only_the_library_chooses_a_control_for_an_input()
    {
        var offenders = Files("Apperture.Management.Ui.Client")
            .Where(f => f.Path.EndsWith(".razor", StringComparison.Ordinal) && f.Text.Contains("InputType.", StringComparison.Ordinal))
            .Select(f => f.Path);

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("Pages/Execution/ExecutionStart.razor")]
    [InlineData("Pages/Integrations/IntegrationDetail.razor")]
    [InlineData("Pages/Integrations/IntegrationConnections.razor")]
    [InlineData("Pages/Connections/ConnectionNew.razor")]
    [InlineData("Pages/Connections/ConnectionDetail.razor")]
    [InlineData("Molecules/ScheduleProcedureFields.razor")]
    public void Every_form_with_described_inputs_uses_the_shared_form(string path) =>
        Assert.Contains("<ModuleInputForm", Files("Apperture.Management.Ui.Client").Single(f => f.Path == path).Text, StringComparison.Ordinal);

    private static IEnumerable<(string Path, string Text)> Files(string project)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Apperture.slnx")))
            directory = directory.Parent;
        var root = Path.Combine(directory!.FullName, "src", "Apperture.ControlPlane", project);
        return Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Select(f => (Path: Path.GetRelativePath(root, f).Replace('\\', '/'), File: f))
            .Where(f => !f.Path.StartsWith("obj/", StringComparison.Ordinal) && !f.Path.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => (f.Path, File.ReadAllText(f.File)));
    }
}
