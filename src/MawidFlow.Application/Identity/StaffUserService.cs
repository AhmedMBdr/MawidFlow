using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Identity;

/// <summary>
/// Application service for administrative staff user management (FR-047, FR-052).
/// </summary>
public interface IStaffUserService
{
    Task<IReadOnlyList<StaffUserResponse>> ListAsync(CancellationToken ct = default);
    Task<StaffUserResponse> CreateAsync(CreateStaffUserRequest request, CancellationToken ct = default);
    Task<StaffUserResponse> UpdateAsync(Guid id, UpdateStaffUserRequest request, CancellationToken ct = default);
    Task<StaffUserResponse> ResetPasswordAsync(Guid id, ResetStaffPasswordRequest request, CancellationToken ct = default);
}

public sealed class StaffUserService(IStaffUserStore store) : IStaffUserService
{
    public Task<IReadOnlyList<StaffUserResponse>> ListAsync(CancellationToken ct = default) =>
        store.ListAsync(ct);

    public Task<StaffUserResponse> CreateAsync(CreateStaffUserRequest request, CancellationToken ct = default) =>
        store.CreateAsync(request, ct);

    public async Task<StaffUserResponse> UpdateAsync(
        Guid id,
        UpdateStaffUserRequest request,
        CancellationToken ct = default) =>
        await store.UpdateAsync(id, request, ct)
        ?? throw new DomainException(DomainErrors.NotFound());

    public async Task<StaffUserResponse> ResetPasswordAsync(
        Guid id,
        ResetStaffPasswordRequest request,
        CancellationToken ct = default) =>
        await store.ResetPasswordAsync(id, request, ct)
        ?? throw new DomainException(DomainErrors.NotFound());
}
