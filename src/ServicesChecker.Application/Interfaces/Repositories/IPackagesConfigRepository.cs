using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Repositories;

/// <summary>
/// Read-only repository for the local package sources and deployments (packages.json, edited by hand).
/// A missing file means empty lists; invalid entries are reported, not thrown.
/// </summary>
public interface IPackagesConfigRepository
{
    Task<PackagesFileContent> GetAsync(CancellationToken cancellationToken = default);
}
