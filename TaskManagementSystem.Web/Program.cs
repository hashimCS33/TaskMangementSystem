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

builder.Services.AddControllersWithViews();
builder.Services.AddHttpContextAccessor();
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

app.UseStatusCodePagesWithReExecute("/Error/{0}");
app.UseRouting();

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
