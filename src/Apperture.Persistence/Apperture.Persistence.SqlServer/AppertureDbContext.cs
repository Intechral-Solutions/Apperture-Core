using Microsoft.EntityFrameworkCore;

namespace Apperture.Persistence.SqlServer;

/// <summary>
/// Shared EF Core DbContext for platform data: workflow instances, audit, telemetry, and future control-plane schema.
/// Used by Control Plane and Windows runtime; schema vocabulary for persisted lifecycle strings lives in Core.Domain.Workflow (not RuntimePlane assemblies).
/// </summary>
public class AppertureDbContext : DbContext
{
    /// <summary>
    /// Declared on <c>Users.Username</c> and <c>UsernameLedger.Username</c> so username uniqueness stays
    /// case-insensitive even on a server or Azure SQL database created with a case-sensitive default.
    /// Comparing these columns with a column of another collation needs an explicit <c>COLLATE</c>.
    /// </summary>
    public const string UsernameCollation = "Latin1_General_100_CI_AS";

    public AppertureDbContext(DbContextOptions<AppertureDbContext> options) : base(options) { }

    public DbSet<WorkflowInstanceEntity> WorkflowInstances => Set<WorkflowInstanceEntity>();
    public DbSet<WorkflowStepInstanceEntity> WorkflowStepInstances => Set<WorkflowStepInstanceEntity>();
    public DbSet<OperationRunEntity> OperationRuns => Set<OperationRunEntity>();
    public DbSet<WorkflowStartRequestEntity> WorkflowStartRequests => Set<WorkflowStartRequestEntity>();
    public DbSet<OperationStartRequestEntity> OperationStartRequests => Set<OperationStartRequestEntity>();
    public DbSet<WorkflowCancelRequestEntity> WorkflowCancelRequests => Set<WorkflowCancelRequestEntity>();
    public DbSet<OperationCancelRequestEntity> OperationCancelRequests => Set<OperationCancelRequestEntity>();
    public DbSet<WorkflowExternalControlRequestEntity> WorkflowExternalControlRequests => Set<WorkflowExternalControlRequestEntity>();
    public DbSet<RuntimeControlRequestEntity> RuntimeControlRequests => Set<RuntimeControlRequestEntity>();
    public DbSet<WorkflowLifecycleEventEntity> WorkflowLifecycleEvents => Set<WorkflowLifecycleEventEntity>();
    public DbSet<OperationLifecycleEventEntity> OperationLifecycleEvents => Set<OperationLifecycleEventEntity>();
    public DbSet<OperationInstanceEntity> OperationInstances => Set<OperationInstanceEntity>();
    public DbSet<OperationStepInstanceEntity> OperationStepInstances => Set<OperationStepInstanceEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();
    public DbSet<TelemetryEventEntity> TelemetryEvents => Set<TelemetryEventEntity>();
    public DbSet<PlatformEventEntity> PlatformEvents => Set<PlatformEventEntity>();
    public DbSet<NotificationDefinitionEntity> NotificationDefinitions => Set<NotificationDefinitionEntity>();
    public DbSet<NotificationSubscriptionEntity> NotificationSubscriptions => Set<NotificationSubscriptionEntity>();
    public DbSet<NotificationSubscriptionUserOverrideEntity> NotificationSubscriptionUserOverrides =>
        Set<NotificationSubscriptionUserOverrideEntity>();
    public DbSet<NotificationInstanceEntity> NotificationInstances => Set<NotificationInstanceEntity>();
    public DbSet<NotificationDeliveryOutboxEntity> NotificationDeliveryOutbox => Set<NotificationDeliveryOutboxEntity>();
    public DbSet<NotificationUserInboxItemEntity> NotificationUserInboxItems => Set<NotificationUserInboxItemEntity>();
    public DbSet<NotificationUserPreferenceEntity> NotificationUserPreferences => Set<NotificationUserPreferenceEntity>();
    public DbSet<SecretDescriptorEntity> SecretDescriptors => Set<SecretDescriptorEntity>();
    public DbSet<SecretVersionEntity> SecretVersions => Set<SecretVersionEntity>();
    public DbSet<SecretAuditEntity> SecretAudits => Set<SecretAuditEntity>();
    public DbSet<EnrollmentTokenEntity> EnrollmentTokens => Set<EnrollmentTokenEntity>();
    public DbSet<RuntimeIdentityEntity> RuntimeIdentities => Set<RuntimeIdentityEntity>();
    public DbSet<ResourceContextEntity> ResourceContexts => Set<ResourceContextEntity>();
    public DbSet<ConnectionEntity> Connections => Set<ConnectionEntity>();
    public DbSet<IntegrationEntity> Integrations => Set<IntegrationEntity>();
    public DbSet<BindingEntity> Bindings => Set<BindingEntity>();
    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<IdentityLinkEntity> IdentityLinks => Set<IdentityLinkEntity>();
    public DbSet<UsernameLedgerEntity> UsernameLedger => Set<UsernameLedgerEntity>();
    public DbSet<RoleEntity> Roles => Set<RoleEntity>();
    public DbSet<UserRoleEntity> UserRoles => Set<UserRoleEntity>();
    public DbSet<LocalCredentialEntity> LocalCredentials => Set<LocalCredentialEntity>();
    public DbSet<UserTotpCredentialEntity> UserTotpCredentials => Set<UserTotpCredentialEntity>();
    public DbSet<UserMfaRecoveryCodeEntity> UserMfaRecoveryCodes => Set<UserMfaRecoveryCodeEntity>();
    public DbSet<UserTotpReplacementCandidateEntity> UserTotpReplacementCandidates => Set<UserTotpReplacementCandidateEntity>();
    public DbSet<AccountActionTokenEntity> AccountActionTokens => Set<AccountActionTokenEntity>();
    public DbSet<UserPreferenceEntity> UserPreferences => Set<UserPreferenceEntity>();
    public DbSet<UserProfileImageEntity> UserProfileImages => Set<UserProfileImageEntity>();
    public DbSet<ModuleInstallationStateEntity> ModuleInstallationStates => Set<ModuleInstallationStateEntity>();
    public DbSet<ScheduleDefinitionEntity> ScheduleDefinitions => Set<ScheduleDefinitionEntity>();
    public DbSet<ScheduleAssignmentEntity> ScheduleAssignments => Set<ScheduleAssignmentEntity>();
    public DbSet<ScheduleRunEntity> ScheduleRuns => Set<ScheduleRunEntity>();
    public DbSet<ScheduleStateEntity> ScheduleStates => Set<ScheduleStateEntity>();
    public DbSet<SchedulerDispatchHeartbeatEntity> SchedulerDispatchHeartbeats => Set<SchedulerDispatchHeartbeatEntity>();
    public DbSet<InstanceAuthUiPolicyEntity> InstanceAuthUiPolicies => Set<InstanceAuthUiPolicyEntity>();
    public DbSet<EntraInstanceRegistrationEntity> EntraInstanceRegistrations => Set<EntraInstanceRegistrationEntity>();
    public DbSet<EntraRegistrationDiagnosticsEntity> EntraRegistrationDiagnostics => Set<EntraRegistrationDiagnosticsEntity>();
    public DbSet<HostConfigurationAttestationEntity> HostConfigurationAttestations => Set<HostConfigurationAttestationEntity>();
    public DbSet<EntraAccessRequestEntity> EntraAccessRequests => Set<EntraAccessRequestEntity>();
    public DbSet<PlatformSettingValueEntity> PlatformSettingValues => Set<PlatformSettingValueEntity>();
    public DbSet<AttentionIncidentEntity> AttentionIncidents => Set<AttentionIncidentEntity>();
    public DbSet<InstanceAttentionRoutingEntity> InstanceAttentionRoutings => Set<InstanceAttentionRoutingEntity>();
    public DbSet<IntegrationAttentionRoutingEntity> IntegrationAttentionRoutings => Set<IntegrationAttentionRoutingEntity>();
    public DbSet<OperationalTeamEntity> OperationalTeams => Set<OperationalTeamEntity>();
    public DbSet<OperationalTeamMemberEntity> OperationalTeamMembers => Set<OperationalTeamMemberEntity>();
    public DbSet<ManagedContactEntity> ManagedContacts => Set<ManagedContactEntity>();
    public DbSet<ManagedContactIdentityLinkEntity> ManagedContactIdentityLinks => Set<ManagedContactIdentityLinkEntity>();
    public DbSet<ManagedContactGroupEntity> ManagedContactGroups => Set<ManagedContactGroupEntity>();
    public DbSet<OperationGroupEntity> OperationGroups => Set<OperationGroupEntity>();
    public DbSet<OperationItemEntity> OperationItems => Set<OperationItemEntity>();
    public DbSet<OperationItemRetryAttemptEntity> OperationItemRetryAttempts => Set<OperationItemRetryAttemptEntity>();
    public DbSet<OperationItemAttentionAcknowledgementEntity> OperationItemAttentionAcknowledgements =>
        Set<OperationItemAttentionAcknowledgementEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WorkflowInstanceEntity>(e =>
        {
            e.ToTable("WorkflowInstances");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DefinitionId).HasMaxLength(128);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.CorrelationKey).HasMaxLength(256);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ProcedureId).HasMaxLength(128);
            e.Property(x => x.CurrentStepName).HasMaxLength(128);
            // CTX-2: historical snapshot, not current ownership. No FK, no backfill of pre-CTX-2 rows.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.Property<byte[]>("RowVersion").IsRowVersion();
        });

        modelBuilder.Entity<WorkflowStepInstanceEntity>(e =>
        {
            e.ToTable("WorkflowStepInstances");
            e.HasKey(x => new { x.WorkflowInstanceId, x.StepName, x.Attempt });
            e.Property(x => x.WorkflowInstanceId).HasMaxLength(64);
            e.Property(x => x.StepName).HasMaxLength(128);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.Decision).HasMaxLength(16);
            e.Property(x => x.DecidedBy).HasMaxLength(256);
            e.Property(x => x.SavedDataJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.ResultSummary).HasMaxLength(512);
        });

        modelBuilder.Entity<OperationRunEntity>(e =>
        {
            e.ToTable("OperationRuns");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.WorkflowInstanceId).HasMaxLength(64);
            e.Property(x => x.DefinitionId).HasMaxLength(128);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.HoldReason).HasMaxLength(64);
            e.Property(x => x.CorrelationKey).HasMaxLength(256);
            e.Property(x => x.RetryOfRunId).HasMaxLength(64);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ExecutionOrigin).HasMaxLength(32);
            e.Property(x => x.ProcedureId).HasMaxLength(128);
            e.Property(x => x.CapturedOutputJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.CapturedOutputSummary).HasMaxLength(512);
            e.Property(x => x.CapturedOutputStatus).HasMaxLength(32);
            e.Property(x => x.CapturedOutputDisplayPolicy).HasMaxLength(32);
            e.Property(x => x.FailureSummary).HasMaxLength(512);
            e.Property(x => x.FailureDiagnosticsJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.FailureDiagnosticsStatus).HasMaxLength(32);
            e.Property(x => x.FailureDiagnosticsDisplayPolicy).HasMaxLength(32);
            // CTX-2: historical snapshot resolved once at dispatch, not current ownership. No FK,
            // no backfill of pre-CTX-2 rows. Indexed: OperationRuns is the canonical execution
            // record and a strong candidate for context-filtered queries (CTX-3).
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.HasIndex(x => x.RetryOfRunId);
            e.HasIndex(x => x.ResourceContextId).HasDatabaseName("IX_OperationRuns_ResourceContextId");
        });

        modelBuilder.Entity<WorkflowLifecycleEventEntity>(e =>
        {
            e.ToTable("WorkflowLifecycleEvents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.WorkflowInstanceId).HasMaxLength(64);
            e.Property(x => x.WorkflowDefinitionId).HasMaxLength(128);
            e.Property(x => x.EventType).HasMaxLength(64);
            e.Property(x => x.FromStatus).HasMaxLength(32);
            e.Property(x => x.ToStatus).HasMaxLength(32);
            e.Property(x => x.RelatedRunId).HasMaxLength(64);
            e.Property(x => x.StepName).HasMaxLength(128);
            e.Property(x => x.DetailsJson).HasColumnType("nvarchar(max)");
            e.HasIndex(x => new { x.RunId, x.OccurredAt });
            e.HasIndex(x => x.RelatedRunId);
        });

        modelBuilder.Entity<WorkflowStartRequestEntity>(e =>
        {
            e.ToTable("WorkflowStartRequests");
            e.HasKey(x => x.RunId);
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.WorkflowInstanceId).HasMaxLength(64);
            e.Property(x => x.WorkflowDefinitionId).HasMaxLength(128);
            e.Property(x => x.IdempotencyKey).HasMaxLength(128);
            e.Property(x => x.CorrelationId).HasMaxLength(128);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ProcedureId).HasMaxLength(128);
            e.Property(x => x.ParametersJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.InputSourcesJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.RequestedBy).HasMaxLength(256);
            e.Property(x => x.ClaimedBy).HasMaxLength(128);
            e.Property(x => x.LastError).HasMaxLength(2048);
            // CTX-2: historical snapshot, not current ownership. No FK, no backfill.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.Property<byte[]>("RowVersion").IsRowVersion();
            e.HasIndex(x => x.IdempotencyKey)
                .IsUnique()
                .HasFilter("[IdempotencyKey] IS NOT NULL");
        });

        modelBuilder.Entity<OperationInstanceEntity>(e =>
        {
            e.ToTable("OperationInstances");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DefinitionId).HasMaxLength(128);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.CorrelationKey).HasMaxLength(256);
            e.Property(x => x.CurrentStepName).HasMaxLength(128);
            // CTX-2: historical snapshot, not current ownership. No FK, no backfill.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.Property<byte[]>("RowVersion").IsRowVersion();
        });

        modelBuilder.Entity<OperationStepInstanceEntity>(e =>
        {
            e.ToTable("OperationStepInstances");
            e.HasKey(x => new { x.OperationInstanceId, x.StepName, x.Attempt });
            e.Property(x => x.OperationInstanceId).HasMaxLength(64);
            e.Property(x => x.StepName).HasMaxLength(128);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.Decision).HasMaxLength(16);
            e.Property(x => x.DecidedBy).HasMaxLength(256);
        });

        modelBuilder.Entity<OperationLifecycleEventEntity>(e =>
        {
            e.ToTable("OperationLifecycleEvents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.OperationInstanceId).HasMaxLength(64);
            e.Property(x => x.OperationDefinitionId).HasMaxLength(128);
            e.Property(x => x.EventType).HasMaxLength(64);
            e.Property(x => x.FromStatus).HasMaxLength(32);
            e.Property(x => x.ToStatus).HasMaxLength(32);
            e.Property(x => x.RelatedRunId).HasMaxLength(64);
            e.Property(x => x.StepName).HasMaxLength(128);
            e.Property(x => x.DetailsJson).HasColumnType("nvarchar(max)");
            e.HasIndex(x => new { x.RunId, x.OccurredAt });
            e.HasIndex(x => x.RelatedRunId);
        });

        modelBuilder.Entity<OperationStartRequestEntity>(e =>
        {
            e.ToTable("OperationStartRequests");
            e.HasKey(x => x.RunId);
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.OperationInstanceId).HasMaxLength(64);
            e.Property(x => x.OperationDefinitionId).HasMaxLength(128);
            e.Property(x => x.IdempotencyKey).HasMaxLength(128);
            e.Property(x => x.CorrelationId).HasMaxLength(128);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ProcedureId).HasMaxLength(128);
            e.Property(x => x.ParametersJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.InputSourcesJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.RequestedBy).HasMaxLength(256);
            e.Property(x => x.ClaimedBy).HasMaxLength(128);
            e.Property(x => x.LastError).HasMaxLength(2048);
            // CTX-2: historical snapshot, not current ownership. No FK, no backfill.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.Property<byte[]>("RowVersion").IsRowVersion();
            e.HasIndex(x => x.IdempotencyKey)
                .IsUnique()
                .HasFilter("[IdempotencyKey] IS NOT NULL");
        });

        modelBuilder.Entity<OperationCancelRequestEntity>(e =>
        {
            e.ToTable("OperationCancelRequests");
            e.HasKey(x => x.RunId);
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.OperationInstanceId).HasMaxLength(64);
            e.Property(x => x.OperationDefinitionId).HasMaxLength(128);
            e.Property(x => x.RequestedBy).HasMaxLength(256);
        });

        modelBuilder.Entity<WorkflowCancelRequestEntity>(e =>
        {
            e.ToTable("WorkflowCancelRequests");
            e.HasKey(x => x.RunId);
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.WorkflowInstanceId).HasMaxLength(64);
            e.Property(x => x.WorkflowDefinitionId).HasMaxLength(128);
            e.Property(x => x.RequestedBy).HasMaxLength(256);
        });

        modelBuilder.Entity<WorkflowExternalControlRequestEntity>(e =>
        {
            e.ToTable("WorkflowExternalControlRequests");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.WorkflowInstanceId).HasMaxLength(64);
            e.Property(x => x.WorkflowDefinitionId).HasMaxLength(128);
            e.Property(x => x.ControlKind).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.RequestedBy).HasMaxLength(256);
            e.Property(x => x.AppliedBy).HasMaxLength(256);
            e.Property(x => x.LastError).HasMaxLength(2048);
            e.HasIndex(x => new { x.RunId, x.ControlKind })
                .IsUnique()
                .HasFilter("[Status] = 'queued'");
            e.HasIndex(x => new { x.RunId, x.RequestedAt });
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<RuntimeControlRequestEntity>(e =>
        {
            e.ToTable("RuntimeControlRequests");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.RuntimeId).HasMaxLength(128);
            e.Property(x => x.ControlKind).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.RequestedBy).HasMaxLength(256);
            e.Property(x => x.AppliedBy).HasMaxLength(256);
            e.Property(x => x.LastError).HasMaxLength(2048);
            e.HasIndex(x => new { x.RuntimeId, x.ControlKind })
                .IsUnique()
                .HasFilter("[Status] = 'queued'");
            e.HasIndex(x => new { x.RuntimeId, x.RequestedAt });
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<AuditLogEntity>(e =>
        {
            // AUD-1.1: the integrity guard (design gate §19.2). Declaring the triggers makes EF read generated values without
            // a bare OUTPUT clause, which SQL Server refuses on a table with enabled triggers.
            e.ToTable("AuditLogs", t =>
            {
                t.HasTrigger(AuditLogSchema.UpdateGuardTrigger);
                t.HasTrigger(AuditLogSchema.DeleteGuardTrigger);
                t.HasCheckConstraint(AuditLogSchema.ProducerCheck, AuditLogSchema.ProducerCheckSql);
                t.HasCheckConstraint(AuditLogSchema.ClassificationSetCheck, AuditLogSchema.ClassificationSetCheckSql);
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.Actor).HasMaxLength(256);
            e.Property(x => x.Action).HasMaxLength(128);
            e.Property(x => x.Outcome).HasMaxLength(64);
            e.Property(x => x.ModuleId).HasMaxLength(128);
            e.Property(x => x.ScheduleId).HasMaxLength(128);
            e.Property(x => x.RunId).HasMaxLength(64);
            // CTX-2: context of the resource this entry concerns, populated only where the caller
            // already has it in hand. No FK, no backfill of pre-CTX-2 rows.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            // CTX-3B: whole-branch review Finding 2. Without an explicit length this column generates as
            // nvarchar(max) -- an LOB type that can never participate in an index key -- foreclosing the
            // plan's own deliberate "no index now, add one later if a query need emerges" position. 64
            // fits the 32-hex ids Task 1/Plan 4 actually store, matching the sibling
            // TelemetryEventEntity.CorrelationId's own HasMaxLength(64) immediately below. Still no index
            // here -- only the column shape changes.
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.HasIndex(x => new { x.At, x.Id }).IsDescending(true, true);
            e.HasIndex(x => new { x.Outcome, x.At }).HasFilter("[Outcome] IS NOT NULL").IsDescending(false, true);
            e.HasIndex(x => new { x.ModuleId, x.At }).HasFilter("[ModuleId] IS NOT NULL").IsDescending(false, true);
            e.HasIndex(x => new { x.ScheduleId, x.At }).HasFilter("[ScheduleId] IS NOT NULL").IsDescending(false, true);
            e.HasIndex(x => new { x.RunId, x.At }).HasFilter("[RunId] IS NOT NULL").IsDescending(false, true);
            e.HasIndex(x => new { x.ResourceContextId, x.At })
                .HasDatabaseName("IX_AuditLogs_ResourceContextId_At")
                .HasFilter("[ResourceContextId] IS NOT NULL")
                .IsDescending(false, true);

            // AUD-1.1 (§10.1, §11.8, §13, §14): event identity, producer, details format and the classification set.
            e.Property(x => x.EventId).HasMaxLength(64);
            e.Property(x => x.OperationEventId).HasMaxLength(64);
            e.Property(x => x.Producer).HasMaxLength(16);
            e.Property(x => x.DetailsFormat).HasMaxLength(16);
            e.Property(x => x.ClassificationState).HasMaxLength(16);
            e.Property(x => x.ActorKind).HasMaxLength(16);
            e.Property(x => x.ActorUserId).HasMaxLength(64);
            e.Property(x => x.ActorUsername).HasMaxLength(256);
            e.Property(x => x.ActorExternalProvider).HasMaxLength(16);
            e.Property(x => x.ActorExternalTenantId).HasMaxLength(64);
            e.Property(x => x.ActorExternalSubjectId).HasMaxLength(64);
            e.Property(x => x.ActorAttribution).HasMaxLength(32);
            e.Property(x => x.AttributionIssue).HasMaxLength(64);
            e.Property(x => x.AttributionIssueCertainty).HasMaxLength(16);
            e.Property(x => x.TargetType).HasMaxLength(64);
            e.Property(x => x.TargetId).HasMaxLength(256);
            e.Property(x => x.Category).HasMaxLength(32);
            e.Property(x => x.Severity).HasMaxLength(16);
            e.Property(x => x.Visibility).HasMaxLength(16);
            e.Property(x => x.Basis).HasMaxLength(32);
            e.Property(x => x.OutcomeCode).HasMaxLength(16);
            e.Property(x => x.OutcomeProvenance).HasMaxLength(16);

            // §16 indexes. Named, so they never merge with an unnamed index on the same columns.
            e.HasIndex(x => x.EventId, AuditLogSchema.EventIdIndex)
                .IsUnique()
                .HasFilter("[EventId] IS NOT NULL");
            e.HasIndex(x => new { x.ActorUserId, x.At, x.Id }, "IX_AuditLogs_ActorUserId_At_Id")
                .HasFilter("[ActorUserId] IS NOT NULL")
                .IsDescending(false, true, true);
            e.HasIndex(x => new { x.TargetType, x.TargetId, x.At, x.Id }, "IX_AuditLogs_TargetType_TargetId_At_Id")
                .HasFilter("[TargetType] IS NOT NULL AND [TargetId] IS NOT NULL")
                .IsDescending(false, false, true, true);
            e.HasIndex(x => new { x.At, x.Id }, "IX_AuditLogs_DefaultVisible_At_Id")
                .HasFilter("[Visibility] = N'default'")
                .IsDescending(true, true);
            e.HasIndex(x => x.Id, AuditLogSchema.UnclassifiedIndex)
                .HasFilter("[ClassificationState] IS NULL");
        });

        modelBuilder.Entity<TelemetryEventEntity>(e =>
        {
            e.ToTable("TelemetryEvents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.Property(x => x.EventType).HasMaxLength(128);
        });

        modelBuilder.Entity<PlatformEventEntity>(e =>
        {
            e.ToTable("PlatformEvents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Type).HasMaxLength(256);
            e.Property(x => x.Source).HasMaxLength(256);
            e.Property(x => x.SpecVersion).HasMaxLength(16);
            e.Property(x => x.DataContentType).HasMaxLength(128);
            e.Property(x => x.DataJson).HasMaxLength(16384);
            e.Property(x => x.Severity).HasMaxLength(32);
            e.Property(x => x.Subject).HasMaxLength(512);
            e.Property(x => x.DedupeKey).HasMaxLength(512);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ModuleId).HasMaxLength(128);
            e.Property(x => x.ProcedureId).HasMaxLength(128);
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.ScheduleId).HasMaxLength(64);
            e.Property(x => x.ActorId).HasMaxLength(64);
            e.Property(x => x.CorrelationId).HasMaxLength(128);
            e.Property(x => x.CausationId).HasMaxLength(64);
            // CTX-2: inherited from the causal run/schedule/incident snapshot at emission. No FK,
            // no backfill of pre-CTX-2 rows.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.HasIndex(x => new { x.IntegrationId, x.OccurredAtUtc }).IsDescending(false, true);
            e.HasIndex(x => new { x.ResourceContextId, x.OccurredAtUtc })
                .HasDatabaseName("IX_PlatformEvents_ResourceContextId_OccurredAtUtc")
                .HasFilter("[ResourceContextId] IS NOT NULL")
                .IsDescending(false, true);
            e.HasIndex(x => new { x.ScheduleId, x.OccurredAtUtc })
                .HasFilter("[ScheduleId] IS NOT NULL")
                .IsDescending(false, true);
            e.HasIndex(x => new { x.Type, x.OccurredAtUtc }).IsDescending(false, true);
            e.HasIndex(x => new { x.Severity, x.OccurredAtUtc }).IsDescending(false, true);
            e.HasIndex(x => x.CorrelationId).HasFilter("[CorrelationId] IS NOT NULL");
            e.HasIndex(x => x.RecordedAtUtc).IsDescending();
            e.HasIndex(x => new { x.Source, x.Type, x.DedupeKey })
                .HasFilter("[DedupeKey] IS NOT NULL")
                .IsUnique();
            e.HasIndex(x => new { x.RunId, x.OccurredAtUtc })
                .HasFilter("[RunId] IS NOT NULL")
                .IsDescending(false, true);
            e.HasIndex(x => new { x.ModuleId, x.OccurredAtUtc })
                .HasFilter("[ModuleId] IS NOT NULL")
                .IsDescending(false, true);
        });

        modelBuilder.Entity<NotificationDefinitionEntity>(e =>
        {
            e.ToTable("NotificationDefinitions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DisplayName).HasMaxLength(256);
            e.Property(x => x.Description).HasMaxLength(1024);
            e.Property(x => x.SourceKind).HasMaxLength(32);
            e.Property(x => x.Origin).HasMaxLength(32);
            e.Property(x => x.Scope).HasMaxLength(32);
            e.Property(x => x.Mutability).HasMaxLength(64);
            e.Property(x => x.ModuleId).HasMaxLength(128);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.PrimaryEventType).HasMaxLength(256);
            e.Property(x => x.DefaultSeverity).HasMaxLength(32);
            e.Property(x => x.RuleJson).HasMaxLength(65536);
            e.Property(x => x.TemplateJson).HasMaxLength(65536);
            e.Property(x => x.CreatedByActorId).HasMaxLength(64);
            e.Property(x => x.UpdatedByActorId).HasMaxLength(64);
            e.HasIndex(x => new { x.SourceKind, x.IsEnabled });
            e.HasIndex(x => x.PrimaryEventType).HasFilter("[PrimaryEventType] IS NOT NULL");
            e.HasIndex(x => x.ModuleId).HasFilter("[ModuleId] IS NOT NULL");
            e.HasIndex(x => x.IntegrationId).HasFilter("[IntegrationId] IS NOT NULL");
            e.HasIndex(x => x.Origin);
            e.HasIndex(x => new { x.Scope, x.IntegrationId, x.DisplayName })
                .HasFilter("[Origin] = N'userCreated'")
                .IsUnique();
        });

        modelBuilder.Entity<NotificationSubscriptionEntity>(e =>
        {
            e.ToTable("NotificationSubscriptions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.NotificationDefinitionId).HasMaxLength(64);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.RecipientKind).HasMaxLength(32);
            e.Property(x => x.RecipientRef).HasMaxLength(128);
            e.Property(x => x.DeliveryMode).HasMaxLength(32);
            e.Property(x => x.Origin).HasMaxLength(32);
            e.Property(x => x.CreatedByActorId).HasMaxLength(64);
            e.Property(x => x.UpdatedByActorId).HasMaxLength(64);
            e.HasIndex(x => x.NotificationDefinitionId);
            e.HasIndex(x => x.IntegrationId).HasFilter("[IntegrationId] IS NOT NULL");
            e.HasIndex(x => new { x.RecipientKind, x.RecipientRef });
            e.HasIndex(x => new { x.NotificationDefinitionId, x.RecipientKind, x.RecipientRef })
                .HasFilter("[IntegrationId] IS NULL")
                .IsUnique();
            e.HasIndex(x => new { x.NotificationDefinitionId, x.IntegrationId, x.RecipientKind, x.RecipientRef })
                .HasFilter("[IntegrationId] IS NOT NULL")
                .IsUnique();
        });

        modelBuilder.Entity<NotificationSubscriptionUserOverrideEntity>(e =>
        {
            e.ToTable("NotificationSubscriptionUserOverrides");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.NotificationDefinitionId).HasMaxLength(64);
            e.Property(x => x.OperationalTeamId).HasMaxLength(64);
            e.Property(x => x.CreatedByActorId).HasMaxLength(64);
            e.HasIndex(x => new { x.UserId, x.NotificationDefinitionId });
            e.HasIndex(x => new { x.UserId, x.NotificationDefinitionId, x.OperationalTeamId })
                .HasFilter("[OperationalTeamId] IS NOT NULL")
                .IsUnique();
            e.HasIndex(x => new { x.UserId, x.NotificationDefinitionId })
                .HasFilter("[OperationalTeamId] IS NULL")
                .IsUnique();
        });

        modelBuilder.Entity<NotificationInstanceEntity>(e =>
        {
            e.ToTable("NotificationInstances");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.NotificationDefinitionId).HasMaxLength(64);
            e.Property(x => x.NotificationKind).HasMaxLength(32);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.PlatformEventId).HasMaxLength(64);
            e.Property(x => x.AttentionIncidentId).HasMaxLength(64);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ModuleId).HasMaxLength(128);
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.ScheduleId).HasMaxLength(64);
            // CTX-2: inherited from the causal PlatformEvent/AttentionIncident. No FK, no backfill.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.Property(x => x.InstanceDedupeKey).HasMaxLength(256);
            e.Property(x => x.RenderedSubject).HasMaxLength(512);
            e.Property(x => x.RenderedSummary).HasMaxLength(1024);
            e.Property(x => x.RenderedBodyText).HasMaxLength(65536);
            e.Property(x => x.RenderedBodyHtml).HasMaxLength(65536);
            e.Property(x => x.RenderedActionText).HasMaxLength(256);
            e.Property(x => x.TargetType).HasMaxLength(64);
            e.Property(x => x.TargetId).HasMaxLength(128);
            e.Property(x => x.TargetView).HasMaxLength(64);
            e.Property(x => x.RenderedContentFieldsJson).HasMaxLength(65536);
            e.Property(x => x.TemplateVersionHash).HasMaxLength(64);
            e.Property(x => x.RenderContextJson).HasMaxLength(65536);
            e.Property(x => x.RecipientSnapshotJson).HasMaxLength(65536);
            e.Property(x => x.SuppressionReason).HasMaxLength(128);
            e.HasIndex(x => new { x.NotificationDefinitionId, x.InstanceDedupeKey }).IsUnique();
            e.HasIndex(x => new { x.IntegrationId, x.CreatedAtUtc })
                .HasFilter("[IntegrationId] IS NOT NULL")
                .IsDescending(false, true);
            e.HasIndex(x => new { x.AttentionIncidentId, x.NotificationKind })
                .HasFilter("[AttentionIncidentId] IS NOT NULL");
            e.HasIndex(x => x.PlatformEventId).HasFilter("[PlatformEventId] IS NOT NULL");
            e.HasIndex(x => new { x.ResourceContextId, x.CreatedAtUtc })
                .HasDatabaseName("IX_NotificationInstances_ResourceContextId_CreatedAtUtc")
                .HasFilter("[ResourceContextId] IS NOT NULL")
                .IsDescending(false, true);
        });

        modelBuilder.Entity<NotificationDeliveryOutboxEntity>(e =>
        {
            e.ToTable("NotificationDeliveryOutbox");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.NotificationInstanceId).HasMaxLength(64);
            e.Property(x => x.RecipientEmail).HasMaxLength(320);
            e.Property(x => x.RecipientDisplayName).HasMaxLength(256);
            e.Property(x => x.RecipientKind).HasMaxLength(32);
            e.Property(x => x.RecipientSource).HasMaxLength(64);
            e.Property(x => x.Channel).HasMaxLength(32);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.LastError).HasMaxLength(2048);
            e.Property(x => x.SentAtUtc);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.NotificationInstanceId, x.RecipientEmail, x.Channel }).IsUnique();
            e.HasIndex(x => new { x.Status, x.NextAttemptAtUtc });
        });

        modelBuilder.Entity<NotificationUserInboxItemEntity>(e =>
        {
            e.ToTable("NotificationUserInboxItems");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.NotificationInstanceId).HasMaxLength(64);
            e.Property(x => x.PrincipalUserId).HasMaxLength(64);
            e.Property(x => x.DeliveryOutboxId).HasMaxLength(64);
            e.Property(x => x.SourceRecipientKind).HasMaxLength(32);
            e.Property(x => x.SourceRecipientRef).HasMaxLength(64);
            e.HasIndex(x => new { x.PrincipalUserId, x.NotificationInstanceId }).IsUnique();
            e.HasIndex(x => new { x.PrincipalUserId, x.IsRead, x.CreatedAtUtc });
            e.HasIndex(x => new { x.PrincipalUserId, x.CreatedAtUtc, x.Id });
        });

        modelBuilder.Entity<NotificationUserPreferenceEntity>(e =>
        {
            e.ToTable("NotificationUserPreferences");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.NotificationDefinitionId).HasMaxLength(64);
            e.Property(x => x.Channel).HasMaxLength(16);
            e.Property(x => x.UpdatedByActorId).HasMaxLength(64);
            e.HasIndex(x => new { x.UserId, x.NotificationDefinitionId, x.Channel }).IsUnique();
        });

        modelBuilder.Entity<SecretDescriptorEntity>(e =>
        {
            e.ToTable("SecretDescriptors");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(256);
            e.Property(x => x.Provider).HasMaxLength(128);
            e.Property(x => x.ActiveVersion).HasMaxLength(64);
            e.Property<byte[]>("RowVersion").IsRowVersion();
        });

        modelBuilder.Entity<SecretVersionEntity>(e =>
        {
            e.ToTable("SecretVersions");
            e.HasKey(x => new { x.SecretId, x.Version });
            e.Property(x => x.Version).HasMaxLength(64);
            e.Property(x => x.KeyId).HasMaxLength(256);
        });

        modelBuilder.Entity<SecretAuditEntity>(e =>
        {
            e.ToTable("SecretAudits");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.EventType).HasMaxLength(64);
            e.Property(x => x.Actor).HasMaxLength(256);
            e.Property(x => x.Outcome).HasMaxLength(64);
        });

        modelBuilder.Entity<EnrollmentTokenEntity>(e =>
        {
            e.ToTable("EnrollmentTokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.Token).HasMaxLength(256);
            e.Property(x => x.RuntimeId).HasMaxLength(128);
            e.Property(x => x.EnvironmentId).HasMaxLength(128);
            e.Property(x => x.ScopesJson).HasMaxLength(4096);
        });

        modelBuilder.Entity<RuntimeIdentityEntity>(e =>
        {
            e.ToTable("RuntimeIdentities");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(128);
            e.Property(x => x.DisplayName).HasMaxLength(256);
            e.Property(x => x.CredentialType).HasMaxLength(64);
            e.Property(x => x.PublicKeyOrThumbprint).HasMaxLength(512);
            e.Property(x => x.ManagedIdentityPrincipalId).HasMaxLength(256);
            e.Property(x => x.DeclaredScopesJson).HasMaxLength(4096);
        });

        // ResourceContexts is the ownership/namespace dimension. Real foreign keys from the three
        // context-owned resource tables are a deliberate exception to this codebase's string-correlation
        // convention between operator aggregates: that convention exists to avoid coupling aggregate
        // lifecycles, whereas this is a small dimension table and the FK buys a structural guarantee
        // that a context owning resources cannot be removed out from under them.
        modelBuilder.Entity<ResourceContextEntity>(e =>
        {
            e.ToTable("ResourceContexts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(256).IsRequired();
            e.Property(x => x.Slug).HasMaxLength(128).IsRequired();
            e.Property(x => x.Kind).HasMaxLength(32).IsRequired();
            e.Property(x => x.State).HasMaxLength(32).IsRequired();
            e.Property(x => x.IsReserved).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1024);
            e.Property(x => x.CreatedAtUtc);
            e.Property(x => x.UpdatedAtUtc);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.Slug).HasDatabaseName("UX_ResourceContexts_Slug").IsUnique();
        });

        modelBuilder.Entity<ConnectionEntity>(e =>
        {
            e.ToTable("Connections");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.ConnectorDefinitionId).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(256);
            e.Property(x => x.ConfigJson).HasMaxLength(4096);
            e.Property(x => x.SecretRefsJson).HasMaxLength(4096);
            e.Property(x => x.ScopeKey).HasMaxLength(256);
            e.Property(x => x.ResourceContextId).HasMaxLength(64).IsRequired();
            e.Property(x => x.OwnerId).HasMaxLength(256);
            e.Property(x => x.State);
            e.Property(x => x.LastVerificationStatus);
            e.Property(x => x.LastVerificationAtUtc);
            e.Property(x => x.LastVerificationSummary).HasMaxLength(512);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.ResourceContextId).HasDatabaseName("IX_Connections_ResourceContextId");
            e.HasOne<ResourceContextEntity>()
                .WithMany()
                .HasForeignKey(x => x.ResourceContextId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<IntegrationEntity>(e =>
        {
            e.ToTable("Integrations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DisplayName).HasMaxLength(256);
            e.Property(x => x.ModuleId).HasMaxLength(128);
            e.Property(x => x.ScopeKey).HasMaxLength(256);
            e.Property(x => x.ResourceContextId).HasMaxLength(64).IsRequired();
            e.Property(x => x.State);
            e.Property(x => x.SettingsJson).HasMaxLength(8192);
            e.Property<byte[]>("RowVersion").IsRowVersion();
            e.HasIndex(x => x.ResourceContextId).HasDatabaseName("IX_Integrations_ResourceContextId");
            e.HasOne<ResourceContextEntity>()
                .WithMany()
                .HasForeignKey(x => x.ResourceContextId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BindingEntity>(e =>
        {
            e.ToTable("Bindings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ModuleId).HasMaxLength(128);
            e.Property(x => x.SlotName).HasMaxLength(128);
            e.Property(x => x.ContractType).HasMaxLength(512);
            e.Property(x => x.ConnectionId).HasMaxLength(64);
            e.Property(x => x.CapabilityId).HasMaxLength(128);
            e.Property(x => x.State);
        });

        modelBuilder.Entity<UserEntity>(e =>
        {
            e.ToTable("Users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Username).HasMaxLength(256).UseCollation(UsernameCollation);
            e.HasIndex(x => x.Username)
                .HasDatabaseName("UX_Users_Username")
                .IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(256);
            e.Property(x => x.EmailAddress).HasMaxLength(512);
            e.Property(x => x.PendingEmailAddress).HasMaxLength(512);
            e.HasIndex(x => x.EmailAddress)
                .HasDatabaseName("UX_Users_VerifiedContactEmail")
                .IsUnique()
                .HasFilter("[EmailVerifiedAtUtc] IS NOT NULL AND [EmailAddress] IS NOT NULL");
            e.Property(x => x.DisplayTimeZoneId).HasMaxLength(128);
            e.Property(x => x.AvatarKind).HasMaxLength(32);
            e.Property(x => x.AvatarOptionId).HasMaxLength(64);
            e.Property(x => x.AvatarImageKey).HasMaxLength(64);
            e.Property<byte[]>("RowVersion").IsRowVersion();
            e.HasIndex(x => x.IsBreakGlassEligible)
                .HasDatabaseName("UX_Users_EmergencyAccess")
                .IsUnique()
                .HasFilter("[IsBreakGlassEligible] = 1");
        });

        modelBuilder.Entity<UserPreferenceEntity>(e =>
        {
            e.ToTable("UserPreferences");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.Appearance).HasMaxLength(32);
            e.Property(x => x.TimeFormat).HasMaxLength(32);
            e.Property<byte[]>("RowVersion").IsRowVersion();
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserProfileImageEntity>(e =>
        {
            e.ToTable("UserProfileImages");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.ImageKey).HasMaxLength(64);
            e.Property(x => x.ContentType).HasMaxLength(64);
            e.Property(x => x.Content).HasColumnType("varbinary(max)");
            e.HasIndex(x => new { x.UserId, x.ImageKey, x.Size }).IsUnique();
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IdentityLinkEntity>(e =>
        {
            e.ToTable("IdentityLinks", t => t.HasCheckConstraint(
                "CK_IdentityLinks_EntraRequiresTenant",
                "[Source] <> 0 OR ([TenantId] IS NOT NULL AND DATALENGTH([TenantId]) > 0)"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.ExternalId).HasMaxLength(256);
            e.Property(x => x.TenantId).HasMaxLength(64);
            e.Property(x => x.RegistrationId).HasMaxLength(64);
            e.Property(x => x.ProviderSubject).HasMaxLength(256);
            e.Property(x => x.DisplayNameSnapshot).HasMaxLength(256);
            e.Property(x => x.UserPrincipalNameSnapshot).HasMaxLength(512);
            e.Property(x => x.MailSnapshot).HasMaxLength(512);
            e.Property<byte[]>("RowVersion").IsRowVersion();
            e.HasIndex(x => new { x.Source, x.ExternalId })
                .IsUnique()
                .HasDatabaseName("UX_IdentityLinks_Local_Source_ExternalId")
                .HasFilter("[Source] = 1");
            e.HasIndex(x => new { x.Source, x.TenantId, x.ExternalId })
                .IsUnique()
                .HasDatabaseName("UX_IdentityLinks_Entra_Source_TenantId_ExternalId")
                .HasFilter("[Source] = 0 AND [TenantId] IS NOT NULL");
            // Named explicitly so the filtered one-Local-link index below is not mistaken for the FK index.
            e.HasIndex(x => x.UserId, "IX_IdentityLinks_UserId");
            e.HasIndex(x => x.UserId, "UX_IdentityLinks_Local_UserId")
                .IsUnique()
                .HasFilter("[Source] = 1");
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UsernameLedgerEntity>(e =>
        {
            e.ToTable("UsernameLedger", t => t.HasCheckConstraint(
                "CK_UsernameLedger_RetiredReason",
                "([RetiredAtUtc] IS NULL AND [RetiredReason] IS NULL) OR ([RetiredAtUtc] IS NOT NULL AND [RetiredReason] IN (N'rename', N'canonicalization', N'backfill_previous'))"));
            e.HasKey(x => x.Username).HasName("PK_UsernameLedger");
            e.Property(x => x.Username).HasMaxLength(256).UseCollation(UsernameCollation);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.RetiredReason).HasMaxLength(32);
            e.HasIndex(x => x.UserId, "IX_UsernameLedger_UserId");
            e.HasIndex(x => x.UserId, "UX_UsernameLedger_Current_UserId")
                .IsUnique()
                .HasFilter("[RetiredAtUtc] IS NULL");
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RoleEntity>(e =>
        {
            e.ToTable("Roles");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(256);
            e.Property(x => x.Description).HasMaxLength(512);
            e.Property(x => x.PermissionsJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.Name).IsUnique();
        });

        modelBuilder.Entity<UserRoleEntity>(e =>
        {
            e.ToTable("UserRoles");
            e.HasKey(x => new { x.UserId, x.RoleId });
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.RoleId).HasMaxLength(64);
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RoleEntity>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LocalCredentialEntity>(e =>
        {
            e.ToTable("LocalCredentials");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.PasswordHash).IsRequired().HasMaxLength(512);
            e.Property(x => x.Salt).IsRequired().HasMaxLength(256);
            e.Property(x => x.Algorithm).IsRequired().HasMaxLength(64);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserTotpCredentialEntity>(e =>
        {
            e.ToTable("UserTotpCredentials");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.ProtectedSecret).IsRequired();
            e.Property(x => x.ProtectorKeyId).IsRequired().HasMaxLength(128);
            e.Property(x => x.CredentialId).IsRequired().HasMaxLength(64);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UserTotpReplacementCandidateEntity>(e =>
        {
            e.ToTable("UserTotpReplacementCandidates");
            e.HasKey(x => x.CandidateId);
            e.Property(x => x.CandidateId).HasMaxLength(64);
            e.Property(x => x.UserId).IsRequired().HasMaxLength(64);
            e.Property(x => x.ProtectedSecret).IsRequired();
            e.Property(x => x.ProtectorKeyId).IsRequired().HasMaxLength(128);
            e.Property(x => x.StagedAgainstCredentialId).IsRequired().HasMaxLength(64);
            e.Property(x => x.CreatedUtc).HasColumnType("datetime2");
            e.Property(x => x.ExpiresAtUtc).HasColumnType("datetime2");
            e.Property(x => x.VerifiedUtc).HasColumnType("datetime2");
            // At most one live (staged or verified) candidate per user; superseded and consumed rows are history awaiting the next stage's purge.
            e.HasIndex(x => x.UserId).IsUnique().HasFilter("[Status] < 2").HasDatabaseName("UX_UserTotpReplacementCandidates_Live");
            // Every candidate of a user, history included: a user-scoped delete or purge seeks here instead of scanning (and locking)
            // other users' rows. Named, because the filtered index above is on the same column.
            e.HasIndex(x => x.UserId, "IX_UserTotpReplacementCandidates_UserId");
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserMfaRecoveryCodeEntity>(e =>
        {
            e.ToTable("UserMfaRecoveryCodes");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.CodeHash).IsRequired().HasMaxLength(512);
            e.Property(x => x.Salt).IsRequired().HasMaxLength(256);
            e.Property(x => x.Algorithm).IsRequired().HasMaxLength(64);
            e.HasIndex(x => x.UserId);
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountActionTokenEntity>(e =>
        {
            e.ToTable("AccountActionTokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.TokenHash).IsRequired().HasMaxLength(128);
            e.Property(x => x.DestinationEmail).HasMaxLength(512);
            e.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("UX_AccountActionTokens_TokenHash");
            e.HasIndex(x => new { x.UserId, x.Purpose }).HasDatabaseName("IX_AccountActionTokens_UserId_Purpose");
            e.HasOne<UserEntity>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ModuleInstallationStateEntity>(e =>
        {
            e.ToTable("ModuleInstallationStates");
            e.HasKey(x => new { x.EnvironmentId, x.ModuleId });
            e.Property(x => x.EnvironmentId).HasMaxLength(128);
            e.Property(x => x.ModuleId).HasMaxLength(128);
            e.Property(x => x.Version).HasMaxLength(64);
            e.HasIndex(x => x.Enabled);
        });

        modelBuilder.Entity<ScheduleDefinitionEntity>(e =>
        {
            e.ToTable("ScheduleDefinitions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ResourceContextId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Name).HasMaxLength(256);
            e.Property(x => x.RecurrenceExpression).HasMaxLength(256);
            e.Property(x => x.TimeZone).HasMaxLength(128);
            e.Property(x => x.TargetJobConfigurationJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.ExecutionPolicyRef).HasMaxLength(256);
            e.Property(x => x.ProcedureId).HasMaxLength(128);
            e.Property(x => x.InputsJson).HasColumnType("nvarchar(max)");
            e.HasIndex(x => x.ResourceContextId).HasDatabaseName("IX_ScheduleDefinitions_ResourceContextId");
            e.HasOne<ResourceContextEntity>()
                .WithMany()
                .HasForeignKey(x => x.ResourceContextId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ScheduleAssignmentEntity>(e =>
        {
            e.ToTable("ScheduleAssignments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.ScheduleId).HasMaxLength(64);
            e.Property(x => x.RuntimePlaneId).HasMaxLength(128);
            // SQL Server: nvarchar(n) allows n <= 4000; use max for 4096 logical cap (matches connector JSON columns).
            e.Property(x => x.PolicyOverrides).HasMaxLength(4096).HasColumnType("nvarchar(max)");
            e.HasIndex(x => x.RuntimePlaneId);
        });

        modelBuilder.Entity<ScheduleRunEntity>(e =>
        {
            e.ToTable("ScheduleRuns");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.ScheduleId).HasMaxLength(64);
            e.Property(x => x.AssignmentId).HasMaxLength(64);
            e.Property(x => x.Outcome).HasMaxLength(64);
            e.Property(x => x.OutcomeReason).HasMaxLength(2048);
            e.Property(x => x.RunId).HasMaxLength(64);
            e.Property(x => x.ClaimedByHostId).HasMaxLength(128);
            // CTX-2: snapshotted from ScheduleDefinition.ResourceContextId at claim time, immutable
            // thereafter. No FK, no backfill of pre-CTX-2 rows.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.HasIndex(x => new { x.ScheduleId, x.FireTimeUtc }).IsUnique();
            e.HasIndex(x => x.AssignmentId);
            e.HasIndex(x => x.ResourceContextId).HasDatabaseName("IX_ScheduleRuns_ResourceContextId");
        });

        modelBuilder.Entity<ScheduleStateEntity>(e =>
        {
            e.ToTable("ScheduleStates");
            e.HasKey(x => x.AssignmentId);
            e.Property(x => x.AssignmentId).HasMaxLength(64);
            e.Property(x => x.LastOutcome).HasMaxLength(64);
            e.Property(x => x.LastOutcomeReason).HasMaxLength(2048);
        });

        modelBuilder.Entity<SchedulerDispatchHeartbeatEntity>(e =>
        {
            e.ToTable("SchedulerDispatchHeartbeats");
            e.HasKey(x => new { x.RuntimePlaneId, x.HostId });
            e.Property(x => x.RuntimePlaneId).HasMaxLength(128);
            e.Property(x => x.HostId).HasMaxLength(128);
            e.Property(x => x.LastErrorSummary).HasMaxLength(512);
            e.Property(x => x.ApplicationVersion).HasMaxLength(128);
            e.Property(x => x.EnvironmentName).HasMaxLength(64);
        });

        modelBuilder.Entity<InstanceAuthUiPolicyEntity>(e =>
        {
            e.ToTable("InstanceAuthUiPolicies");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.RowVersion).IsRowVersion();
        });

        modelBuilder.Entity<EntraInstanceRegistrationEntity>(e =>
        {
            e.ToTable("EntraInstanceRegistrations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DisplayName).HasMaxLength(256);
            e.Property(x => x.Authority).HasMaxLength(512);
            e.Property(x => x.ClientId).HasMaxLength(128);
            e.Property(x => x.ClientSecretRef).HasMaxLength(64);
            e.Property(x => x.CallbackPath).HasMaxLength(256);
            e.Property(x => x.AzureTenantId).HasMaxLength(64);
            e.Property(x => x.AuthenticationContextId).HasMaxLength(8);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.IsActive).IsUnique().HasFilter("[IsActive] = 1");
            e.HasOne(x => x.Diagnostics)
                .WithOne()
                .HasForeignKey<EntraRegistrationDiagnosticsEntity>(x => x.RegistrationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Probe telemetry, apart from the registration so that a probe never touches the configuration row (SEC-2.4).
        modelBuilder.Entity<EntraRegistrationDiagnosticsEntity>(e =>
        {
            e.ToTable("EntraRegistrationDiagnostics");
            e.HasKey(x => x.RegistrationId);
            e.Property(x => x.RegistrationId).HasMaxLength(64);
            // The database default applies to a column left out of an insert. EF also reads a CLR 0 (Unknown) as "left out" for an
            // insert, so an EF insert must not carry Unknown; AddAsync maps it to the default, and the probes write with SQL.
            e.Property(x => x.OpenIdConfigurationStatus).HasDefaultValue(EntraRegistrationDiagnosticsEntity.DefaultOpenIdConfigurationStatus);
            e.Property(x => x.DirectoryDiscoveryStatus).HasDefaultValue(EntraRegistrationDiagnosticsEntity.DefaultDirectoryDiscoveryStatus);
            e.Property(x => x.LastOpenIdValidationSummary).HasMaxLength(512);
            e.Property(x => x.LastOpenIdValidationDetail).HasMaxLength(4000);
            e.Property(x => x.LastDirectoryDiscoverySummary).HasMaxLength(512);
            e.Property(x => x.LastDirectoryDiscoveryDetail).HasMaxLength(4000);
        });

        // The Management Host's dated reading of its own sign-in configuration, for the emergency command line (one row per host).
        // Written only by SqlHostConfigurationAttestationStore, with SQL that stamps the times from the database's clock.
        modelBuilder.Entity<HostConfigurationAttestationEntity>(e =>
        {
            e.ToTable("HostConfigurationAttestations");
            e.HasKey(x => x.HostId);
            e.Property(x => x.HostId).HasMaxLength(64);
            e.Property(x => x.Source).HasMaxLength(32);
            e.Property(x => x.ProcessInstanceId).HasMaxLength(64);
            e.Property(x => x.DatabaseFingerprint).HasMaxLength(64);
        });

        modelBuilder.Entity<EntraAccessRequestEntity>(e =>
        {
            e.ToTable("EntraAccessRequests");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.RegistrationId).HasMaxLength(64);
            e.Property(x => x.TenantId).HasMaxLength(64);
            e.Property(x => x.ProviderObjectId).HasMaxLength(64);
            e.Property(x => x.DisplayNameSnapshot).HasMaxLength(256);
            e.Property(x => x.UserPrincipalNameSnapshot).HasMaxLength(512);
            e.Property(x => x.MailSnapshot).HasMaxLength(512);
            e.Property(x => x.UserTypeSnapshot).HasMaxLength(32);
            e.Property(x => x.ReviewedByUserId).HasMaxLength(64);
            e.Property(x => x.ProvisionedUserId).HasMaxLength(64);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.RegistrationId, x.TenantId, x.ProviderObjectId, x.Status });
            e.HasIndex(x => new { x.TenantId, x.ProviderObjectId })
                .IsUnique()
                .HasDatabaseName("UX_EntraAccessRequests_PendingTenantIdentity")
                .HasFilter("[Status] = 0");
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<PlatformSettingValueEntity>(e =>
        {
            e.ToTable("PlatformSettingValues");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(256);
            e.Property(x => x.Key).HasMaxLength(128);
            e.Property(x => x.ScopeKind).HasMaxLength(32);
            e.Property(x => x.ScopeId).HasMaxLength(64);
            // No length: a module setting can be a table of many rows.
            e.Property(x => x.ValueJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.UpdatedByPrincipalId).HasMaxLength(128);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => new { x.Key, x.ScopeKind, x.ScopeId }).IsUnique();
        });

        modelBuilder.Entity<AttentionIncidentEntity>(e =>
        {
            e.ToTable("AttentionIncidents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ConditionKey).HasMaxLength(128);
            e.Property(x => x.Status).HasMaxLength(32);
            e.Property(x => x.ResolutionReason).HasMaxLength(256);
            e.Property(x => x.AcknowledgedBy).HasMaxLength(64);
            e.Property(x => x.AcknowledgementNote).HasMaxLength(1024);
            // CTX-2: snapshotted from the Integration's ResourceContext at open, immutable
            // thereafter. No FK, no backfill of pre-CTX-2 rows. Uniqueness stays current-Integration
            // scoped; ResourceContext existing is not a reason to widen it.
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.HasIndex(x => new { x.IntegrationId, x.ConditionKey, x.Status });
            e.HasIndex(x => new { x.IntegrationId, x.ConditionKey, x.StartedAtUtc });
            e.HasIndex(x => new { x.IntegrationId, x.ConditionKey })
                .IsUnique()
                .HasFilter("[Status] = N'Active'");
            e.HasIndex(x => x.ResourceContextId).HasDatabaseName("IX_AttentionIncidents_ResourceContextId");
        });
        modelBuilder.Entity<InstanceAttentionRoutingEntity>(e =>
        {
            e.ToTable("InstanceAttentionRoutings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.ConditionKey).HasMaxLength(128);
            e.Property(x => x.PrimaryOperationalTeamId).HasMaxLength(64);
            e.Property(x => x.EscalationOperationalTeamId).HasMaxLength(64);
            e.HasIndex(x => x.ConditionKey);
            e.HasIndex(x => x.PrimaryOperationalTeamId);
            e.HasIndex(x => x.EscalationOperationalTeamId);
        });

        modelBuilder.Entity<IntegrationAttentionRoutingEntity>(e =>
        {
            e.ToTable("IntegrationAttentionRoutings");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ConditionKey).HasMaxLength(128);
            e.Property(x => x.PrimaryOperationalTeamId).HasMaxLength(64);
            e.Property(x => x.EscalationOperationalTeamId).HasMaxLength(64);
            e.HasIndex(x => new { x.IntegrationId, x.ConditionKey }).IsUnique();
            e.HasIndex(x => x.PrimaryOperationalTeamId);
            e.HasIndex(x => x.EscalationOperationalTeamId);
        });

        modelBuilder.Entity<OperationalTeamEntity>(e =>
        {
            e.ToTable("OperationalTeams");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(256);
            e.Property(x => x.Description).HasMaxLength(2048);
            e.HasIndex(x => x.Name);
        });

        modelBuilder.Entity<OperationalTeamMemberEntity>(e =>
        {
            e.ToTable("OperationalTeamMembers");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.OperationalTeamId).HasMaxLength(64);
            e.Property(x => x.MemberKind).HasMaxLength(32);
            e.Property(x => x.PrincipalUserId).HasMaxLength(64);
            e.Property(x => x.EmailAddress).HasMaxLength(512);
            e.Property(x => x.DisplayName).HasMaxLength(256);
            e.Property(x => x.ManagedContactId).HasMaxLength(64);
            e.HasIndex(x => x.OperationalTeamId);
            e.HasIndex(x => new { x.MemberKind, x.PrincipalUserId });
            e.HasIndex(x => new { x.MemberKind, x.ManagedContactId });
            e.HasCheckConstraint(
                "CK_OperationalTeamMembers_MemberKindPayload",
                "([MemberKind] = N'Principal' AND [PrincipalUserId] IS NOT NULL AND [EmailAddress] IS NULL AND [ManagedContactId] IS NULL) OR ([MemberKind] = N'ExternalEmail' AND [EmailAddress] IS NOT NULL AND [PrincipalUserId] IS NULL AND [ManagedContactId] IS NULL) OR ([MemberKind] = N'ManagedContact' AND [ManagedContactId] IS NOT NULL AND [PrincipalUserId] IS NULL AND [EmailAddress] IS NULL)");
            e.HasOne<OperationalTeamEntity>()
                .WithMany()
                .HasForeignKey(x => x.OperationalTeamId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.PrincipalUserId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ManagedContactEntity>()
                .WithMany()
                .HasForeignKey(x => x.ManagedContactId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ManagedContactEntity>(e =>
        {
            e.ToTable("ManagedContacts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DisplayName).HasMaxLength(256);
            e.Property(x => x.EmailAddress).HasMaxLength(512);
            e.Property(x => x.Source).HasMaxLength(32);
            e.Property(x => x.LinkedUserId).HasMaxLength(64);
            e.HasIndex(x => x.Source);
            e.HasIndex(x => x.LinkedUserId);
            e.HasOne<UserEntity>()
                .WithMany()
                .HasForeignKey(x => x.LinkedUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ManagedContactIdentityLinkEntity>(e =>
        {
            e.ToTable("ManagedContactIdentityLinks");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.ManagedContactId).HasMaxLength(64);
            e.Property(x => x.Provider).HasMaxLength(32);
            e.Property(x => x.ExternalObjectId).HasMaxLength(64);
            e.Property(x => x.ExternalPrincipalName).HasMaxLength(512);
            e.Property(x => x.ExternalGroupObjectId).HasMaxLength(64);
            e.Property(x => x.LinkStatus).HasMaxLength(32);
            e.HasIndex(x => x.ManagedContactId);
            e.HasIndex(x => new { x.Provider, x.ExternalObjectId }).IsUnique();
            e.HasOne<ManagedContactEntity>()
                .WithMany()
                .HasForeignKey(x => x.ManagedContactId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ManagedContactGroupEntity>(e =>
        {
            e.ToTable("ManagedContactGroups");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DisplayName).HasMaxLength(256);
            e.Property(x => x.Source).HasMaxLength(32);
            e.Property(x => x.EntraGroupObjectId).HasMaxLength(64);
            e.HasIndex(x => x.EntraGroupObjectId).IsUnique();
        });

        modelBuilder.Entity<OperationGroupEntity>(e =>
        {
            e.ToTable("OperationGroups");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.RunId).HasMaxLength(64).IsRequired();
            e.Property(x => x.IntegrationId).HasMaxLength(64);
            e.Property(x => x.ModuleId).HasMaxLength(128).IsRequired();
            e.Property(x => x.ProcedureId).HasMaxLength(128);
            e.Property(x => x.OperationKind).HasMaxLength(64).IsRequired();
            e.Property(x => x.SourceLabel).HasMaxLength(256);
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.Property(x => x.SummaryJson).HasMaxLength(2048);
            // SQL Server: nvarchar(n) allows n <= 4000; use max for 4096 logical cap.
            e.Property(x => x.MetadataJson).HasMaxLength(4096).HasColumnType("nvarchar(max)");
            // CTX-2: copied from the owning OperationRun at group creation, immutable thereafter.
            // No FK, no backfill of pre-CTX-2 rows. OperationItems derive through this group rather
            // than carrying their own column (no query pattern justifies one; see ctx2-closure.md).
            e.Property(x => x.ResourceContextId).HasMaxLength(64);
            e.HasIndex(x => x.RunId);
            e.HasMany(x => x.Items)
                .WithOne(x => x.Group!)
                .HasForeignKey(x => x.OperationGroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OperationItemEntity>(e =>
        {
            e.ToTable("OperationItems");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.OperationGroupId).HasMaxLength(64).IsRequired();
            e.Property(x => x.RunId).HasMaxLength(64).IsRequired();
            e.Property(x => x.SubjectKey).HasMaxLength(256);
            e.Property(x => x.DisplayLabel).HasMaxLength(256);
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.Property(x => x.ErrorCode).HasMaxLength(64);
            e.Property(x => x.ErrorMessage).HasMaxLength(1024);
            e.Property(x => x.ChangeSummaryJson).HasMaxLength(2048);
            // SQL Server: nvarchar(n) allows n <= 4000; use max for 4096 logical cap.
            e.Property(x => x.MetadataJson).HasMaxLength(4096).HasColumnType("nvarchar(max)");
            e.Property(x => x.SharedRecordType).HasMaxLength(64);
            e.Property(x => x.SharedBusinessKey).HasMaxLength(256);
            e.HasIndex(x => x.RunId);
            e.HasIndex(x => new { x.RunId, x.Status });
            e.HasIndex(x => new { x.OperationGroupId, x.Sequence });
            // BDS-6 — cross-run activity by SubjectKey (demo customer business key).
            e.HasIndex(x => x.SubjectKey);
            // SDK-7 — cross-integration shared-record lookup.
            e.HasIndex(x => new { x.SharedRecordType, x.SharedBusinessKey, x.CompletedAtUtc })
                .HasDatabaseName("IX_OperationItems_SharedRecordType_SharedBusinessKey_CompletedAtUtc");
            e.HasMany(x => x.RetryAttempts)
                .WithOne(x => x.Item!)
                .HasForeignKey(x => x.OperationItemId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.AttentionAcknowledgements)
                .WithOne(x => x.Item!)
                .HasForeignKey(x => x.OperationItemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OperationItemRetryAttemptEntity>(e =>
        {
            e.ToTable("OperationItemRetryAttempts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.OperationItemId).HasMaxLength(64).IsRequired();
            e.Property(x => x.RunId).HasMaxLength(64).IsRequired();
            e.Property(x => x.OperationGroupId).HasMaxLength(64).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            e.Property(x => x.RequestedByActorId).HasMaxLength(128);
            e.Property(x => x.Reason).HasMaxLength(512);
            e.Property(x => x.Status).HasMaxLength(32).IsRequired();
            e.Property(x => x.ChildRunId).HasMaxLength(64);
            e.Property(x => x.ChildOperationGroupId).HasMaxLength(64);
            e.Property(x => x.ChildOperationItemId).HasMaxLength(64);
            e.Property(x => x.ErrorCode).HasMaxLength(64);
            e.Property(x => x.ErrorMessage).HasMaxLength(1024);
            e.HasIndex(x => new { x.OperationItemId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.OperationItemId, x.AttemptIndex }).IsUnique();
            e.HasIndex(x => x.ChildRunId);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.RunId);
        });

        modelBuilder.Entity<OperationItemAttentionAcknowledgementEntity>(e =>
        {
            e.ToTable("OperationItemAttentionAcknowledgements");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.OperationItemId).HasMaxLength(64).IsRequired();
            e.Property(x => x.RunId).HasMaxLength(64).IsRequired();
            e.Property(x => x.OperationGroupId).HasMaxLength(64).IsRequired();
            e.Property(x => x.Disposition).HasMaxLength(64).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(512);
            e.Property(x => x.AcknowledgedByUserId).HasMaxLength(128).IsRequired();
            e.Property(x => x.ReopenedByUserId).HasMaxLength(128);
            e.HasIndex(x => x.OperationItemId)
                .IsUnique()
                .HasFilter("[ReopenedAtUtc] IS NULL")
                .HasDatabaseName("IX_OperationItemAttentionAcknowledgements_OperationItemId_Active");
            e.HasIndex(x => x.RunId);
            e.HasIndex(x => x.OperationGroupId);
            e.HasIndex(x => x.AcknowledgedAtUtc);
        });
    }
}
