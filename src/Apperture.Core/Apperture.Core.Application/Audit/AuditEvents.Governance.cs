using Apperture.Core.Application.AdministratorViability;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Identity;

namespace Apperture.Core.Application.Audit;

// AUD-1.2: the typed producers of the role, permission, assignment, user, identity-link and credential actions. Each takes
// exactly what its action may record and nothing else: no password, hash, token, search text or free text.
public static partial class AuditEvents
{
    /// <summary>A role was created, with the permissions it was created with.</summary>
    public static AuditEvent RoleCreated(
        RoleId role,
        string name,
        IReadOnlyList<Apperture.Shared.Kernel.PermissionDescriptor> granted,
        string? maxSensitivity = null) =>
        Event(
            AuditActionNames.RoleCreated,
            Target(AuditTargetTypes.Role, role.Value),
            AuditOutcomeCodes.Succeeded,
            ("roleId", role.Value),
            ("name", name),
            ("permissionCount", granted.Count),
            ("permissionsAdded", granted.Count == 0 ? null : Identities(granted.OrderBy(PermissionSetChange.Identity, StringComparer.Ordinal))),
            ("maxSensitivity", maxSensitivity));

    /// <summary>A role's name or description changed.</summary>
    public static AuditEvent RoleMetadataUpdated(RoleId role, string previousName, string newName, bool descriptionChanged) =>
        Event(
            AuditActionNames.RoleMetadataUpdated,
            Target(AuditTargetTypes.Role, role.Value),
            AuditOutcomeCodes.Succeeded,
            ("roleId", role.Value),
            ("previousName", previousName),
            ("newName", newName),
            ("descriptionChanged", descriptionChanged));

    /// <summary>A role was deleted. The name is a snapshot: the role no longer exists.</summary>
    public static AuditEvent RoleDeleted(RoleId role, string name) =>
        Event(
            AuditActionNames.RoleDeleted,
            Target(AuditTargetTypes.Role, role.Value),
            AuditOutcomeCodes.Succeeded,
            ("roleId", role.Value),
            ("name", name));

    /// <summary>
    /// A role's permission set was replaced. The additions and removals are the ones that committed (D9); recording them is
    /// attribution, not a statement that the change was appropriate.
    /// </summary>
    public static AuditEvent PermissionAssignmentUpdated(
        RoleId role,
        PermissionSetChange change,
        int permissionCount,
        string? maxSensitivity = null) =>
        Event(
            AuditActionNames.PermissionAssignmentUpdated,
            Target(AuditTargetTypes.Role, role.Value),
            AuditOutcomeCodes.Succeeded,
            ("roleId", role.Value),
            ("permissionCount", permissionCount),
            ("permissionsAdded", change.Added.Count == 0 ? null : Identities(change.Added)),
            ("permissionsRemoved", change.Removed.Count == 0 ? null : Identities(change.Removed)),
            ("maxSensitivity", maxSensitivity));

    /// <summary>The most missing permission identities a refusal records; the count is always recorded in full.</summary>
    public const int MaxMissingPermissionsRecorded = 20;

    /// <summary>
    /// A change to a role was refused. <paramref name="reason"/> is <c>system_role</c>, <c>assignments_remain</c> or
    /// <c>grant_exceeds_authority</c>; the last carries the permissions the actor does not hold (at most
    /// <see cref="MaxMissingPermissionsRecorded"/> identities, and the full count).
    /// </summary>
    public static AuditEvent RoleMutationRejected(
        RoleId role,
        string reason,
        int? assignmentCount = null,
        IReadOnlyList<Apperture.Shared.Kernel.PermissionDescriptor>? missing = null) =>
        Event(
            AuditActionNames.RoleMutationRejected,
            Target(AuditTargetTypes.Role, role.Value),
            AuditOutcomeCodes.Rejected,
            ("roleId", role.Value),
            ("reason", reason),
            ("assignmentCount", assignmentCount),
            ("missingCount", missing is { Count: > 0 } ? missing.Count : null),
            ("missingPermissions", MissingIdentities(missing)));

