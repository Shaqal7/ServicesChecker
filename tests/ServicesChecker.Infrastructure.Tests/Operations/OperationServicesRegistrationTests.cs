using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using ServicesChecker.Application.Interfaces.Services;
using ServicesChecker.Infrastructure.DependencyInjection;
using ServicesChecker.Infrastructure.Operations;

namespace ServicesChecker.Infrastructure.Tests.Operations;

public class OperationServicesRegistrationTests
{
    [Fact]
    public void AddInfrastructure_RegistersLockStateStoreAndLogAsSingletons()
    {
        using var provider = new ServiceCollection().AddInfrastructure().BuildServiceProvider();

        provider.GetRequiredService<IOperationLock>().Should().BeOfType<FileOperationLock>()
            .And.BeSameAs(provider.GetRequiredService<IOperationLock>());
        provider.GetRequiredService<IDeployStateStore>().Should().BeOfType<JsonDeployStateStore>()
            .And.BeSameAs(provider.GetRequiredService<IDeployStateStore>());
        provider.GetRequiredService<IOperationLog>().Should().BeOfType<FileOperationLog>()
            .And.BeSameAs(provider.GetRequiredService<IOperationLog>());
    }
}
