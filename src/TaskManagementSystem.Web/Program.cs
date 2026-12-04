using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using TaskManagementSystem.Application.Features.AdminUsers.GetUsers;
using TaskManagementSystem.Application.Features.AdminUsers.ToggleUserStatus;
using TaskManagementSystem.Application.Features.AdminUsers.UpdateUserRole;
using TaskManagementSystem.Application.Features.Tasks.AssignTask;
using TaskManagementSystem.Application.Features.Tasks.CreateTask;
using TaskManagementSystem.Application.Features.Tasks.DeleteTask;
using TaskManagementSystem.Application.Features.Tasks.GetDashboardTasks;
using TaskManagementSystem.Application.Features.Tasks.GetTaskById;
using TaskManagementSystem.Application.Features.Tasks.UpdateTask;
using TaskManagementSystem.Application.Features.Tasks.UpdateTaskStatus;
using TaskManagementSystem.Application.Interfaces;
using TaskManagementSystem.Infrastructure;
using TaskManagementSystem.Infrastructure.Identity;
using TaskManagementSystem.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// SEC-001: Suppress Kestrel Server banner
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();

// SEC-005: Match Antiforgery cookie security policy to HTTPS
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

// SEC-003 & SEC-008: Built-in IP rate limiting for Login & Register endpoints (0 external packages)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("AuthEndpoints", httpContext =>
    {
        var config = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var permitLimit = config.GetValue<int?>("RateLimiting:AuthPermitLimit") ?? 10;
        var windowSeconds = config.GetValue<int?>("RateLimiting:AuthWindowSeconds") ?? 60;

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromSeconds(windowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);

// Explicit DI registration of all 10 Vertical Slice Handlers & Plain C# Validators (no MediatR, no reflection)
builder.Services.AddScoped<GetDashboardTasksValidator>();
builder.Services.AddScoped<GetDashboardTasksHandler>();

builder.Services.AddScoped<GetTaskByIdValidator>();
builder.Services.AddScoped<GetTaskByIdHandler>();

builder.Services.AddScoped<CreateTaskValidator>();
builder.Services.AddScoped<CreateTaskHandler>();

builder.Services.AddScoped<UpdateTaskValidator>();
builder.Services.AddScoped<UpdateTaskHandler>();

builder.Services.AddScoped<UpdateTaskStatusValidator>();
builder.Services.AddScoped<UpdateTaskStatusHandler>();

builder.Services.AddScoped<AssignTaskValidator>();
builder.Services.AddScoped<AssignTaskHandler>();

builder.Services.AddScoped<DeleteTaskValidator>();
builder.Services.AddScoped<DeleteTaskHandler>();

builder.Services.AddScoped<GetUsersValidator>();
builder.Services.AddScoped<GetUsersHandler>();

builder.Services.AddScoped<UpdateUserRoleValidator>();
builder.Services.AddScoped<UpdateUserRoleHandler>();

builder.Services.AddScoped<ToggleUserStatusValidator>();
builder.Services.AddScoped<ToggleUserStatusHandler>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error/500");
    app.UseHsts();
    app.UseHttpsRedirection();
}

// SEC-001: HTTP Security Headers (strict script-src 'self'; style-src allows KPI width attributes)
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        headers["Content-Security-Policy"] =
            "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
        return Task.CompletedTask;
    });

    await next();
});

app.UseStatusCodePagesWithReExecute("/Error/{0}");
app.UseRouting();
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Dashboard}/{action=Index}/{id?}")
    .WithStaticAssets();

if (!app.Environment.IsEnvironment("Testing"))
{
    await AdminSeeder.SeedRolesAndAdminAsync(app.Services, app.Configuration);
}

app.Run();

public partial class Program;