    /// <summary>
    /// Assigning or removing a role was refused because of the actor's own authority. <paramref name="reason"/> is
    /// <c>exceeds_authority</c>, <c>removal_exceeds_authority</c>, <c>platform_administrator_restricted</c> or, for a role whose
    /// stored permissions cannot be read, <c>role_permissions_unreadable</c>.
    /// </summary>
    public static AuditEvent RoleAssignmentRejected(
        UserId user,
        RoleId role,
        string reason,
        IReadOnlyList<Apperture.Shared.Kernel.PermissionDescriptor>? missing = null) =>
        Event(
            AuditActionNames.RoleAssignmentRejected,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Rejected,
            ("userId", user.Value),
            ("roleId", role.Value),
            ("reason", reason),
            ("missingCount", missing is { Count: > 0 } ? missing.Count : null),
            ("missingPermissions", MissingIdentities(missing)));

    /// <summary>
    /// A request was refused because the caller does not have a permission it needs, or has not stepped up for it. Written only
    /// by the enforcer, once for each refused request, and only for Elevated and Critical permissions.
    /// </summary>
    /// <param name="permission">The catalog's identity of the permission.</param>
    /// <param name="sensitivity">Its declared sensitivity, or null when the catalog does not define it.</param>
    /// <param name="reason">Why the check did not pass.</param>
    public static AuditEvent AuthorizationDenied(
        Apperture.Shared.Kernel.PermissionDescriptor permission,
        Apperture.Core.Domain.Governance.PermissionSensitivity? sensitivity,
        Apperture.Core.Domain.Governance.AuthorizationReason reason)
    {
        // A refusal must stay a refusal whatever the permission is called, so an identity over the bound is cut, not rejected.
        var identity = PermissionSetChange.Identity(permission);
        return Event(
            AuditActionNames.AuthorizationDenied,
            null,
            AuditOutcomeCodes.Denied,
            ("permission", identity.Length <= AuditDetailSchema.MaxIdLength ? identity : identity[..AuditDetailSchema.MaxIdLength]),
            ("sensitivity", sensitivity is { } declared ? AuditSensitivities.Of(declared) : null),
            ("reason", DenialReasonOf(reason)));
    }

