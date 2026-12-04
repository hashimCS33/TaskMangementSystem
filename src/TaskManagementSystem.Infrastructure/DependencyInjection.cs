using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Infrastructure.Identity;
using TaskManagementSystem.Infrastructure.Persistence;

namespace TaskManagementSystem.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(connectionString));

        services.AddIdentity<ApplicationUser, IdentityRole>(options =>
        {
            // Gate 1 & Register UI password policy
            options.Password.RequiredLength = 8;
            options.Password.RequireUppercase = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireDigit = true;
            options.Password.RequireNonAlphanumeric = false;

            options.User.RequireUniqueEmail = true;

            // Lockout hardening (OWASP A07)
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);

            // Pilot v1: immediate sign-in without email confirmation (FR-AUTH-01)
            options.SignIn.RequireConfirmedEmail = false;
            options.SignIn.RequireConfirmedAccount = false;
        })
        .AddEntityFrameworkStores<AppDbContext>()
        .AddDefaultTokenProviders();

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Error/403";
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);

            // Immediate account deactivation & role-change enforcement on every authenticated request (FR-AUTH-03, FR-RBAC-05)
            options.Events = new CookieAuthenticationEvents
            {
                OnValidatePrincipal = ValidatePrincipalImmediatelyAsync
            };
        });

        services.AddScoped<ITaskStore, TaskStore>();
        services.AddScoped<IIdentityUserService, IdentityUserService>();
        services.AddSingleton(TimeProvider.System);

        return services;
    }

    private static async Task ValidatePrincipalImmediatelyAsync(CookieValidatePrincipalContext context)
    {
        var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return;
        }

        // OPT-003: Lightweight AsNoTracking projection preserves 100% immediate deactivation & role-change enforcement
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var userState = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.IsActive, u.SecurityStamp, u.FullName })
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

        if (userState is null || !userState.IsActive)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            return;
        }

        context.HttpContext.Items["CurrentUserFullName"] = userState.FullName;

        var cookieStamp = context.Principal?.FindFirstValue("AspNet.Identity.SecurityStamp");
        if (!string.Equals(cookieStamp, userState.SecurityStamp, StringComparison.Ordinal))
        {
            // Role or security state changed — refresh principal claims immediately so demotions/promotions apply on this request
            var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
            var signInManager = context.HttpContext.RequestServices.GetRequiredService<SignInManager<ApplicationUser>>();
            var fullUser = await userManager.FindByIdAsync(userId);
            if (fullUser is null || !fullUser.IsActive)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                return;
            }

            var refreshedPrincipal = await signInManager.CreateUserPrincipalAsync(fullUser);
            context.ReplacePrincipal(refreshedPrincipal);
            context.ShouldRenew = true;
        }
    }
}
