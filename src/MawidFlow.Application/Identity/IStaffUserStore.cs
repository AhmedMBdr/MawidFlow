namespace MawidFlow.Application.Identity;

/// <summary>
/// Persistence port for administrative staff user management backed by ASP.NET Core Identity.
/// </summary>
public interface IStaffUserStore
{
    Task<IReadOnlyList<StaffUserResponse>> ListAsync(CancellationToken ct = default);
    Task<StaffUserResponse> CreateAsync(CreateStaffUserRequest request, CancellationToken ct = default);
    Task<StaffUserResponse?> UpdateAsync(Guid id, UpdateStaffUserRequest request, CancellationToken ct = default);
    Task<StaffUserResponse?> ResetPasswordAsync(Guid id, ResetStaffPasswordRequest request, CancellationToken ct = default);
}
