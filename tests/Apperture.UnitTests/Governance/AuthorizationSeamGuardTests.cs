using System.Reflection;
using System.Text.RegularExpressions;
using Apperture.ControlPlane.Security;
using Apperture.Core.Application;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;
using Apperture.TestSupport;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Governance;

/// <summary>
/// Keeps the authorization seam the only way to a decision, so a step-up flag cannot be left unenforced by how a service is
/// written, and keeps the denial row to its one writer. Each rule reads production source or production types.
/// </summary>
public sealed class AuthorizationSeamGuardTests
{
    private static readonly Lazy<IReadOnlyList<(string File, string Text)>> Source = new(() =>
        SourceTree.Files("src", [".cs"], includeMigrations: false, SourceTree.Floor.CSharpOutsideMigrations)
            .Select(p => (Path.GetFileName(p), File.ReadAllText(p))).ToList());

    private static List<string> FilesMatching(string pattern) =>
        Source.Value.Where(f => Regex.IsMatch(f.Text, pattern, RegexOptions.CultureInvariant)).Select(f => f.File).Distinct().Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Only_the_seam_reaches_the_role_evaluator()
    {
        FilesMatching(@"\bIAuthorizationPolicyEvaluator\b").Should().BeEquivalentTo(
        [
            "IAuthorizationPolicyEvaluator.cs",
            "RbacAuthorizationPolicyEvaluator.cs",
            "StubAuthorizationPolicyEvaluator.cs",
            "DelegatingAuthorizationService.cs",
            "ServiceCollectionExtensions.Governance.cs",
        ], "anything else that asked it would get an answer without step-up");
        FilesMatching(@"(?<!cref="")\bRbacAuthorizationPolicyEvaluator\b").Should().BeSubsetOf(
            ["RbacAuthorizationPolicyEvaluator.cs", "ServiceCollectionExtensions.Governance.cs"]);
    }

