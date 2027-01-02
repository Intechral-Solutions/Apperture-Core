using Apperture.Shared.Kernel.Inputs;
using Apperture.UnitTests.Governance;
using System.Text.Json;
using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Audit;
using Apperture.Core.Application.Connector;
using Apperture.Core.Application.ResourceContexts;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Connector;
using Apperture.Core.Domain.Governance;
using Apperture.Core.Domain.ResourceContexts;
using Apperture.Core.Security.Secrets.Abstractions;
using Apperture.Core.Security.Secrets.Models;
using Apperture.Persistence.SqlServer;
using Apperture.Shared.Kernel;
using Apperture.UnitTests.Audit;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace Apperture.UnitTests.ControlPlane;

/// <summary>
/// Connection lifecycle audit (AUD-1.4 slice 5). Create, update (including secret rotation) and retire are audited units: each
/// stages exactly one primary row, carries the owning ResourceContext of the connection as locked, names fields and never values,
/// and never carries a secret value, a secret reference, a config value or remote text. Verification probes first and then records
/// what the verifier answered in a unit of its own. The transactional guarantees are proven against SQL Server in
/// <c>ConnectionLifecycleSqlServerTests</c> and <c>ConnectionVerifyBrowseSqlServerTests</c>.
/// </summary>
public sealed class ConnectionLifecycleAuditTests : IAsyncDisposable
{
    private const string HostValue = "db.internal.example";
    private const string SecretValue = "hunter2-s3cret-value";
    private const string RemoteSummary = "remote said: token=abc123 for db.internal.example";
    private static readonly ConnectorDefinitionId Sql = new("Apperture.Platform.Sql");
    private static readonly string SecretRefGuid = Guid.NewGuid().ToString("D");

    private readonly RecordingAuditEventWriter _events = new();
    private readonly FailingSaveInterceptor _failSaves = new();
    private readonly AppertureDbContext _db;
    private readonly RecordingAuditedUnitOfWork _unit = new();
    private readonly Mock<IAuthorizationEvaluationService> _auth = new();
    private readonly Mock<IConnectionVerificationService> _verification = new();
    private readonly Mock<ISecretStore> _secretStore = new();
    private readonly Mock<IPrincipalContext> _principal = new();
    private readonly Mock<IConnectorDefinitionRegistry> _registry = new();
    private readonly ConnectionManagementService _sut;
    private readonly SqlConnectionRepository _repository;

