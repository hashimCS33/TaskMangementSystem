namespace TaskManagementSystem.Application.Common;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int CurrentPage,
    int PageSize,
    int TotalItems)
{
    public int TotalPages => TotalItems <= 0 ? 1 : (int)Math.Ceiling(TotalItems / (double)PageSize);
}