    private static string DenialReasonOf(Apperture.Core.Domain.Governance.AuthorizationReason reason) => reason switch
    {
        Apperture.Core.Domain.Governance.AuthorizationReason.NotAuthenticated => "not_authenticated",
        Apperture.Core.Domain.Governance.AuthorizationReason.UnresolvedPrincipal => "unresolved_principal",
        Apperture.Core.Domain.Governance.AuthorizationReason.UnsupportedActorKind => "unsupported_actor_kind",
        Apperture.Core.Domain.Governance.AuthorizationReason.NotGranted => "not_granted",
        Apperture.Core.Domain.Governance.AuthorizationReason.StepUpRequired => "step_up_required",
        Apperture.Core.Domain.Governance.AuthorizationReason.StepUpNotConfigured => "step_up_not_configured",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "A denial needs a reason that denies."),
    };

    private static IReadOnlyList<string>? MissingIdentities(IReadOnlyList<Apperture.Shared.Kernel.PermissionDescriptor>? missing) =>
        missing is not { Count: > 0 }
            ? null
            : Identities(missing.OrderBy(PermissionSetChange.Identity, StringComparer.Ordinal).Take(MaxMissingPermissionsRecorded));

    /// <summary>
    /// A local user was created. <paramref name="localSignInReady"/> is true when a password was set at creation, so the
    /// user can sign in at once (otherwise a setup invitation completes it). The password itself is never recorded.
    /// </summary>
    public static AuditEvent UserCreated(UserId user, string username, string displayName, bool localSignInReady, bool setupInvitationRequested) =>
        Event(
            AuditActionNames.UserCreated,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value),
            ("username", username),
            ("displayName", displayName),
            ("localSignInReady", localSignInReady),
            ("setupInvitationRequested", setupInvitationRequested));

    /// <summary>A role was assigned to a user.</summary>
    public static AuditEvent RoleAssigned(UserId user, RoleId role, string? maxSensitivity = null) =>
        Event(
            AuditActionNames.RoleAssigned,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value),
            ("roleId", role.Value),
            ("maxSensitivity", maxSensitivity));

    /// <summary>The most roles, and the most role-and-permission changes, the grants-migration summary names; the counts are exact.</summary>
    public const int MaxMigrationItemsRecorded = 100;

    /// <summary>
    /// The startup step that preserved the access the removed <c>role.manage</c> implication gave (as explicit grants), granted
    /// the replacement permissions to their holders and removed the obsolete read on Role changed custom roles. One summary per
    /// run that changed anything. Records role ids and permission identities only. <paramref name="changes"/> are
    /// <c>roleId|+identity</c> and <c>roleId|-identity</c> entries.
    /// </summary>
    public static AuditEvent AuthorizationGrantsMigrated(
        int rolesChanged,
        int grantsAdded,
        int grantsRemoved,
        IReadOnlyList<string> changedRoleIds,
        IReadOnlyList<string> changes,
        IReadOnlyList<string> unreadableRoleIds,
        IReadOnlyList<string> broadGrantRoleIds) =>
        Event(
            AuditActionNames.AuthorizationGrantsMigrated,
            target: null,
            AuditOutcomeCodes.Succeeded,
            ("rolesChanged", rolesChanged),
            ("grantsAdded", grantsAdded),
            ("grantsRemoved", grantsRemoved),
            ("unreadableRoleCount", unreadableRoleIds.Count),
            ("broadGrantRoleCount", broadGrantRoleIds.Count),
            ("changedRoles", Bounded(changedRoleIds)),
            ("changes", Bounded(changes)),
            ("unreadableRoles", Bounded(unreadableRoleIds)),
            ("broadGrantRoles", Bounded(broadGrantRoleIds)));

    /// <summary>
    /// The startup repair changed the stored permissions of the Platform Administrator role: it added the catalog's administrator
    /// defaults the role lacked and removed the approved obsolete grants. One summary per repair that changed anything. The
    /// counts are exact; the identities (<c>action@resourceType:scopeKey</c>) are bounded to <see cref="MaxMigrationItemsRecorded"/>.
    /// </summary>
    public static AuditEvent AdministratorRoleRepaired(
        RoleId role,
        PermissionSetChange change,
        int permissionCount) =>
        Event(
            AuditActionNames.AdministratorRoleRepaired,
            Target(AuditTargetTypes.Role, role.Value),
            AuditOutcomeCodes.Succeeded,
            ("roleId", role.Value),
            ("permissionCount", permissionCount),
            ("grantsAdded", change.Added.Count),
            ("grantsRemoved", change.Removed.Count),
            ("permissionsAdded", Bounded(Identities(change.Added.OrderBy(PermissionSetChange.Identity, StringComparer.Ordinal)))),
            ("permissionsRemoved", Bounded(Identities(change.Removed.OrderBy(PermissionSetChange.Identity, StringComparer.Ordinal)))));

    private static IReadOnlyList<string>? Bounded(IReadOnlyList<string> items) =>
        items.Count == 0 ? null : items.Take(MaxMigrationItemsRecorded).ToList();

    /// <summary>A role was removed from a user.</summary>
    public static AuditEvent RoleRemoved(UserId user, RoleId role) =>
        Event(
            AuditActionNames.RoleRemoved,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value),
            ("roleId", role.Value));

    /// <summary>A Microsoft identity was associated with a user by an administrator and is pending proof.</summary>
    public static AuditEvent EntraLinkPending(UserId user, string linkId, string tenantId, string objectId) =>
        Event(
            AuditActionNames.EntraLinkPending,
            Target(AuditTargetTypes.IdentityLink, linkId),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value),
            ("linkId", linkId),
            ("tenantId", tenantId),
            ("objectId", objectId));

    /// <summary>An identity link other than a pending Microsoft association was added to a user.</summary>
    public static AuditEvent IdentityLinkAdded(UserId user, string linkId, IdentitySource source, string externalId) =>
        Event(
            AuditActionNames.IdentityLinkAdded,
            Target(AuditTargetTypes.IdentityLink, linkId),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value),
            ("linkId", linkId),
            ("source", SourceName(source)),
            ("username", source == IdentitySource.Local ? externalId : null),
            ("objectId", source == IdentitySource.Local ? null : externalId));

    /// <summary>An identity link was removed from a user. The link no longer exists; its id and key are the snapshot.</summary>
    public static AuditEvent IdentityLinkRemoved(UserId user, string linkId, IdentitySource source, string externalId, string? tenantId) =>
        Event(
            AuditActionNames.IdentityLinkRemoved,
            Target(AuditTargetTypes.IdentityLink, linkId),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value),
            ("linkId", linkId),
            ("source", SourceName(source)),
            ("username", source == IdentitySource.Local ? externalId : null),
            ("objectId", source == IdentitySource.Local ? null : externalId),
            ("tenantId", tenantId));

    /// <summary>A user's local password was set. The password, its hash and its salt are never recorded.</summary>
    public static AuditEvent PasswordSet(UserId user) =>
        Event(
            AuditActionNames.PasswordSet,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value));

    /// <summary>A user's local credential was disabled.</summary>
    public static AuditEvent CredentialDisabled(UserId user) =>
        Event(
            AuditActionNames.CredentialDisabled,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value));

    /// <summary>A user's local credential was re-enabled after recent strong authentication.</summary>
    public static AuditEvent LocalCredentialReenabled(UserId user) =>
        Event(
            AuditActionNames.LocalCredentialReenabled,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Succeeded,
            ("userId", user.Value));

    /// <summary>Removing a user's last sign-in method was refused for the last platform administrator.</summary>
    public static AuditEvent BlockedLastAdminLinkRemoved(UserId user, string linkId, IdentitySource source) =>
        Event(
            AuditActionNames.BlockedLastAdminLinkRemoved,
            Target(AuditTargetTypes.IdentityLink, linkId),
            AuditOutcomeCodes.Rejected,
            ("userId", user.Value),
            ("linkId", linkId),
            ("source", SourceName(source)));

    /// <summary>Removing the last platform administrator role assignment was refused.</summary>
    public static AuditEvent BlockedLastPlatformAdminRemoval(UserId user, RoleId role) =>
        Event(
            AuditActionNames.BlockedLastPlatformAdminRemoval,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Rejected,
            ("userId", user.Value),
            ("roleId", role.Value));

    /// <summary>Disabling the only local credential of the last platform administrator was refused.</summary>
    public static AuditEvent BlockedLastAdminCredentialDisabled(UserId user) =>
        Event(
            AuditActionNames.BlockedLastAdminCredentialDisabled,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Rejected,
            ("userId", user.Value));

    /// <summary>A change that needs recent strong authentication was refused because it was not recent enough.</summary>
    public static AuditEvent StrongAuthenticationInsufficient(UserId user, string code) =>
        Event(
            AuditActionNames.StrongAuthenticationInsufficient,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Denied,
            ("userId", user.Value),
            ("code", code));

    /// <summary>
    /// A change to the system-managed Recovery Access account was refused. The actor is the person who attempted it and the
    /// target is the protected user: the earlier rows recorded the protected account as the actor (gate §15.3).
    /// </summary>
    public static AuditEvent UnsafeOperationBlocked(UserId protectedUser, string operation) =>
        Event(
            AuditActionNames.UnsafeOperationBlocked,
            Target(AuditTargetTypes.User, protectedUser.Value),
            AuditOutcomeCodes.Rejected,
            ("userId", protectedUser.Value),
            ("operation", operation));

    /// <summary>
    /// A change that could reduce administrator viability was refused, or could not be judged because the configuration evidence
    /// was missing. The actor is the person who attempted it; the target is the affected account. It names the evidence class the
    /// refusal was made under, always, and never a value of the configuration.
    /// </summary>
    /// <param name="user">The affected account, as the loaded row names it.</param>
    /// <param name="operation">One of the guarded operations of the command line (see the catalog's closed list).</param>
    /// <param name="code">The stable refusal code the operator was given.</param>
    /// <param name="configurationEvidence">The class of configuration evidence the decision used.</param>
    public static AuditEvent AdministratorViabilityBlocked(
        UserId user,
        string operation,
        string code,
        ConfigurationEvidence configurationEvidence) =>
        Event(
            AuditActionNames.AdministratorViabilityBlocked,
            Target(AuditTargetTypes.User, user.Value),
            AuditOutcomeCodes.Rejected,
            ("userId", user.Value),
            ("operation", operation),
            ("code", code),
            (ConfigurationEvidenceNames.AuditDetailName, configurationEvidence.ToAuditValue()));

    private static string SourceName(IdentitySource source) => source.ToString().ToLowerInvariant();
}
