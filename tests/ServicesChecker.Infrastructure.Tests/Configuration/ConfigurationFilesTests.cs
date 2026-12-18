using FluentAssertions;
using ServicesChecker.Infrastructure.Configuration;

namespace ServicesChecker.Infrastructure.Tests.Configuration;

public class ConfigurationFilesTests
{
    [Fact]
    public void ProtectedFileNames_ListsEveryFileWrittenNextToTheExecutable()
    {
        ConfigurationFiles.ProtectedFileNames.Should().Contain(
        [
            "settings.json", "services.json", "logfiles.json", "packages.json",
            "profile-cache.json", "deploy-state.json", "_update.log"
        ]);
        ConfigurationFiles.ProtectedFileNames.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void LogsDirectoryName_IsLogs()
    {
        ConfigurationFiles.LogsDirectoryName.Should().Be("logs");
    }

    [Fact]
    public void OperationFileNames_AreTheDocumentedOnes()
    {
        ConfigurationFiles.LocksDirectoryName.Should().Be("locks");
        ConfigurationFiles.DeployStateLockFileName.Should().Be("deploy-state.lock");
        (ConfigurationFiles.OperationLogFilePrefix + "20261218" + ConfigurationFiles.OperationLogFileExtension)
            .Should().Be("operations-20261218.log");
    }
}
