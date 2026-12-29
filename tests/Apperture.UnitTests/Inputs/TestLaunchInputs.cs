using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Services;
using Apperture.ModuleSdk.Abstractions;

namespace Apperture.UnitTests.Inputs;

/// <summary>The real launch check over the given modules. Without modules nothing declares inputs, so every value passes.</summary>
internal static class TestLaunchInputs
{
    public static ILaunchInputCheckService For(params IModule[] modules) =>
        new LaunchInputCheckService(new ProcedureRegistryService(modules), new OperationRegistryService(modules));
}
