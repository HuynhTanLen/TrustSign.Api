using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TrustSign.Domain.IRepositories;
using TrustSign.Domain.IRepositories.Audit;
using TrustSign.Domain.IRepositories.Contracts;
using TrustSign.Domain.IRepositories.Identity;
using TrustSign.Domain.IRepositories.Pki;
using TrustSign.Domain.IRepositories.Signing;
using TrustSign.Domain.IRepositories.Subscriptions;
using TrustSign.Domain.Repositories.Audit;
using TrustSign.Domain.Repositories.Contracts;
using TrustSign.Domain.Repositories.Identity;
using TrustSign.Domain.Repositories.Pki;
using TrustSign.Domain.Repositories.Signing;
using TrustSign.Domain.Repositories.Subscriptions;

namespace TrustSign.Domain.Repositories;

public static class DomainRepositoriesServiceCollectionExtensions
{
    public static IServiceCollection AddDomainRepositories(this IServiceCollection services, string? connectionString)
    {
        services.AddDbContext<TrustSignDbContext>(options => options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention());

        // Identity
        services.AddScoped<IUserRepository, EfUserRepository>();
        services.AddScoped<IExternalLoginRepository, EfExternalLoginRepository>();
        services.AddScoped<IEmailVerificationTokenRepository, EfEmailVerificationTokenRepository>();
        services.AddScoped<IPasswordResetTokenRepository, EfPasswordResetTokenRepository>();
        services.AddScoped<IRefreshTokenRepository, EfRefreshTokenRepository>();
        services.AddScoped<ITenantRepository, EfTenantRepository>();
        services.AddScoped<IIdentityVerificationRepository, EfIdentityVerificationRepository>();
        services.AddScoped<IAdminDirectoryRepository, EfAdminDirectoryRepository>();

        // Subscriptions
        services.AddScoped<IPlanRepository, EfPlanRepository>();
        services.AddScoped<ISubscriptionRepository, EfSubscriptionRepository>();
        services.AddScoped<IInvoiceRepository, EfInvoiceRepository>();

        // Contracts
        services.AddScoped<IContractTemplateRepository, EfContractTemplateRepository>();
        services.AddScoped<IContractRepository, EfContractRepository>();

        // Audit
        services.AddScoped<IAuditRepository, EfAuditRepository>();

        // Pki
        services.AddScoped<IPkiRepository, EfPkiRepository>();

        // Signing
        services.AddScoped<ISavedSignatureRepository, EfSavedSignatureRepository>();

        services.AddScoped<IUnitOfWork, EfUnitOfWork>();

        return services;
    }
}
