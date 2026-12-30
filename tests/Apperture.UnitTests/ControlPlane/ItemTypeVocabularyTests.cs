using Apperture.Core.Application.Audit;
using Apperture.Core.Domain.Navigation;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ControlPlane;

public sealed class ItemTypeVocabularyTests
{
    [Fact]
    public void Item_kinds_use_the_audit_word_where_one_exists()
    {
        ItemTypes.Integration.Should().Be(AuditTargetTypes.Integration);
        ItemTypes.Connection.Should().Be(AuditTargetTypes.Connection);
        ItemTypes.Schedule.Should().Be(AuditTargetTypes.Schedule);
        ItemTypes.User.Should().Be(AuditTargetTypes.User);
        ItemTypes.Role.Should().Be(AuditTargetTypes.Role);
        ItemTypes.Module.Should().Be(AuditTargetTypes.Module);
        ItemTypes.NotificationDefinition.Should().Be(AuditTargetTypes.NotificationDefinition);
        ItemTypes.RuntimeInstance.Should().Be(AuditTargetTypes.RuntimeInstance);
    }
}
