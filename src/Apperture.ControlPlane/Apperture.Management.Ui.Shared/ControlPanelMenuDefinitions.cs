using Apperture.Management.Ui.Shared.Models;
using Apperture.Management.Ui.Shared.Navigation;

namespace Apperture.Management.Ui.Shared;

/// <summary>
/// The platform's own menus, before module contributions and capability filtering.
/// Generated from <see cref="NavigationRegistry"/>; add or move an entry there.
/// </summary>
public static class ControlPanelMenuDefinitions
{
    public static Dictionary<string, DomainMenu> GetDefaultMenus() => NavigationRegistry.BuildMenus();
}
