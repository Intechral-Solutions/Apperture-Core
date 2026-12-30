using Apperture.Core.Application.Services;

namespace Apperture.Core.Application.PlatformSettings;

/// <inheritdoc />
public sealed class IntegrationSettingsResolver : IIntegrationSettingsResolver
{
    private readonly IIntegrationSettingDefinitionRegistry _registry;
    private readonly IPlatformSettingValueRepository _repository;

    public IntegrationSettingsResolver(
        IIntegrationSettingDefinitionRegistry registry,
        IPlatformSettingValueRepository repository)
    {
        _registry = registry;
        _repository = repository;
    }

    public async Task<IReadOnlyList<PlatformSettingResolvedValue>> ListResolvedAsync(
        string integrationId,
        string moduleId,
        CancellationToken cancellationToken = default)
    {
        var dbRows = await _repository
            .ListScopedAsync(PlatformSettingScopeConstants.IntegrationKind, integrationId, cancellationToken)
            .ConfigureAwait(false);
        var dbByKey = dbRows.ToDictionary(x => x.Key, StringComparer.Ordinal);
        return _registry.GetAll()
            .Where(def => def.AppliesTo(moduleId))
            .Select(def => ResolveDefinition(def, integrationId, dbByKey.GetValueOrDefault(def.Key)))
            .ToList();
    }

    public async Task<PlatformSettingResolvedValue?> GetResolvedAsync(
        string integrationId,
        string moduleId,
        string key,
        CancellationToken cancellationToken = default)
    {
        var def = _registry.TryGet(key);
        if (def is null || !def.AppliesTo(moduleId))
            return null;

        var db = await _repository
            .GetScopedAsync(key, PlatformSettingScopeConstants.IntegrationKind, integrationId, cancellationToken)
            .ConfigureAwait(false);
        return ResolveDefinition(def, integrationId, db);
    }

    private static PlatformSettingResolvedValue ResolveDefinition(
        PlatformSettingDefinition def,
        string integrationId,
        PlatformSettingValue? db)
    {
        if (db is null)
            return ToResolved(def, integrationId, def.DefaultValue, PlatformSettingValueSource.DefinitionDefault, null, null);

        var (value, problem) = PlatformSettingsValueCodec.ReadStored(def, db.ValueJson);
        return ToResolved(def, integrationId, value, PlatformSettingValueSource.Database, db.RowVersion, problem);
    }

    private static PlatformSettingResolvedValue ToResolved(
        PlatformSettingDefinition def,
        string integrationId,
        object currentValue,
        PlatformSettingValueSource source,
        byte[]? rowVersion,
        string? problem) =>
        PlatformSettingResolvedValueFactory.Create(
            def,
            currentValue,
            source,
            rowVersion,
            PlatformSettingScopeConstants.IntegrationKind,
            integrationId,
            problem);
}