    public ConnectionLifecycleAuditTests()
    {
        _db = new AppertureDbContext(
            new DbContextOptionsBuilder<AppertureDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .AddInterceptors(_failSaves)
                .Options);
        foreach (var (id, kind, reserved) in new[]
                 {
                     (ResourceContextIds.SharedValue, ResourceContextKinds.Shared, true),
                     ("app-a", ResourceContextKinds.Application, false)
                 })
        {
            _db.ResourceContexts.Add(new ResourceContextEntity
            {
                Id = id, Name = id, Slug = id, Kind = kind, State = ResourceContextStates.Active,
                IsReserved = reserved, CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch
            });
        }
        _db.SaveChanges();

        var actor = new Mock<IActor>();
        actor.SetupGet(a => a.Id).Returns(new ActorId("user:auditor"));
        _principal.Setup(p => p.GetCurrentActorAsync(It.IsAny<CancellationToken>())).ReturnsAsync(actor.Object);
        _auth.Setup(a => a.EvaluateAsync(It.IsAny<AuthorizationEvaluationContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var definition = new ConnectorDefinition(Sql, "Platform SQL", null, new Dictionary<string, string> { ["Host"] = "string" })
        {
            ConnectionFields =
            [
                new ConnectionFieldDescriptor("Host", "Server", false),
                new ConnectionFieldDescriptor("Database", "Database", false),
                new ConnectionFieldDescriptor("Encrypt", "Encrypt", false) { Type = InputType.YesNo },
                new ConnectionFieldDescriptor("Port", "Port", false) { Type = InputType.WholeNumber, Min = 1L, Max = 65535L },
                new ConnectionFieldDescriptor("Password", "Password", true),
                new ConnectionFieldDescriptor("Token", "Token", true)
            ],
            Capabilities = ConnectorCapabilities.SupportsConnectionVerification
        };
        _registry.Setup(r => r.Get(Sql)).Returns(definition);

        _verification.Setup(v => v.VerifyAsync(It.IsAny<Connection>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConnectionVerificationResult(ConnectionVerificationStatus.Success, DateTimeOffset.UtcNow, RemoteSummary));

        _repository = new SqlConnectionRepository(_db);
        _sut = NewService(_unit);
    }

    private ConnectionManagementService NewService(IAuditedUnitOfWork? unit) =>
        new(
            _principal.Object,
            TestEnforcer.Over(_principal.Object, _auth.Object, _events),
            _repository,
            _registry.Object,
            _verification.Object,
            new ConnectionSecretMaterialProvisioner(_secretStore.Object),
            new ResourceContextService(new SqlResourceContextRepository(_db), TimeProvider.System),
            _db,
            new SqlResourceOwnershipMutationGate(_db),
            unit,
            _events);

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    /// <summary>
    /// A connection that already holds a credential. A reference cannot be supplied on create (the identity is minted by the
    /// service, so no secret can already be owned by it), so the connection is created plainly and the reference to the secret it
    /// owns is attached the way a stored credential is: directly on the row, with the secret in the store under the connection's
    /// own name.
    /// </summary>
    private async ValueTask<Connection> CreateAsync(string? contextId = "app-a")
    {
        var created = await _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql,
            "Warehouse",
            new Dictionary<string, string> { ["Host"] = HostValue },
            new Dictionary<string, string>(),
            ResourceContextId: contextId is null ? null : new ResourceContextId(contextId)));
        StoreHas(Guid.Parse(SecretRefGuid), $"connection:{created.Id.Value}:Password");
        var holding = created with { SecretRefs = new Dictionary<string, string> { ["Password"] = SecretRefGuid } };
        await _repository.UpdateAsync(holding);
        return holding;
    }

    private void StoreHas(Guid id, string name, string provider = "platform-connection") =>
        _secretStore.Setup(s => s.GetAsync(new SecretId(id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SecretDescriptor(new SecretId(id), name, provider, SecretMaterialType.OpaqueString, "v1", SecretState.Active, DateTimeOffset.UtcNow));

    private string Everything() =>
        JsonSerializer.Serialize(_unit.Staged.Select(e => new { e.Action, e.Target, e.OutcomeCode, e.Fields, e.Related }));

    // Create ----------------------------------------------------------------------------------------

    [Fact]
    public async Task A_creation_stages_exactly_one_created_row_for_the_connection_in_its_context()
    {
        var created = await CreateAsync();

        _unit.Actions.Should().Equal(AuditActionNames.ConnectionCreated);
        var evt = _unit.Single(AuditActionNames.ConnectionCreated);
        evt.Target.Should().Be(new AuditTarget(AuditTargetTypes.Connection, created.Id.Value));
        evt.OutcomeCode.Should().Be(AuditOutcomeCodes.Succeeded);
        evt.Related.ResourceContextId.Should().Be("app-a");
        evt.Fields.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["name"] = "Warehouse",
            ["connectorId"] = Sql.Value,
            ["fieldsStored"] = 0,
        });
    }

    [Fact]
    public async Task A_connection_created_without_a_context_is_recorded_in_shared()
    {
        await CreateAsync(contextId: null);

        _unit.Single(AuditActionNames.ConnectionCreated).Related.ResourceContextId.Should().Be(ResourceContextIds.SharedValue);
    }

    [Fact]
    public async Task Creating_with_secret_values_stages_the_created_row_and_a_stored_row_per_field_but_no_value_or_reference()
    {
        var minted = Guid.NewGuid();
        _secretStore.Setup(s => s.CreateAsync(It.IsAny<SecretCreateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SecretDescriptor(new SecretId(minted), "n", "p", SecretMaterialType.OpaqueString, "v1", SecretState.Active, DateTimeOffset.UtcNow));
        _secretStore.Setup(s => s.AddVersionAsync(It.IsAny<SecretId>(), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>())).ReturnsAsync("v1");

        var created = await _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse",
            new Dictionary<string, string> { ["Host"] = HostValue },
            new Dictionary<string, string>(),
            SecretValues: new Dictionary<string, string> { ["Password"] = SecretValue }));

        created.SecretRefs["Password"].Should().Be(minted.ToString("D"), "precondition: a reference really was minted");
        _unit.Actions.Should().Equal(AuditActionNames.ConnectionCreated, AuditActionNames.ConnectionSecretStored);
        _unit.Single(AuditActionNames.ConnectionCreated).Fields["fieldsStored"].Should().Be(1);
        _unit.Single(AuditActionNames.ConnectionSecretStored).Fields.Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["fieldKey"] = "Password", ["change"] = "created" });
        Everything().Should().NotContain(SecretValue).And.NotContain(minted.ToString("D")).And.NotContain(minted.ToString("N"));
    }

    [Fact]
    public async Task A_creation_whose_material_check_fails_stages_nothing_and_stores_nothing()
    {
        var act = () => _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string>(), new Dictionary<string, string>())).AsTask();

        await act.Should().ThrowAsync<InvalidOperationException>("the required host is missing");
        _unit.Actions.Should().BeEmpty();
        (await _db.Connections.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("Encrypt", "perhaps")]
    [InlineData("Port", "70000")]
    public async Task A_value_that_is_not_of_the_kind_its_field_holds_is_refused_on_create_and_on_change(string field, string value)
    {
        var create = () => _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue, [field] = value }, new Dictionary<string, string>())).AsTask();
        await create.Should().ThrowAsync<InvalidConnectionRequestException>();
        (await _db.Connections.CountAsync()).Should().Be(0);

        var created = await CreateAsync();
        var update = () => _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string> { ["Host"] = HostValue, [field] = value }, null)).AsTask();
        await update.Should().ThrowAsync<InvalidConnectionRequestException>();
    }

    /// <summary>The connector would read "2222.0" as no port at all, and quietly use its default.</summary>
    [Theory]
    [InlineData("Port", " 2222.0 ", "2222")]
    [InlineData("Encrypt", "True", "true")]
    [InlineData("Encrypt", "0", "false")]
    [InlineData("Database", " Ops ", " Ops ")]
    public async Task A_value_is_stored_the_way_the_connector_reads_it(string field, string given, string stored)
    {
        var created = await _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue, [field] = given }, new Dictionary<string, string>()));

        created.Config[field].Should().Be(stored);
    }

    [Theory]
    [InlineData("True")]
    [InlineData("1")]
    public async Task The_same_value_written_another_way_is_no_change(string older)
    {
        var created = await CreateAsync();
        await _repository.UpdateAsync(created with { Config = new Dictionary<string, string> { ["Host"] = HostValue, ["Encrypt"] = older } });
        _unit.Operations.Clear();

        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            "Renamed", new Dictionary<string, string> { ["Host"] = HostValue, ["Encrypt"] = "true" }, null));

        _unit.Single(AuditActionNames.ConnectionUpdated).Fields.Should().NotContainKey("configChanged");
    }

    /// <summary>The connector reads "2222.0" as no port and uses 22, so writing 2222 changes where it connects.</summary>
    [Fact]
    public async Task Correcting_a_value_that_the_connector_misread_is_a_change()
    {
        var created = await CreateAsync();
        await _repository.UpdateAsync(created with { Config = new Dictionary<string, string> { ["Host"] = HostValue, ["Port"] = "2222.0" } });

        var renamed = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest("Renamed", null, null));
        renamed.Config["Port"].Should().Be("2222.0", "a new name leaves the rest alone");
        _unit.Operations.Clear();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string> { ["Host"] = HostValue, ["Port"] = "2222" }, null));

        updated.Config["Port"].Should().Be("2222");
        _unit.Single(AuditActionNames.ConnectionUpdated).Fields["configChanged"].Should().BeEquivalentTo(new[] { "Port" });
    }

    [Fact]
    public async Task A_value_that_is_null_counts_as_not_given()
    {
        var created = await _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue, ["Encrypt"] = null! }, new Dictionary<string, string>()));

        created.Config.Should().NotContainKey("Encrypt");
    }

    /// <summary>A connection saved before its fields had kinds must stay editable.</summary>
    [Fact]
    public async Task A_stored_value_that_no_longer_fits_does_not_stop_another_change()
    {
        var created = await CreateAsync();
        var older = new Dictionary<string, string> { ["Host"] = HostValue, ["Encrypt"] = "perhaps" };
        await _repository.UpdateAsync(created with { Config = older });

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string>(older) { ["Database"] = "Ops" }, null));

        updated.Config["Database"].Should().Be("Ops");
    }

    // Update and rotation ---------------------------------------------------------------------------

    [Fact]
    public async Task A_name_and_config_update_stages_one_updated_row_naming_fields_and_not_values()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            "Warehouse renamed", new Dictionary<string, string> { ["Host"] = HostValue, ["Database"] = "Ops" }, null));

        updated.Name.Should().Be("Warehouse renamed");
        _unit.Actions.Should().Equal(AuditActionNames.ConnectionUpdated);
        var evt = _unit.Single(AuditActionNames.ConnectionUpdated);
        evt.Fields["nameChanged"].Should().Be(true);
        evt.Fields["configChanged"].Should().BeEquivalentTo(new[] { "Database" });
        evt.Fields.Should().NotContainKey("rotated");
        evt.Fields["name"].Should().Be("Warehouse renamed", "the name snapshot is the new name");
        Everything().Should().NotContain(HostValue).And.NotContain("Ops");
    }

    [Fact]
    public async Task A_secret_rotation_stages_one_rotated_row_counting_the_field_and_a_stored_row_naming_it()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        _unit.Actions.Should().Equal(AuditActionNames.ConnectionSecretRotated, AuditActionNames.ConnectionSecretStored);
        _unit.Single(AuditActionNames.ConnectionSecretRotated).Fields.Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["connectorId"] = Sql.Value, ["fieldsRotated"] = 1 });
        _unit.Single(AuditActionNames.ConnectionSecretStored).Fields.Should().BeEquivalentTo(
            new Dictionary<string, object?> { ["fieldKey"] = "Password", ["change"] = "replaced" },
            "the field already named a secret, so the material became a new version of it");
        Everything().Should().NotContain(SecretValue).And.NotContain(SecretRefGuid);
    }

    [Fact]
    public async Task Material_for_a_field_that_named_no_secret_is_stored_as_a_new_secret_and_recorded_as_created()
    {
        var created = await _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue }, new Dictionary<string, string>()));
        _unit.Operations.Clear();
        var minted = Guid.NewGuid();
        _secretStore.Setup(s => s.CreateAsync(It.IsAny<SecretCreateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SecretDescriptor(new SecretId(minted), "n", "p", SecretMaterialType.OpaqueString, "v1", SecretState.Active, DateTimeOffset.UtcNow));
        _secretStore.Setup(s => s.AddVersionAsync(It.IsAny<SecretId>(), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>())).ReturnsAsync("v1");

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        updated.SecretRefs["Password"].Should().Be(minted.ToString("D"));
        _unit.Actions.Should().Equal(AuditActionNames.ConnectionSecretRotated, AuditActionNames.ConnectionSecretStored);
        _unit.Single(AuditActionNames.ConnectionSecretStored).Fields["change"].Should().Be("created");
        Everything().Should().NotContain(minted.ToString("D")).And.NotContain(SecretValue);
    }

    [Fact]
    public async Task Blank_secret_values_are_skipped_so_the_update_is_not_a_rotation()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            "Renamed", null, new Dictionary<string, string> { ["Password"] = "   " }));

        _unit.Actions.Should().Equal(AuditActionNames.ConnectionUpdated);
        _unit.Single(AuditActionNames.ConnectionUpdated).Fields.Should().NotContainKey("rotated");
    }

    /// <summary>Makes the store mint one new secret (with one version) and returns its id, recording what it was asked to create.</summary>
    private Guid StoreWillMint(List<SecretCreateRequest>? requests = null)
    {
        var minted = Guid.NewGuid();
        _secretStore.Setup(s => s.CreateAsync(It.IsAny<SecretCreateRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SecretCreateRequest, CancellationToken>((r, _) => requests?.Add(r))
            .ReturnsAsync(new SecretDescriptor(new SecretId(minted), "n", "p", SecretMaterialType.OpaqueString, "v1", SecretState.Active, DateTimeOffset.UtcNow));
        _secretStore.Setup(s => s.AddVersionAsync(It.IsAny<SecretId>(), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>())).ReturnsAsync("v1");
        return minted;
    }

    [Fact]
    public async Task Repointing_a_poisoned_field_to_a_new_secret_is_a_rotation_without_recording_either_reference()
    {
        var poisoned = await PoisonedAsync();
        var minted = StoreWillMint();

        await _sut.UpdateConnectionAsync(poisoned.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        _unit.Actions.Should().Equal(AuditActionNames.ConnectionSecretRotated, AuditActionNames.ConnectionSecretStored);
        _unit.Single(AuditActionNames.ConnectionSecretRotated).Fields["fieldsRotated"].Should().Be(1);
        Everything().Should().NotContain(Foreign).And.NotContain(minted.ToString("D")).And.NotContain(SecretValue);
    }

    [Fact]
    public async Task Clearing_a_secret_field_is_recorded_as_a_secret_change_and_removes_only_the_reference()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: ["Password"]));

        _unit.Actions.Should().Equal(AuditActionNames.ConnectionSecretRotated);
        _unit.Single(AuditActionNames.ConnectionSecretRotated).Fields["fieldsRotated"].Should().Be(1);
        updated.SecretRefs.Should().NotContainKey("Password");
        (await StoredRefsAsync(created.Id)).Should().BeEmpty();
        _secretStore.Invocations.Should().NotContain(i => i.Method.Name != nameof(ISecretStore.GetAsync), "the secret the reference named is not disabled, revoked or changed");
        Everything().Should().NotContain(SecretRefGuid);
    }

    [Fact]
    public async Task An_update_that_changes_nothing_declares_a_no_op_and_records_nothing()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        var same = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue }));
        var empty = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(null, null, null));

        _unit.Actions.Should().BeEmpty();
        _unit.Operations.Should().HaveCount(2).And.OnlyContain(o => o.NoOp);
        same.Name.Should().Be("Warehouse");
        empty.Id.Should().Be(created.Id);
        _secretStore.Invocations.Should().BeEmpty("no material was supplied, so the store was never touched");
    }

    [Fact]
    public async Task An_update_authorizes_again_against_the_locked_connection_and_a_refusal_there_changes_nothing()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        _secretStore.Invocations.Clear();
        _auth.SetupSequence(a => a.EvaluateAsync(It.IsAny<AuthorizationEvaluationContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true)   // the early check
            .ReturnsAsync(false); // the check against the locked row (for example after an ownership move)

        var act = () => _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            "Renamed", null, new Dictionary<string, string> { ["Password"] = SecretValue })).AsTask();

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        _unit.Actions.Should().BeEmpty();
        _secretStore.Invocations.Should().BeEmpty("the credential is not touched before the locked-row decision");
        _db.ChangeTracker.Clear();
        (await _repository.GetByIdAsync(created.Id))!.Name.Should().Be("Warehouse");
    }

    [Fact]
    public async Task A_rotation_that_then_fails_validation_stages_nothing_and_the_failure_is_the_validation_error()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        // Replacing the config with an empty one drops the required host: caught by the material check, after the material was
        // handed to the store. The store joins the unit's transaction, so nothing of it outlives the failed attempt.
        var act = async () => await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string>(),
            new Dictionary<string, string> { ["Password"] = SecretValue }));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Host*");
        _unit.Actions.Should().BeEmpty("a failed attempt commits no row, and the rotation is not recorded as having happened");
    }

    [Fact]
    public async Task A_save_that_fails_does_not_leave_the_update_tracked_for_a_later_save_to_commit()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        _failSaves.Fail = true;

        var act = async () => await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            "Renamed", null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        await act.Should().ThrowAsync<InvalidOperationException>("the simulated save failure");
        _unit.Actions.Should().BeEmpty();

        _failSaves.Fail = false;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        (await _repository.GetByIdAsync(created.Id))!.Name.Should().Be("Warehouse");
    }

    [Fact]
    public async Task An_invalid_update_that_touches_no_secret_stages_nothing()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        var act = async () => await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string> { ["Unknown"] = "x" }, null));

        await act.Should().ThrowAsync<InvalidOperationException>();
        _unit.Actions.Should().BeEmpty();
        _unit.Operations.Should().BeEmpty("a request invalid on its own never opens a unit");
    }

    // Retire ----------------------------------------------------------------------------------------

    [Fact]
    public async Task A_retirement_stages_one_retired_row_and_a_second_retirement_records_nothing()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        await _sut.RetireConnectionAsync(created.Id);
        await _sut.RetireConnectionAsync(created.Id);

        _unit.Actions.Should().Equal(AuditActionNames.ConnectionRetired);
        _unit.Operations.Should().HaveCount(2);
        _unit.Operations[1].NoOp.Should().BeTrue("retiring a retired connection changes nothing");
        _db.ChangeTracker.Clear();
        (await _repository.GetByIdAsync(created.Id))!.State.Should().Be(ConnectionState.Retired);
    }

    // Context and authorization ---------------------------------------------------------------------

    [Fact]
    public async Task The_context_comes_from_the_locked_connection_and_follows_a_move()
    {
        var created = await CreateAsync("app-a");
        _unit.Single(AuditActionNames.ConnectionCreated).Related.ResourceContextId.Should().Be("app-a");

        await _repository.SetResourceContextIdAsync(created.Id, ResourceContextIds.Shared);
        _unit.Operations.Clear();
        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest("Renamed", null, null));
        await _sut.RetireConnectionAsync(created.Id);

        _unit.Staged.Should().HaveCount(2).And.OnlyContain(e => e.Related.ResourceContextId == ResourceContextIds.SharedValue);
    }

    /// <summary>The first check passes and the one against the locked row does not: the connection moved, or a grant was removed, in between.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_change_refused_against_the_locked_row_changes_nothing_and_is_recorded_once(bool update)
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        _auth.SetupSequence(a => a.EvaluateAsync(It.IsAny<AuthorizationEvaluationContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(true).ReturnsAsync(false);

        await FluentActions.Awaiting(() => update
                ? _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest("Renamed", null, null)).AsTask()
                : _sut.RetireConnectionAsync(created.Id).AsTask())
            .Should().ThrowAsync<UnauthorizedAccessException>();

        _unit.Operations.Should().ContainSingle().Which.Completed.Should().BeFalse();
        _unit.Operations[0].Staged.Should().BeEmpty();
        var stored = await _repository.GetByIdAsync(created.Id);
        (stored!.Name, stored.State).Should().Be((created.Name, ConnectionState.Active));
        var denied = _events.Written.Should().ContainSingle().Subject.Event;
        denied.Action.Should().Be("governance.authorization.denied");
        denied.Fields["permission"].Should().Be(update ? "connection.update@Connection:instance" : "connection.delete@Connection:instance");
    }

    [Fact]
    public async Task Refused_connection_requests_are_recorded_once_each_and_a_refused_read_is_not()
    {
        var created = await CreateAsync();
        _auth.Setup(a => a.EvaluateAsync(It.IsAny<AuthorizationEvaluationContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await FluentActions.Awaiting(() => _sut.GetConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => _sut.ListConnectionsAsync().AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => _sut.VerifyConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        _events.Written.Should().BeEmpty("connection.read is Standard, and it is what each of these was refused for");

        await FluentActions.Awaiting(() => _sut.RetireConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest("x", null, null)).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => CreateAsync().AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        _events.Written.Select(w => (string)w.Event.Fields["permission"]!).Should().Equal(
            "connection.delete@Connection:instance", "connection.update@Connection:instance", "connection.create@Connection:instance");
    }

    [Fact]
    public async Task A_caller_no_one_authenticated_is_refused_before_the_connection_is_looked_up()
    {
        _principal.Setup(p => p.GetCurrentActorAsync(It.IsAny<CancellationToken>())).ReturnsAsync((IActor?)null);
        var missing = new ConnectionId("does-not-exist");

        await FluentActions.Awaiting(() => _sut.GetConnectionAsync(missing).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => _sut.UpdateConnectionAsync(missing, new UpdateConnectionRequest("x", null, null)).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => _sut.RetireConnectionAsync(missing).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => _sut.VerifyConnectionAsync(missing).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        _events.Written.Should().HaveCount(2).And.OnlyContain(w => w.Actor == AuditActor.Anonymous && (string)w.Event.Fields["reason"]! == "not_authenticated");
    }

    [Fact]
    public async Task A_denied_operation_stages_no_row_and_opens_no_unit()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        _auth.Setup(a => a.EvaluateAsync(It.IsAny<AuthorizationEvaluationContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await FluentActions.Awaiting(() => _sut.RetireConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest("x", null, null)).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => _sut.VerifyConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Awaiting(() => CreateAsync().AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();

        _unit.Operations.Should().BeEmpty("nothing happened, so nothing is recorded as having happened");
    }

    [Fact]
    public async Task A_missing_connection_is_a_not_found_that_records_nothing()
    {
        var missing = new ConnectionId("missing");

        await FluentActions.Awaiting(() => _sut.UpdateConnectionAsync(missing, new UpdateConnectionRequest("x", null, null)).AsTask())
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*not found*");
        await FluentActions.Awaiting(() => _sut.RetireConnectionAsync(missing).AsTask())
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*not found*");

        _unit.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task Every_converted_mutation_refuses_to_run_without_the_audited_unit()
    {
        var created = await CreateAsync();
        var noUnit = NewService(null);

        await FluentActions.Awaiting(() => noUnit.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest("x", null, null)).AsTask())
            .Should().ThrowAsync<AuditInvariantException>();
        await FluentActions.Awaiting(() => noUnit.RetireConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<AuditInvariantException>();
        await FluentActions.Awaiting(() => noUnit.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Other", new Dictionary<string, string> { ["Host"] = HostValue }, new Dictionary<string, string>())).AsTask())
            .Should().ThrowAsync<AuditInvariantException>();
        (await _db.Connections.CountAsync()).Should().Be(1, "nothing was changed unaudited");
    }

    // Ambiguous commits -----------------------------------------------------------------------------

    [Fact]
    public async Task A_lost_acknowledgement_returns_the_committed_connection_and_runs_the_attempt_once()
    {
        _unit.Acknowledgement = RecordingAuditedUnitOfWork.CommitAcknowledgement.Lost;

        var created = await CreateAsync();

        created.Name.Should().Be("Warehouse");
        _unit.Operations.Should().ContainSingle();
        (await _db.Connections.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task An_unknown_outcome_is_reported_as_unknown()
    {
        var created = await CreateAsync();
        _unit.Acknowledgement = RecordingAuditedUnitOfWork.CommitAcknowledgement.Unknown;

        await FluentActions.Awaiting(() => _sut.RetireConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<AuditOutcomeUnknownException>();
    }

    // Secret reference ownership ----------------------------------------------------------------------
    //
    // A reference names a secret this connection may attach or rotate only if the store holds it under provider
    // platform-connection with exactly the name connection:{id}:{field}. A parseable GUID is not proof, and neither is a
    // reference already on the row.

    private static readonly Guid ForeignRef = Guid.NewGuid();

    private static string Foreign => ForeignRef.ToString("D");

    private void ForeignSecretExists() => StoreHas(ForeignRef, "connection:someone-else-000000000:Password");

    /// <summary>A connection whose row already names a secret that belongs to another connection (a row written before the rule existed).</summary>
    private async Task<Connection> PoisonedAsync()
    {
        var created = await CreateAsync();
        ForeignSecretExists();
        var poisoned = created with { SecretRefs = new Dictionary<string, string> { ["Password"] = Foreign } };
        await _repository.UpdateAsync(poisoned);
        _unit.Operations.Clear();
        return poisoned;
    }

    private void NothingWasStored()
    {
        _secretStore.Verify(s => s.CreateAsync(It.IsAny<SecretCreateRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _secretStore.Verify(s => s.AddVersionAsync(It.IsAny<SecretId>(), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Never);
        _secretStore.Verify(s => s.ActivateVersionAsync(It.IsAny<SecretId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private async Task<Dictionary<string, string>> StoredRefsAsync(ConnectionId id) =>
        new((await _repository.GetByIdAsync(id))!.SecretRefs);

    private static void MessageRevealsNothing(Exception ex)
    {
        ex.Should().BeOfType<InvalidConnectionRequestException>("a refusal the caller can fix is a 400, not a missing connection");
        ex.Message.Should().Contain("does not name a secret owned by this connection field");
        ex.Message.Should().NotContain(ForeignRef.ToString("D")).And.NotContain(ForeignRef.ToString("N")).And.NotContain(SecretValue)
            .And.NotContain("someone-else", "the message must not say whose secret it is");
    }

    [Fact]
    public async Task A_creation_that_names_another_connections_secret_is_refused_and_stores_nothing()
    {
        ForeignSecretExists();

        var act = () => _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue }, new Dictionary<string, string> { ["Password"] = Foreign })).AsTask();

        MessageRevealsNothing((await act.Should().ThrowAsync<InvalidOperationException>()).Which);
        _unit.Actions.Should().BeEmpty();
        (await _db.Connections.CountAsync()).Should().Be(0);
        NothingWasStored();
    }

    [Fact]
    public async Task A_creation_that_names_a_secret_that_does_not_exist_is_refused()
    {
        var act = () => _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue }, new Dictionary<string, string> { ["Password"] = Guid.NewGuid().ToString("D") })).AsTask();

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*does not name a secret owned by this connection field*");
        (await _db.Connections.CountAsync()).Should().Be(0);
        NothingWasStored();
    }

    [Fact]
    public async Task A_creation_that_names_another_connections_secret_and_supplies_material_for_the_same_field_is_refused()
    {
        ForeignSecretExists();

        var act = () => _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue }, new Dictionary<string, string> { ["Password"] = Foreign },
            SecretValues: new Dictionary<string, string> { ["Password"] = SecretValue })).AsTask();

        MessageRevealsNothing((await act.Should().ThrowAsync<InvalidOperationException>()).Which);
        (await _db.Connections.CountAsync()).Should().Be(0);
        NothingWasStored();
    }

    [Fact]
    public void The_update_request_has_no_member_that_can_name_a_secret_reference()
    {
        // A client can neither read a reference (responses say only whether a field is configured) nor write one: the only ways to
        // change a secret field are a value for a declared field and clearing a stored key.
        typeof(UpdateConnectionRequest).GetProperties().Select(p => p.Name)
            .Should().BeEquivalentTo(nameof(UpdateConnectionRequest.Name), nameof(UpdateConnectionRequest.Config),
                nameof(UpdateConnectionRequest.SecretValues), nameof(UpdateConnectionRequest.ClearSecretFields));
    }

    [Fact]
    public async Task A_value_for_a_field_whose_reference_belongs_to_another_connection_creates_a_new_owned_secret_and_leaves_the_other_one_alone()
    {
        var poisoned = await PoisonedAsync();
        var requests = new List<SecretCreateRequest>();
        var minted = StoreWillMint(requests);

        var updated = await _sut.UpdateConnectionAsync(poisoned.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        updated.SecretRefs["Password"].Should().Be(minted.ToString("D"), "the field now names a secret created for this connection");
        requests.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new SecretCreateRequest($"connection:{poisoned.Id.Value}:Password", "platform-connection", SecretMaterialType.OpaqueString));
        _secretStore.Verify(s => s.AddVersionAsync(new SecretId(ForeignRef), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Never);
        _secretStore.Verify(s => s.ActivateVersionAsync(new SecretId(ForeignRef), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _secretStore.Verify(s => s.DisableAsync(It.IsAny<SecretId>(), It.IsAny<CancellationToken>()), Times.Never);
        _secretStore.Verify(s => s.RevokeVersionAsync(It.IsAny<SecretId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _unit.Single(AuditActionNames.ConnectionSecretStored).Fields["change"].Should().Be("created");
    }

    [Fact]
    public async Task Only_the_descriptor_of_the_foreign_secret_is_looked_at_never_its_versions_or_material()
    {
        var poisoned = await PoisonedAsync();
        StoreWillMint();

        await _sut.UpdateConnectionAsync(poisoned.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        _secretStore.Invocations
            .Where(i => i.Arguments.OfType<SecretId>().Any(id => id.Value == ForeignRef))
            .Select(i => i.Method.Name)
            .Should().OnlyContain(name => name == nameof(ISecretStore.GetAsync), "the repair learns that the secret is not the field's own and does nothing else with it");
    }

    [Fact]
    public async Task One_poisoned_field_among_several_is_repaired_while_the_connections_own_field_is_rotated_in_the_same_unit()
    {
        // Password is the connection's own secret; Token's stored reference is foreign.
        var created = await CreateAsync();
        ForeignSecretExists();
        var withBoth = created with { SecretRefs = new Dictionary<string, string> { ["Password"] = SecretRefGuid, ["Token"] = Foreign } };
        await _repository.UpdateAsync(withBoth);
        _unit.Operations.Clear();
        var requests = new List<SecretCreateRequest>();
        var minted = StoreWillMint(requests);

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue, ["Token"] = SecretValue }));

        updated.SecretRefs["Password"].Should().Be(SecretRefGuid, "an owned field is rotated in place");
        updated.SecretRefs["Token"].Should().Be(minted.ToString("D"));
        _secretStore.Verify(s => s.AddVersionAsync(new SecretId(Guid.Parse(SecretRefGuid)), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Once);
        _secretStore.Verify(s => s.AddVersionAsync(new SecretId(ForeignRef), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Never);
        requests.Should().ContainSingle().Which.Name.Should().Be($"connection:{created.Id.Value}:Token");
        _unit.Actions.Should().Equal(
            AuditActionNames.ConnectionSecretRotated, AuditActionNames.ConnectionSecretStored, AuditActionNames.ConnectionSecretStored);
        _unit.Staged.Where(e => e.Action == AuditActionNames.ConnectionSecretStored).Select(e => (string)e.Fields["change"]!)
            .Should().BeEquivalentTo("replaced", "created");
    }

    [Fact]
    public async Task A_stored_reference_to_a_secret_that_does_not_exist_is_repaired_by_a_new_value_and_never_echoed()
    {
        var created = await CreateAsync();
        var dangling = Guid.NewGuid();
        await _repository.UpdateAsync(created with { SecretRefs = new Dictionary<string, string> { ["Password"] = dangling.ToString("D") } });
        _unit.Operations.Clear();
        var minted = StoreWillMint();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        updated.SecretRefs["Password"].Should().Be(minted.ToString("D"));
        _secretStore.Verify(s => s.AddVersionAsync(new SecretId(dangling), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Never);
        Everything().Should().NotContain(dangling.ToString("D"));
    }

    [Fact]
    public async Task A_stored_reference_that_is_not_a_secret_id_is_repaired_by_a_new_value()
    {
        var created = await CreateAsync();
        await _repository.UpdateAsync(created with { SecretRefs = new Dictionary<string, string> { ["Password"] = "not-a-guid" } });
        _unit.Operations.Clear();
        var minted = StoreWillMint();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        updated.SecretRefs["Password"].Should().Be(minted.ToString("D"));
    }

    [Fact]
    public async Task Blank_material_on_a_poisoned_row_is_a_no_op_that_never_touches_the_store()
    {
        var poisoned = await PoisonedAsync();

        var same = await _sut.UpdateConnectionAsync(poisoned.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = "   " }));

        same.SecretRefs["Password"].Should().Be(Foreign);
        _unit.Operations.Should().ContainSingle().Which.NoOp.Should().BeTrue();
        _secretStore.Verify(s => s.GetAsync(It.IsAny<SecretId>(), It.IsAny<CancellationToken>()), Times.Never);
        NothingWasStored();
    }

    [Fact]
    public async Task A_config_change_on_a_row_that_names_a_foreign_secret_is_refused_so_the_credential_cannot_travel_to_a_new_destination()
    {
        var poisoned = await PoisonedAsync();

        var act = () => _sut.UpdateConnectionAsync(poisoned.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string> { ["Host"] = "attacker.example" }, null)).AsTask();

        MessageRevealsNothing((await act.Should().ThrowAsync<InvalidOperationException>()).Which);
        (await _repository.GetByIdAsync(poisoned.Id))!.Config["Host"].Should().Be(HostValue);
        _unit.Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task A_config_change_on_a_connection_that_owns_its_secret_is_not_affected()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string> { ["Host"] = "new-host.example" }, null));

        updated.Config["Host"].Should().Be("new-host.example");
        updated.SecretRefs["Password"].Should().Be(SecretRefGuid);
        NothingWasStored();
    }

    [Fact]
    public async Task A_metadata_only_update_of_a_row_that_already_names_a_foreign_secret_still_works_and_never_touches_the_secret()
    {
        var poisoned = await PoisonedAsync();

        var updated = await _sut.UpdateConnectionAsync(poisoned.Id, new UpdateConnectionRequest("Renamed"));

        updated.Name.Should().Be("Renamed");
        updated.SecretRefs["Password"].Should().Be(Foreign, "the reference is left exactly as stored; it is neither adopted nor repaired by a rename");
        NothingWasStored();
    }

    [Fact]
    public async Task A_poisoned_reference_is_repaired_by_a_value_in_the_same_request_with_no_reference_in_it()
    {
        var poisoned = await PoisonedAsync();
        var requests = new List<SecretCreateRequest>();
        var minted = StoreWillMint(requests);

        var updated = await _sut.UpdateConnectionAsync(poisoned.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        updated.SecretRefs["Password"].Should().Be(minted.ToString("D"), "the field now names a secret created for this connection");
        requests.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new SecretCreateRequest($"connection:{poisoned.Id.Value}:Password", "platform-connection", SecretMaterialType.OpaqueString));
        _secretStore.Verify(s => s.AddVersionAsync(new SecretId(ForeignRef), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Never);
        _unit.Single(AuditActionNames.ConnectionSecretStored).Fields["change"].Should().Be("created");
    }

    [Theory]
    [InlineData("platform-connection", "connection:{0}:Database", "a different field of the same connection")]
    [InlineData("platform-connection", "connection:{0}:password", "the field name in another case")]
    [InlineData("platform-connection", "Connection:{0}:Password", "the prefix in another case")]
    [InlineData("platform-connection", "connection:{0}:Password:extra", "a longer name")]
    [InlineData("platform-connection", "connection:other-connection-id00:Password", "another connection's same-named field")]
    [InlineData("platform-setting", "connection:{0}:Password", "the right name under another provider")]
    [InlineData("entra", "connection:{0}:Password", "the right name under another provider")]
    public async Task A_stored_reference_is_the_fields_own_only_if_provider_and_name_are_exactly_this_connections_field(string provider, string nameFormat, string why)
    {
        var created = await CreateAsync();
        var lookalike = Guid.NewGuid();
        StoreHas(lookalike, string.Format(nameFormat, created.Id.Value), provider);
        await _repository.UpdateAsync(created with { SecretRefs = new Dictionary<string, string> { ["Password"] = lookalike.ToString("D") } });
        _unit.Operations.Clear();
        var minted = StoreWillMint();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        updated.SecretRefs["Password"].Should().Be(minted.ToString("D"), why);
        _secretStore.Verify(s => s.AddVersionAsync(new SecretId(lookalike), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Never, why);
    }

    [Theory]
    [InlineData("N")]
    [InlineData("B")]
    [InlineData("P")]
    public async Task A_stored_reference_is_proved_by_the_secret_it_names_not_by_how_its_id_is_written(string format)
    {
        var created = await CreateAsync();
        ForeignSecretExists();
        await _repository.UpdateAsync(created with { SecretRefs = new Dictionary<string, string> { ["Password"] = ForeignRef.ToString(format).ToUpperInvariant() } });
        _unit.Operations.Clear();
        var minted = StoreWillMint();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        updated.SecretRefs["Password"].Should().Be(minted.ToString("D"));
        _secretStore.Verify(s => s.AddVersionAsync(new SecretId(ForeignRef), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // Clearing and the shape of the request -------------------------------------------------------------

    [Fact]
    public async Task An_undeclared_legacy_key_can_be_cleared_and_the_connection_stays_editable_until_then()
    {
        var created = await CreateAsync();
        await _repository.UpdateAsync(created with { SecretRefs = new Dictionary<string, string> { ["Password"] = SecretRefGuid, ["OldApiKey"] = Foreign } });
        _unit.Operations.Clear();

        var renamed = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest("Renamed"));
        renamed.SecretRefs.Keys.Should().BeEquivalentTo("Password", "OldApiKey");

        var cleared = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: ["OldApiKey"]));

        cleared.SecretRefs.Keys.Should().BeEquivalentTo("Password");
        _secretStore.Invocations.Should().NotContain(i => i.Arguments.OfType<SecretId>().Any(id => id.Value == ForeignRef), "the secret the legacy key named is never touched");
        _unit.Staged.Select(e => e.Action).Should().Contain(AuditActionNames.ConnectionSecretRotated);
    }

    [Fact]
    public async Task A_legacy_key_is_cleared_by_its_own_spelling_and_a_declared_field_by_any_casing()
    {
        var created = await CreateAsync();
        await _repository.UpdateAsync(created with { SecretRefs = new Dictionary<string, string> { ["Password"] = SecretRefGuid, ["legacyKey"] = Foreign } });

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: ["LEGACYKEY", " password "]));

        updated.SecretRefs.Should().BeEmpty();
    }

    [Fact]
    public async Task Clearing_a_field_that_holds_nothing_is_a_no_op_and_clearing_twice_is_the_same_request()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: ["Token"]));
        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: ["Password"]));
        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: ["Password"]));

        _unit.Operations.Select(o => o.NoOp).Should().Equal(true, false, true);
    }

    [Theory]
    [InlineData("Host", "'Host' is not a secret field.")]
    [InlineData("NoSuchField", "'NoSuchField' is not a secret field of this connection.")]
    public async Task Clearing_something_that_is_not_a_secret_field_is_a_request_the_caller_can_fix(string key, string message)
    {
        var created = await CreateAsync();

        var act = () => _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: [key])).AsTask();

        (await act.Should().ThrowAsync<InvalidConnectionRequestException>()).Which.Message.Should().Be(message);
        (await StoredRefsAsync(created.Id)).Should().ContainKey("Password");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task A_blank_key_to_clear_is_refused(string key)
    {
        var created = await CreateAsync();

        var act = () => _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: [key])).AsTask();

        await act.Should().ThrowAsync<InvalidConnectionRequestException>();
    }

    [Fact]
    public async Task A_field_cannot_be_cleared_and_given_a_value_in_the_same_request()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        var act = () => _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["password"] = SecretValue }, ["Password"])).AsTask();

        await act.Should().ThrowAsync<InvalidConnectionRequestException>().WithMessage("*cannot be cleared and given a value*");
        _unit.Actions.Should().BeEmpty();
        NothingWasStored();
    }

    [Fact]
    public async Task A_blank_value_does_not_conflict_with_clearing_the_same_field()
    {
        var created = await CreateAsync();

        var updated = await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = "  " }, ["Password"]));

        updated.SecretRefs.Should().BeEmpty();
    }

    [Fact]
    public async Task Clearing_a_required_field_is_refused_and_changes_nothing()
    {
        var created = await CreateAsync();
        _registry.Setup(r => r.Get(Sql)).Returns(new ConnectorDefinition(
            Sql, "Platform SQL", null, new Dictionary<string, string> { ["Host"] = "string", ["Password"] = "string" })
        {
            ConnectionFields =
            [
                new ConnectionFieldDescriptor("Host", "Server", false),
                new ConnectionFieldDescriptor("Password", "Password", true),
            ],
        });
        _unit.Operations.Clear();

        var act = () => _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(ClearSecretFields: ["Password"])).AsTask();

        await act.Should().ThrowAsync<InvalidConnectionRequestException>().WithMessage("*Required connection field 'Password' is missing*");
        (await StoredRefsAsync(created.Id)).Should().ContainKey("Password");
        _unit.Actions.Should().BeEmpty();
    }

    [Fact]
    public async Task A_config_change_is_still_refused_while_a_field_the_request_leaves_alone_names_a_foreign_secret()
    {
        var poisoned = await PoisonedAsync();

        var act = () => _sut.UpdateConnectionAsync(poisoned.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string> { ["Host"] = "attacker.example" }, null, ["Token"])).AsTask();

        MessageRevealsNothing((await act.Should().ThrowAsync<InvalidOperationException>()).Which);
        (await _repository.GetByIdAsync(poisoned.Id))!.Config["Host"].Should().Be(HostValue);
    }

    [Fact]
    public async Task A_config_change_is_allowed_in_the_request_that_repairs_or_clears_the_poisoned_field()
    {
        var repaired = await PoisonedAsync();
        StoreWillMint();
        var viaValue = await _sut.UpdateConnectionAsync(repaired.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string> { ["Host"] = "new-host.example" }, new Dictionary<string, string> { ["Password"] = SecretValue }));
        viaValue.Config["Host"].Should().Be("new-host.example");

        var cleared = await PoisonedAsync();
        var viaClear = await _sut.UpdateConnectionAsync(cleared.Id, new UpdateConnectionRequest(
            null, new Dictionary<string, string> { ["Host"] = "other-host.example" }, null, ["Password"]));
        viaClear.Config["Host"].Should().Be("other-host.example");
        viaClear.SecretRefs.Should().BeEmpty();
    }

    [Fact]
    public async Task A_rotation_of_the_connections_own_secret_adds_a_version_to_that_secret_and_only_that_one()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        _secretStore.Verify(s => s.AddVersionAsync(new SecretId(Guid.Parse(SecretRefGuid)), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Once);
        _secretStore.Verify(s => s.AddVersionAsync(It.Is<SecretId>(id => id.Value != Guid.Parse(SecretRefGuid)), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>()), Times.Never);
        _secretStore.Verify(s => s.CreateAsync(It.IsAny<SecretCreateRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task First_time_provisioning_creates_the_secret_under_the_connections_own_provider_and_name()
    {
        var created = await _sut.CreateConnectionAsync(new CreateConnectionRequest(
            Sql, "Warehouse", new Dictionary<string, string> { ["Host"] = HostValue }, new Dictionary<string, string>()));
        _unit.Operations.Clear();
        var requests = new List<SecretCreateRequest>();
        _secretStore.Setup(s => s.CreateAsync(It.IsAny<SecretCreateRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SecretCreateRequest, CancellationToken>((r, _) => requests.Add(r))
            .ReturnsAsync(new SecretDescriptor(new SecretId(Guid.NewGuid()), "n", "p", SecretMaterialType.OpaqueString, "v1", SecretState.Active, DateTimeOffset.UtcNow));
        _secretStore.Setup(s => s.AddVersionAsync(It.IsAny<SecretId>(), It.IsAny<SecretMaterial>(), It.IsAny<CancellationToken>())).ReturnsAsync("v1");

        await _sut.UpdateConnectionAsync(created.Id, new UpdateConnectionRequest(
            null, null, new Dictionary<string, string> { ["Password"] = SecretValue }));

        requests.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new SecretCreateRequest($"connection:{created.Id.Value}:Password", "platform-connection", SecretMaterialType.OpaqueString));
    }

    // Verification ----------------------------------------------------------------------------------

    [Fact]
    public async Task A_successful_verification_stages_one_verified_row_with_the_status_only_and_stores_the_result()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        var verified = await _sut.VerifyConnectionAsync(created.Id);

        _unit.Actions.Should().Equal(AuditActionNames.ConnectionVerified);
        var evt = _unit.Single(AuditActionNames.ConnectionVerified);
        evt.OutcomeCode.Should().Be(AuditOutcomeCodes.Succeeded);
        evt.Target.Should().Be(new AuditTarget(AuditTargetTypes.Connection, created.Id.Value));
        evt.Fields.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["name"] = "Warehouse",
            ["connectorId"] = Sql.Value,
            ["verificationStatus"] = "success",
        });
        verified.LastVerificationStatus.Should().Be(ConnectionVerificationStatus.Success);
        verified.LastVerificationSummary.Should().Be(RemoteSummary, "the summary stays on the connection row");
        Everything().Should().NotContain("token=abc123").And.NotContain("remote said");
    }

    [Fact]
    public async Task A_failed_verification_is_recorded_as_failed_and_an_unavailable_one_as_unknown()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        _verification.SetupSequence(v => v.VerifyAsync(It.IsAny<Connection>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConnectionVerificationResult(ConnectionVerificationStatus.Failed, DateTimeOffset.UtcNow, RemoteSummary))
            .ReturnsAsync(new ConnectionVerificationResult(ConnectionVerificationStatus.Unavailable, DateTimeOffset.UtcNow, "no verifier"));

        await _sut.VerifyConnectionAsync(created.Id);
        await _sut.VerifyConnectionAsync(created.Id);

        _unit.Staged.Select(e => (e.OutcomeCode, e.Fields["verificationStatus"])).Should().Equal(
            (AuditOutcomeCodes.Failed, (object)"failed"), (AuditOutcomeCodes.Unknown, "unavailable"));
    }

    [Fact]
    public async Task A_verifier_that_throws_is_recorded_as_a_failed_attempt_with_no_status_and_its_exception_is_rethrown_unchanged()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        var failure = new InvalidOperationException(RemoteSummary);
        _verification.Setup(v => v.VerifyAsync(It.IsAny<Connection>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        var act = async () => await _sut.VerifyConnectionAsync(created.Id);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(failure);
        var evt = _unit.Staged.Should().ContainSingle().Subject;
        evt.Action.Should().Be(AuditActionNames.ConnectionVerified);
        evt.OutcomeCode.Should().Be(AuditOutcomeCodes.Failed);
        evt.Fields.Should().NotContainKey("verificationStatus", "the verifier produced no answer");
        Everything().Should().NotContain("token=abc123");
        _db.ChangeTracker.Clear();
        (await _repository.GetByIdAsync(created.Id))!.LastVerificationStatus.Should().Be(ConnectionVerificationStatus.NeverTested);
    }

    [Fact]
    public async Task A_request_cancelled_during_the_probe_still_leaves_its_record_and_the_cancellation_propagates()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        using var cts = new CancellationTokenSource();
        _verification.Setup(v => v.VerifyAsync(It.IsAny<Connection>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

        var act = async () => await _sut.VerifyConnectionAsync(created.Id, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        _unit.Staged.Should().ContainSingle().Which.OutcomeCode.Should().Be(AuditOutcomeCodes.Unknown, "a cancelled probe produced no answer, so the platform observed neither success nor failure");
    }

    [Fact]
    public async Task The_probe_runs_before_the_unit_and_the_record_is_written_from_the_row_as_locked()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        var probeSawOperations = -1;
        _verification.Setup(v => v.VerifyAsync(It.IsAny<Connection>(), It.IsAny<CancellationToken>()))
            .Returns((Connection _, CancellationToken _) =>
            {
                probeSawOperations = _unit.Operations.Count;
                // The connection is renamed by someone else while the probe is running.
                _db.ChangeTracker.Clear();
                _repository.UpdateAsync((_repository.GetByIdAsync(created.Id).AsTask().Result)! with { Name = "Renamed meanwhile" }).AsTask().Wait();
                return ValueTask.FromResult(new ConnectionVerificationResult(ConnectionVerificationStatus.Success, DateTimeOffset.UtcNow, "ok"));
            });

        var verified = await _sut.VerifyConnectionAsync(created.Id);

        probeSawOperations.Should().Be(0, "no unit was open while the remote host was being probed");
        verified.Name.Should().Be("Renamed meanwhile", "only the verification columns are written, over the row as it is when locked");
        _unit.Single(AuditActionNames.ConnectionVerified).Fields["name"].Should().Be("Renamed meanwhile");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Test_connect_needs_both_connection_read_and_connection_verify_and_otherwise_never_probes(bool holdsRead, bool holdsVerify)
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        _verification.Invocations.Clear();
        _auth.Setup(a => a.EvaluateAsync(It.IsAny<AuthorizationEvaluationContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AuthorizationEvaluationContext context, CancellationToken _) =>
                (context.Permission.Action == ActionConstants.ConnectionRead && holdsRead)
                || (context.Permission.Action == ActionConstants.ConnectionVerify && holdsVerify));

        await FluentActions.Awaiting(() => _sut.VerifyConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();

        _verification.Invocations.Should().BeEmpty("an unauthorized request never reaches the remote system");
        _unit.Operations.Should().BeEmpty("nothing happened, so nothing is recorded as having happened");
    }

    [Fact]
    public async Task Test_connect_runs_the_probe_once_for_a_caller_holding_both_connection_read_and_connection_verify()
    {
        var created = await CreateAsync();
        _verification.Invocations.Clear();
        _auth.Setup(a => a.EvaluateAsync(It.IsAny<AuthorizationEvaluationContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AuthorizationEvaluationContext context, CancellationToken _) =>
                context.Permission.Action is ActionConstants.ConnectionRead or ActionConstants.ConnectionVerify);

        await _sut.VerifyConnectionAsync(created.Id);

        _verification.Invocations.Count(i => i.Method.Name == "VerifyAsync").Should().Be(1);
    }

    [Fact]
    public async Task A_denied_verification_never_probes_and_records_nothing()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        _verification.Invocations.Clear();
        _auth.Setup(a => a.EvaluateAsync(It.IsAny<AuthorizationEvaluationContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await FluentActions.Awaiting(() => _sut.VerifyConnectionAsync(created.Id).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();

        _verification.Invocations.Should().BeEmpty();
        _unit.Operations.Should().BeEmpty();
    }

    [Fact]
    public async Task A_lost_acknowledgement_of_the_verification_record_returns_the_committed_connection()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();
        _unit.Acknowledgement = RecordingAuditedUnitOfWork.CommitAcknowledgement.Lost;

        var verified = await _sut.VerifyConnectionAsync(created.Id);

        verified.LastVerificationStatus.Should().Be(ConnectionVerificationStatus.Success);
        _unit.Operations.Should().ContainSingle();
    }

    [Fact]
    public async Task Reading_a_connection_records_nothing()
    {
        var created = await CreateAsync();
        _unit.Operations.Clear();

        await _sut.GetConnectionAsync(created.Id);
        await _sut.ListConnectionsAsync();
        await _sut.ListConnectionsByConnectorAsync(Sql);

        _unit.Operations.Should().BeEmpty();
    }

    // Row schema ------------------------------------------------------------------------------------

    /// <summary>
    /// AU8, replaced by AUD-1.1 (audit hardening design gate §22, AUD-1.1 scope): the row schema is the gate's §10.1, §11.8,
    /// §13 and §14 columns. A Connection target is the generic <c>TargetType</c>/<c>TargetId</c> pair; there is still no
    /// resource-descriptor or connection-specific column.
    /// </summary>
    [Fact]
    public void AU8_the_audit_row_schema_is_the_aud1_schema_with_a_generic_target_and_no_connection_column()
    {
        var columns = typeof(AuditLogEntity).GetProperties().Select(p => p.Name).ToList();

        columns.Should().NotContain(c => c.Contains("Resource", StringComparison.Ordinal) && c != nameof(AuditLogEntity.ResourceContextId));
        columns.Should().NotContain(c => c.Contains("Connection", StringComparison.Ordinal));
        columns.Should().BeEquivalentTo(
        [
            "Id", "At", "Actor", "Action", "Details", "Outcome", "ModuleId", "ScheduleId", "RunId", "ResourceContextId", "CorrelationId",
            "EventId", "OperationEventId", "Producer", "DetailsFormat", "ClassificationState",
            "ActorKind", "ActorUserId", "ActorUsername", "ActorExternalProvider", "ActorExternalTenantId", "ActorExternalSubjectId",
            "ActorAttribution", "AttributionIssue", "AttributionIssueCertainty", "TargetType", "TargetId",
            "Category", "Severity", "Visibility", "Basis", "OutcomeCode", "OutcomeProvenance",
        ]);
    }

    [Fact]
    public void The_action_names_are_distinct_from_the_permission_actions()
    {
        new[]
        {
            AuditActionNames.ConnectionCreated, AuditActionNames.ConnectionUpdated, AuditActionNames.ConnectionSecretRotated,
            AuditActionNames.ConnectionRetired, AuditActionNames.ConnectionVerified, AuditActionNames.ConnectionStructureBrowsed,
            AuditActionNames.ConnectionStructureBrowseFailed, AuditActionNames.ConnectionSecretStored,
        }.Should().OnlyHaveUniqueItems().And.OnlyContain(a => a.StartsWith("connection.", StringComparison.Ordinal));
    }

    private sealed class FailingSaveInterceptor : SaveChangesInterceptor
    {
        public bool Fail { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Fail ? throw new InvalidOperationException("Simulated save failure.") : base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
