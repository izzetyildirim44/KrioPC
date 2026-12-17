using KrioPC.Core.Models;

namespace KrioPC.Core.Services;

/// <summary>
/// Sistem koruma motorları için ortak arayüz.
/// </summary>
public interface IProtectionEngine
{
    Task<ProtectionOverview> GetOverviewAsync(CancellationToken cancellationToken = default);
    Task<OperationResult> EnableUwfFeatureAsync(CancellationToken cancellationToken = default);
    Task<OperationResult> EnableFilterAsync(CancellationToken cancellationToken = default);
    Task<OperationResult> DisableFilterAsync(CancellationToken cancellationToken = default);
    Task<OperationResult> ProtectDriveAsync(string driveLetter, CancellationToken cancellationToken = default);
    Task<OperationResult> UnprotectDriveAsync(string driveLetter, CancellationToken cancellationToken = default);
    Task<OperationResult> ConfigureOverlayAsync(string overlayType, int maxSizeMb, CancellationToken cancellationToken = default);
    Task<OperationResult> AddExclusionAsync(string fullPath, CancellationToken cancellationToken = default);
    Task<OperationResult> RemoveExclusionAsync(string fullPath, CancellationToken cancellationToken = default);
    Task<OperationResult> RestartComputerAsync(CancellationToken cancellationToken = default);
}
