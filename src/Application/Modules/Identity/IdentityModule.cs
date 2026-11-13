using Microsoft.Extensions.DependencyInjection;

namespace TrustSign.Application.Modules.Identity;

/// <summary>
/// Module Identity: tài khoản (F01), doanh nghiệp thuê (F15), thành viên và vai trò (F16), cấp access token RS256.
/// <see cref="SigningKeyRing"/> do tầng Api đăng ký vì nó biết file khóa nằm ở đâu.
/// </summary>
public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services)
    {
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<AdminSeedOptions>().BindConfiguration(AdminSeedOptions.SectionName);
        services.AddOptions<EkycOptions>().BindConfiguration(EkycOptions.SectionName);

        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<IAccessTokenIssuer, RsaAccessTokenIssuer>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<ITenantService, TenantService>();
        services.AddScoped<IAdminSeeder, AdminSeeder>();
        services.AddScoped<IIdentityVerificationService, IdentityVerificationService>();
        services.AddScoped<IAdminService, AdminService>();
        services.AddScoped<IIdentityVerifiedChecker, IdentityVerifiedChecker>();
        services.AddScoped<TenantVerificationService>();
        services.AddScoped<ITenantVerificationService>(sp => sp.GetRequiredService<TenantVerificationService>());
        services.AddScoped<ITenantVerifiedChecker>(sp => sp.GetRequiredService<TenantVerificationService>());

        return services;
    }
}