    /// <summary>
    /// The held set is asked directly in two places only, both inside an audited unit whose permission the enforcer has already
    /// required at the seam in the same request. A new use would answer without step-up.
    /// </summary>
    [Fact]
    public void The_held_set_is_exercised_directly_only_by_the_locked_role_decisions()
    {
        var uses = Source.Value
            .Select(f => (f.File, Count: Regex.Matches(f.Text, @"\.Allows\(").Count))
            .Where(f => f.Count > 0).ToDictionary(f => f.File, f => f.Count);

        uses.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["ActorAuthority.cs"] = 1,
            ["RbacAuthorizationPolicyEvaluator.cs"] = 1,
            ["UserManagementService.cs"] = 5,
            ["UserProvisioningService.cs"] = 1,
        });
    }

    /// <summary>
    /// P-29: a check is made for the current principal. Production has one maker of a human actor (the session mapper) and one kind
    /// of actor, and every file that asks a question reads the current principal itself, or is a helper whose callers do.
    /// </summary>
    [Fact]
    public void Every_check_is_made_for_the_current_principal()
    {
        FilesMatching(@"new HumanActor\(").Should().Equal("ClaimsPrincipalToActorMapper.cs");
        FilesMatching(@"\b(class|record)\s+\w+[^{;]*:\s*([\w<>, ]+,\s*)?IActor\b").Should().Equal("HumanActor.cs");
        typeof(HumanActor).Assembly.GetTypes().Concat(typeof(IActor).Assembly.GetTypes())
            .Where(t => t is { IsInterface: false } && typeof(IActor).IsAssignableFrom(t))
            .Should().Equal(typeof(HumanActor));

        var askers = Source.Value.Where(f => Regex.IsMatch(f.Text, @"new AuthorizationEvaluationContext\(|[pP]ermissionEvaluator\.EvaluateAllAsync\(|\bIAuthorizationService _\w+;")).ToList();
        askers.Count.Should().BeGreaterThan(30, "the scan must find the production checks");
        askers.Where(f => !f.Text.Contains("GetCurrentActorAsync", StringComparison.Ordinal)).Select(f => f.File).Should().BeEquivalentTo(
        [
            "AuthorizationEvaluationService.cs", // the seam's own adapter
            "ExecutablePermissionEvaluator.cs",  // its callers are the EvaluateAllAsync files checked here
        ]);
    }

    [Fact]
    public void The_enforcer_is_the_only_writer_of_the_denial_row()
    {
        FilesMatching(@"AuditEvents\.AuthorizationDenied\(").Should().Equal("AuthorizationEnforcer.cs");
        FilesMatching(@"AuditActionNames\.AuthorizationDenied\b|(?<!\w)AuthorizationDenied =").Should().BeSubsetOf(
            ["AuditActionNames.cs", "AuditActionCatalogEntries.Schemas.cs", "AuditEvents.Governance.cs"]);
    }

    /// <summary>P-31: the services this change and the previous one touched refuse through the enforcer and hold no yes-or-no service.</summary>
    [Theory]
    [InlineData(typeof(UserManagementService))]
    [InlineData(typeof(UserProvisioningService))]
    [InlineData(typeof(OperationalTeamManagementService))]
    [InlineData(typeof(ConnectionManagementService))]
    public void An_adopted_service_depends_on_the_enforcer_and_has_no_private_copy_of_it(Type service)
    {
        var parameters = service.GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();
        parameters.Should().Contain(typeof(IAuthorizationEnforcer));
        parameters.Should().NotContain([typeof(IAuthorizationService), typeof(IAuthorizationEvaluationService)]);
        service.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name)
            .Should().NotContain(n => Regex.IsMatch(n, "^Require(User|Role|Credential|Permission|Team)(Read|Manage|Assign)Async$"));
    }

    /// <summary>There is no exemption: nothing reads the flag to skip it. The only reader that decides anything is the lookup.</summary>
    [Fact]
    public void The_step_up_flag_is_read_to_enforce_it_or_to_show_it_and_nowhere_else() =>
        FilesMatching(@"\.RequiresStepUp\b").Should().BeEquivalentTo(
        [
            "PermissionDefinitionLookup.cs",
            "DelegatingAuthorizationService.cs",
            "ModulePermissionRegistrar.cs", // copies a module's declaration into the catalog
            "GovernanceController.cs",      // shows it in the role editor
            "InMemoryResourceDescriptorRegistry.cs", // names it when two declarations of one permission conflict
        ]);

    /// <summary>
    /// A flag is declared on a catalog definition, so a permission the platform checks but never defines could never carry one. The
    /// one such permission is <c>workflow.execute</c>, which only modules register, at their own scope: with no module installed
    /// it has no definition, and with one installed the module's definition applies to it.
    /// </summary>
    [Fact]
    public void Every_permission_the_platform_checks_is_in_its_catalog_except_workflow_execute()
    {
        var constants = typeof(ActionConstants).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral).ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);
        var checkedActions = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (file, text) in Source.Value.Where(f => f.File != "PlatformPermissionSeeder.cs" && !f.File.StartsWith("ActionConstants", StringComparison.Ordinal)))
        {
            foreach (Match mention in Regex.Matches(text, @"\bActionConstants\.(\w+)"))
            {
                if (constants.TryGetValue(mention.Groups[1].Value, out var action))
                    checkedActions.Add(action);
            }

            foreach (Match literal in Regex.Matches(text, @"const string \w*ExecuteAction\w* = ""([a-z_.]+)"""))
                checkedActions.Add(literal.Groups[1].Value);
        }

        checkedActions.Count.Should().BeGreaterThan(25, "the scan must find the production checks");
        var defined = TestEnforcer.PlatformCatalog.GetPermissionDefinitions().Select(d => d.Identity.Action).ToHashSet(StringComparer.OrdinalIgnoreCase);
        checkedActions.Where(a => !defined.Contains(a)).Should().Equal("workflow.execute");
    }

    [Fact]
    public async Task A_modules_declaration_decides_step_up_for_workflow_execute_at_every_scope()
    {
        var declared = AuthorizationSeam.Perm("workflow.execute", "WorkflowInstance", "module:A");
        var seam = new AuthorizationSeam(AuthorizationSeam.Flagged(declared)).Holding(AuthorizationSeam.Perm("workflow.execute", "WorkflowInstance"));

        (await seam.Authorization.EvaluateAsync(seam.Current!, AuthorizationSeam.Perm("workflow.execute", "WorkflowInstance"), new ResourceDescriptor("WorkflowInstance", "instance")))
            .Should().BeFalse();
    }

    [Fact]
    public void No_production_platform_permission_is_flagged_in_this_release() =>
        TestEnforcer.PlatformCatalog.GetPermissionDefinitions().Where(d => d.RequiresStepUp).Should().BeEmpty("owner ruling OQ-1");
}
