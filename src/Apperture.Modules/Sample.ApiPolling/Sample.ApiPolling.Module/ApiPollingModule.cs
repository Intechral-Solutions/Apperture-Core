using Apperture.Core.Application.Execution;
using Apperture.Core.Domain.Governance;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Core.Domain.Procedures;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Abstractions.Signals;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;
using Sample.ApiPolling.Contracts;

namespace Sample.ApiPolling;

public sealed class ApiPollingModule : IModule, IModuleStepHandlerRegistrar, IIntegrationConfigurationContributor
{
    public static readonly WorkflowDefinitionId DefinitionId = new("Sample.ApiPolling.Poll");
    public const string ModuleIdValue = "Sample.ApiPolling";

    private readonly IApiPollingStateStore _store;
    private readonly ISampleDirectoryApiClient _client;

    public ApiPollingModule(
        IApiPollingStateStore? store = null,
        ISampleDirectoryApiClient? client = null)
    {
        _store = store ?? new InMemoryApiPollingStateStore();
        _client = client ?? new EmbeddedSampleDirectoryApiClient();
    }

    public IApiPollingStateStore StateStore => _store;

    public ISampleDirectoryApiClient ApiClient => _client;

    public ModuleManifest GetManifest() => new(
        ModuleIdValue,
        "API Polling",
        "1.0.0",
        "Sample API polling: Validate → Poll → Compare → ProcessChanges → Complete with process-local incremental state and durable platform operation items.")
    {
        Permissions =
        [
            new ModulePermissionDeclaration(
                "workflow.execute", "WorkflowInstance",
                "Run API Polling workflows",
                "Run the workflows provided by the API Polling module.",
                PermissionSensitivity.Elevated),
        ],
        Signals =
        [
            new ModuleSignalDeclaration(
                "sync.completed",
                "Sync completed",
                "Emitted when a poll Succeeded with no new/updated/deleted records and no failures.",
                "info",
                RequiredDataProperties:
                [
                    "snapshotId", "operationGroupId", "totalRecords", "newCount", "updatedCount",
                    "unchangedCount", "deletedCount", "succeededCount", "failedCount", "skippedCount", "status",
                ]),
            new ModuleSignalDeclaration(
                "sync.completed.with.changes",
                "Sync completed with changes",
                "Emitted when a poll Succeeded with one or more new/updated/deleted records and no failures.",
                "info",
                RequiredDataProperties:
                [
                    "snapshotId", "operationGroupId", "totalRecords", "newCount", "updatedCount",
                    "unchangedCount", "deletedCount", "succeededCount", "failedCount", "skippedCount", "status",
                ]),
            new ModuleSignalDeclaration(
                "sync.completed.with.errors",
                "Sync completed with errors",
                "Emitted when a poll CompletedWithErrors (partial success).",
                "warning",
                RequiredDataProperties:
                [
                    "snapshotId", "operationGroupId", "totalRecords", "newCount", "updatedCount",
                    "unchangedCount", "deletedCount", "succeededCount", "failedCount", "skippedCount", "status",
                ]),
            new ModuleSignalDeclaration(
                "sync.failed",
                "Sync failed",
                "Emitted when a poll Failed (including all-records-failed or strict mode).",
                "error",
                RequiredDataProperties:
                [
                    "snapshotId", "operationGroupId", "totalRecords", "newCount", "updatedCount",
                    "unchangedCount", "deletedCount", "succeededCount", "failedCount", "skippedCount", "status",
                ]),
        ],
        Procedures =
        [
            new ModuleProcedureDeclaration(
                "Sample.ApiPolling.procedures.poll",
                "Poll directory snapshot",
                "Polls an embedded directory snapshot, compares against process-local state, and records durable operation items.",
                Category: "Demo",
                ProcedureLaunchKind.Workflow,
                DefinitionId.Value,
                InputSpecification.For<PollInputs>()),
        ],
    };

    public async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new WorkflowDefinition(
            DefinitionId,
            "Poll",
            ModuleIdValue,
            new[] { "Validate", "Poll", "Compare", "ProcessChanges", "Complete" })
        {
            // Poll reads everything again. With resetState it also forgets once more what earlier runs saw, which changes nothing for this run: it
            // remembers only when it completes. The later steps work on a batch in this worker's memory, which is gone when the worker is.
            StepsSafeToRepeat = ["Validate", "Poll"]
        };

        await Task.CompletedTask.ConfigureAwait(false);
    }

    public void RegisterStepHandlers(IStepHandlerRegistry registry)
    {
        registry.Register(ModuleIdValue, "Validate", new ApiPollingValidateStepHandler());
        registry.Register(ModuleIdValue, "Poll", new ApiPollingPollStepHandler(_store, _client));
        registry.Register(ModuleIdValue, "Compare", new ApiPollingCompareStepHandler(_store));
        registry.Register(ModuleIdValue, "ProcessChanges", new ApiPollingProcessChangesStepHandler(_store));
        registry.Register(ModuleIdValue, "Complete", new ApiPollingCompleteStepHandler(_store));
    }

    public IntegrationConfiguration GetIntegrationConfiguration() => ApiPollingIntegrationConfiguration.Create();
}
