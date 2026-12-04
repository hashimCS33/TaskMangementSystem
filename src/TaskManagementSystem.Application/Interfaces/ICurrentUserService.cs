namespace TaskManagementSystem.Application.Interfaces;

public interface ICurrentUserService
{
    string? UserId { get; }
    string? FullName { get; }
    bool IsAuthenticated { get; }
    bool IsAdmin { get; }
}
