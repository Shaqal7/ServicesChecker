using System.Text.Json;
using System.Text.Json.Serialization;
using ServicesChecker.Application.Interfaces.Repositories;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Persistence;

public class JsonServiceRepository : IServiceRepository
{
    private readonly IFileSystemService _fileSystem;
    private readonly string _filePath;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly JsonSerializerOptions _readOptions;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public JsonServiceRepository(IFileSystemService fileSystem)
    {
        _fileSystem = fileSystem;
        _filePath = Path.Combine(_fileSystem.GetAppDirectory(), ConfigurationFiles.Services);
        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };
        // The type is also read by name, as in the team profile; it is still written as a number.
        _readOptions = new JsonSerializerOptions(_jsonOptions)
        {
            Converters = { new JsonStringEnumConverter<ServiceType>() }
        };
    }

    public async Task<IReadOnlyList<ServiceInfo>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            return (await ReadAsync(cancellationToken)).Services.Select(e => e.Service).ToList();
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<ServicesFileContent> GetEntriesAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var (services, rejected) = await ReadAsync(cancellationToken);
            return new ServicesFileContent(services, rejected.Select(r => r.Problem).ToList());
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task SaveAllAsync(IEnumerable<ServiceInfo> services, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var entries = services.Cast<object>().ToList();
            foreach (var rejected in await ReadRejectedToKeepAsync(cancellationToken))
                entries.Insert(Math.Min(rejected.Index, entries.Count), rejected.Content);

            var json = JsonSerializer.Serialize(entries, _jsonOptions);
            await _fileSystem.WriteAllTextAsync(_filePath, json, cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task AddAsync(ServiceInfo service, CancellationToken cancellationToken = default)
    {
        var services = (await GetAllAsync(cancellationToken)).ToList();

        if (services.Any(s => s.Name.Equals(service.Name, StringComparison.OrdinalIgnoreCase)))
            return;

        services.Add(service);
        await SaveAllAsync(services, cancellationToken);
    }

    public async Task RemoveAsync(string serviceName, CancellationToken cancellationToken = default)
    {
        var services = (await GetAllAsync(cancellationToken)).ToList();
        var toRemove = services.FirstOrDefault(s => s.Name.Equals(serviceName, StringComparison.OrdinalIgnoreCase));

        if (toRemove != null)
        {
            services.Remove(toRemove);
            await SaveAllAsync(services, cancellationToken);
        }
    }

    public async Task UpdateAsync(ServiceInfo service, CancellationToken cancellationToken = default)
    {
        var services = (await GetAllAsync(cancellationToken)).ToList();
        var index = services.FindIndex(s => s.Name.Equals(service.Name, StringComparison.OrdinalIgnoreCase));

        if (index >= 0)
        {
            services[index] = service;
            await SaveAllAsync(services, cancellationToken);
        }
    }

    /// <summary>A file that is not JSON at all holds no entries to keep; it is replaced as a whole.</summary>
    private async Task<IReadOnlyList<RejectedEntry>> ReadRejectedToKeepAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await ReadAsync(cancellationToken)).Rejected;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Reads entry by entry, so one bad value rejects its entry only. Throws <see cref="JsonException"/> when
    /// the document is not a list. The caller holds the lock.
    /// </summary>
    private async Task<(List<ServicesFileEntry> Services, List<RejectedEntry> Rejected)> ReadAsync(CancellationToken cancellationToken)
    {
        var services = new List<ServicesFileEntry>();
        var rejected = new List<RejectedEntry>();
        if (!_fileSystem.FileExists(_filePath))
            return (services, rejected);

        var json = await _fileSystem.ReadAllTextAsync(_filePath, cancellationToken);
        if (string.IsNullOrWhiteSpace(json))
            return (services, rejected);

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind == JsonValueKind.Null)
            return (services, rejected);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("The document must be a list of services.");

        var index = 0;
        foreach (var element in document.RootElement.EnumerateArray())
        {
            string reason;
            try
            {
                if (element.ValueKind == JsonValueKind.Object)
                {
                    services.Add(new ServicesFileEntry(element.Deserialize<ServiceInfo>(_readOptions)!, index++));
                    continue;
                }

                reason = "the entry must be an object";
            }
            catch (JsonException ex)
            {
                reason = $"invalid value: {ex.Message}";
            }

            var problem = new ConfigProblem(ConfigurationFiles.Services, Label(index, element), reason);
            rejected.Add(new RejectedEntry(index++, element.Clone(), problem));
        }

        return (services, rejected);
    }

    private static string Label(int index, JsonElement element) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty("name", out var name)
        && name.ValueKind == JsonValueKind.String
            ? $"services[{index}] \"{name.GetString()}\""
            : $"services[{index}]";

    private sealed record RejectedEntry(int Index, JsonElement Content, ConfigProblem Problem);
}
