using ViabilityIQ.Application.Dtos;
using ViabilityIQ.Application.Dtos.IdentityDtos;

namespace ViabilityIQ.Application.Interfaces;

public interface ITenantUserManagementService
{
    Task<TenantUserManagementSnapshot> GetSnapshotAsync(
        CancellationToken cancellationToken = default);

    Task<TenantUserOperationResult> CreateMemberAsync(
        CreateTenantUserRequest request,
        CancellationToken cancellationToken = default);

    Task<TenantUserOperationResult> UpdateMemberAsync(
        UpdateTenantMemberRequest request,
        CancellationToken cancellationToken = default);

    Task<EmailConfirmationResult> AcceptInvitationAsync(
        long userId,
        long membershipId,
        string token,
        string invitationToken,
        CancellationToken cancellationToken = default);
}

