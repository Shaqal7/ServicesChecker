using ServicesChecker.Domain.Entities;

namespace ServicesChecker.Application.Interfaces.Repositories;

/// <summary>
/// Repository for service configurations (services.json).
/// </summary>
public interface IServiceRepository
{
    Task<IReadOnlyList<ServiceInfo>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// One read of the file: each service with its index in the file, and the entries that cannot be read as a
    /// service. <see cref="GetAllAsync"/> leaves the rejected entries out; every write keeps them in the file.
    /// </summary>
    Task<ServicesFileContent> GetEntriesAsync(CancellationToken cancellationToken = default);

    Task SaveAllAsync(IEnumerable<ServiceInfo> services, CancellationToken cancellationToken = default);
    Task AddAsync(ServiceInfo service, CancellationToken cancellationToken = default);
    Task RemoveAsync(string serviceName, CancellationToken cancellationToken = default);
    Task UpdateAsync(ServiceInfo service, CancellationToken cancellationToken = default);
}
