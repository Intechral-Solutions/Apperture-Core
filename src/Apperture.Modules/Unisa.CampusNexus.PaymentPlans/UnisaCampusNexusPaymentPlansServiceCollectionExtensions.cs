using Microsoft.Extensions.DependencyInjection;

namespace Unisa.CampusNexus.PaymentPlans;

public static class UnisaCampusNexusPaymentPlansServiceCollectionExtensions
{
    /// <summary>Registers UNISA payment plan services.</summary>
    public static IServiceCollection AddUnisaCampusNexusPaymentPlansIntegration(this IServiceCollection services)
    {
        services.AddScoped<IUnisaPaymentPlanManagementService, UnisaPaymentPlanManagementService>();
        return services;
    }
}
