# CLAUDE.md

Guidance for Claude Code and other agents working in this repository: how the code is built, organised and tested. What the user sees and configures (settings, team profile, package sources, deployments, Docker modes, MCP tools) is described in [README.md](README.md); this file points there instead of repeating it.

## Project Overview

ServicesChecker is a Windows desktop application (Avalonia 11, .NET 10) that monitors and controls Windows services and REST endpoints, tracks log files, fetches packages from configured sources and deploys them into installation folders, shows Docker Desktop storage and switches Docker containers. The same executable started with `--mcp` runs without a window as an MCP server over stdio and offers status, service control, fetch, deploy, update and rollback to an MCP client.

Configuration comes from JSON files next to the executable, merged with an optional shared team profile (a JSON file, local or UNC). Docker support is optional (`dockerMode`: `auto`, `enabled`, `disabled`).

## Commands

From the repository root:

```bash
dotnet build ServicesChecker.sln
dotnet test ServicesChecker.sln
dotnet run --project src/ServicesChecker.UI            # the window
dotnet run --project src/ServicesChecker.UI -- --mcp   # the MCP server over stdio
dotnet clean ServicesChecker.sln
```

`global.json` asks for SDK 10.0.0 with `rollForward: latestMajor`. The release package is built by the `dotnet publish` step of `.github/workflows/release.yml` (win-x64, self-contained, single file).

## Branches, CI and Releases

- `develop` is the default and integration branch; work branches start from it. `main` is the release branch: every push to it publishes a release that installed copies update to.
- `.github/workflows/ci.yml` runs on pushes to `develop` and `feat/**` and on pull requests: restore, Release build and `dotnet test` on `windows-latest`.
- `.github/workflows/release.yml` runs on pushes to `main` and by hand (a manual run on any other branch fails at once): the same build and tests, then it publishes the UI project, tags the built commit (`target_commitish`, not the default branch) `v<yyyy.MM.dd>-<short sha>` and creates a GitHub Release with `ServicesChecker-win-x64.zip`. The tag becomes the build's `InformationalVersion`.
- Both workflows report failed tests as error annotations on the run page (`.github/scripts/report-failed-tests.ps1`), visible without signing in.
- Self-update: `GitHubUpdateService` asks for the latest release at start-up and then every `MainWindowViewModel.UpdateCheckInterval` (the unauthenticated GitHub API allows 60 requests per hour per IP address, shared by every computer behind it). A local build has the version `dev` (`Directory.Build.props`) and never looks for updates. The update script leaves the files in `ConfigurationFiles.ProtectedFileNames` alone, and the update is refused while another process runs the same executable, for example an MCP server (`UpdateProcessGuard`).

## Solution Layout

| Project | Contents | References |
|---|---|---|
| `src/ServicesChecker.Domain` | entities, enums, operation codes, `CamelCaseEnumConverter` | none |
| `src/ServicesChecker.Application` | service and repository interfaces, `OperationTextFormatter` | Domain |
| `src/ServicesChecker.Infrastructure` | `Services/` (Windows services, REST endpoints, Docker, processes, GitHub updates), `Persistence/` (JSON repositories), `Configuration/` (file names, profile, merging, validation), `Operations/` (fetch, deploy, locks, deploy state, operation log), `DependencyInjection/` | Application |
| `src/ServicesChecker.Mcp` | MCP host, the tools, result texts | Infrastructure; never Avalonia |
| `src/ServicesChecker.UI` | the Avalonia application, assembly `ServicesChecker` (`ServicesChecker.exe`): views, view models, converters, `StatusIndicator`, `Resources/Strings.resx` | Infrastructure, Mcp |
| `tests/ServicesChecker.<Project>.Tests` | one test project per source project; `Application.Tests` has no tests yet | the project under test |
| `tests/ServicesChecker.TestHelper` | console program, the second process of cross-process tests | Infrastructure |

There is no application-services layer and there are no DTOs: view models call the services and bind to domain entities.

Build settings live in `Directory.Build.props` (`net10.0`, `Nullable` and `ImplicitUsings` enabled, `LangVersion` latest, `TreatWarningsAsErrors` false, CS1591 suppressed). Package versions live only in `Directory.Packages.props` (central package management): a `PackageReference` in a project has no version. The UI project compiles bindings by default (`AvaloniaUseCompiledBindingsByDefault`), so a binding needs an `x:DataType`.

## Architecture and Conventions

### Entry points and dependency injection

- `Program.Main` checks for `--mcp` first and hands over to `McpServerHost.Run`. The GUI path is a separate, non-inlined method, so MCP mode does not even load Avalonia.
- `InfrastructureServiceExtensions.AddInfrastructure()` registers every service, repository and operation; both entry points use it.
- Window: `App.ConfigureServices` (`App.axaml.cs`) adds the clipboard service and the view models (transient). `MainWindowViewModel` receives the four tab view models through its constructor.
- MCP: `McpServiceCollectionExtensions` adds `AddInfrastructure()`, the tools and call tracking; `McpServerHost` adds the stdio transport.

### View models

- CommunityToolkit.Mvvm source generators: `[ObservableProperty]` on private fields, `[RelayCommand]` on methods.
- `MainWindowViewModel` and the tab view models derive from `ViewModelBase` (`IsBusy`, `ErrorMessage`, `SetError`, `ClearError`, `DismissErrorCommand`); item view models derive from `ObservableObject`.
- The Services, Configuration and Statistics tabs refresh in loops started by their `StartAutoRefresh`, with the intervals hard-coded there. The Services loop runs on the caller's context (the UI thread), where its service list is changed; the other two run with `Task.Run`. **Save settings** and **Refresh profile** on the Configuration tab raise `ConfigurationChanged`, which reloads the Services, Statistics and Packages tabs; selecting the Statistics or Packages tab refreshes it too.
- `MainWindowViewModel` refers to tabs by position (`PackagesTabIndex`, and `2` for Statistics in `OnSelectedTabIndexChanged`): inserting a `TabItem` in `MainWindow.axaml` shifts them.
- The theme (`ThemeMode` in `settings.json`) is applied in `MainWindowViewModel`: `System` becomes `ThemeVariant.Default`, which follows the Windows theme. The header button switches between Light and Dark only (from `System`, to the opposite of the theme shown) and saves the choice; `System` comes back only by editing `settings.json`.

### Configuration files and the profile

- `ConfigurationFiles` (`Infrastructure/Configuration`) is the only place that names the files and folders next to the executable (`settings.json`, `services.json`, `logfiles.json`, `packages.json`, `profile-cache.json`, `deploy-state.json`, `logs\`, `locks\`) and the `SERVICESCHECKER_PROFILE` environment variable. A new file the application keeps there must also go into `ProtectedFileNames`, or a self-update overwrites or removes it.
- `packages.json` is edited by hand; `IPackagesConfigRepository` only reads it.
- Everything that lists or uses services, log files, package sources or deployments reads them through `IMergedConfigurationService`: profile entries plus local ones, with a reason for every rejected entry. The JSON repositories hold only the local entries; the view models use them to add, change or remove a local entry.
- `ProfileService` reads the profile with a timeout (`ProfileLoadOptions`) and falls back to `profile-cache.json`.
- The JSON repositories serialise access with a `SemaphoreSlim`. `AtomicFileWriter` writes through a temporary file that replaces the target, so another process (the window or the MCP server) never reads a partial file.
- `docs/examples/packages.example.json` and `profile.example.json` are loaded by `ExampleFilesTests`; keep them valid when the format changes.

### Docker

- `IDockerFeatureService` decides from `dockerMode` and the presence of the `docker` command whether Docker elements are shown; with `disabled`, `docker` is never run.
- The `docker` command runs only through `IDockerCommandRunner`. `DockerStorageService` reads the VHDX file and the disk directly.

### Operations: fetch, deploy, update, rollback

- `Infrastructure/Operations`: `PackageFetchService`, `DeploymentService`, `IOperationLock` (`FileOperationLock`, lock files in `locks\`, which keep the window and `--mcp` processes from running the same operation twice), `IDeployStateStore` (`JsonDeployStateStore`, the only code that reads or writes `deploy-state.json`) and `IOperationLog` (`FileOperationLog`, daily files in `logs\`).
- Operations return an `OperationReport` with codes and arguments, never texts, and put errors in the report instead of throwing. Cancellation is honoured only until programs are closed (`closeProcesses`) and services stopped; from then on a deployment always ends in a state where the files, the services and the deploy state agree with the report.
- `IProcessRunner.CloseAsync` closes programs of one installation only: `InstalledProcess` compares the resolved path of the executable with the install directory, and a process it cannot inspect or end is an error, never skipped.
- Codes are constants in `OperationCodes`, `PackageFetchCodes` and `DeploymentCodes` (Domain) and `McpCodes` (Mcp).

### Texts and resources

- New UI texts go into `src/ServicesChecker.UI/Resources/Strings.resx` (English) with a property in `Strings.cs`; `StringsTests` checks that every property has an entry. Texts that predate the resources are still hard-coded English in the views and view models (roadmap row SC-3).
- Report texts are the `Operation_`, `Step_`, `StepResult_`, `Message_` and `Status_` entries of the same file, formatted by `OperationTextFormatter` (`ReportTexts` in the UI). Every code needs its entry; `ReportTextsTests` checks that.
- The MCP project compiles the same `Strings.resx` into its own assembly (`ReportTextFormatter`), so the window and MCP results share one English text per code.

### MCP server

- The tools are declared in `ServicesCheckerTools`; their behaviour is in `McpToolService`, independent of the MCP library.
- Standard output carries protocol messages only: `McpServerHost` redirects `Console.Out` to standard error and logs there. Nothing reachable in MCP mode may write to standard output.
- Tools accept only names from the configuration, never paths or commands. Configured values, file content and command output in results go through `DisplayText.Escape`.
- `McpCallTracker` and `McpShutdownService` let a running call finish before the process exits.

### Windows specifics

- `WindowsServiceManager` uses `ServiceController` (Windows-only, guarded with `OperatingSystem.IsWindows()`). Starting and stopping return a `ServiceControlResult` with a `ServiceControlOutcome` (`AccessDenied`, `NotFound`, `Timeout`, ...) instead of throwing. Windows reports a service as stopped before its process has released its files, so `TryStopAsync` also waits for the process, and for those of the dependent services Windows stops with it (`ServiceProcesses`).
- `app.manifest` requests `asInvoker`: controlling services works only when the application, or the MCP client that starts `--mcp`, runs as administrator.
- `RestEndpointChecker` accepts any server certificate, so endpoints with self-signed certificates can be checked.

### Status colours

`Styles/Colors.axaml` defines the status colours and brushes; `StatusToColorConverter` repeats the same hex values in code, so change both together.

## Adding Code

- Service: interface in `Application/Interfaces/Services`, implementation in `Infrastructure` (`Services`, `Operations` or `Configuration`), registration in `AddInfrastructure()`. Async methods take a `CancellationToken`. Code with clocks or timers takes a `TimeProvider` (registered in `AddInfrastructure()`), so tests can control time.
- Repository: interface in `Application/Interfaces/Repositories`, JSON implementation in `Infrastructure/Persistence` with the file name from `ConfigurationFiles`.
- Tab: view model derived from `ViewModelBase`, registered in `App.ConfigureServices`, a constructor parameter and property of `MainWindowViewModel`, a `TabItem` in `MainWindow.axaml` (mind the tab positions noted under View models).
- Operation result or step: a code constant, its texts in `Strings.resx`, and the step in the operation's report.

## Testing

- xUnit, Moq and FluentAssertions. UI tests use `Avalonia.Headless.XUnit` (`[AvaloniaFact]` where a dispatcher is needed) and `FakeTimeProvider` from `Microsoft.Extensions.TimeProvider.Testing`.
- Every change comes with tests, and `dotnet test ServicesChecker.sln` passes before a commit. Test names follow `Subject_Condition_ExpectedResult`.
- Tests marked `Skip = "..."` are skipped everywhere, locally as well as in CI: most of `WindowsServiceManagerTests` and `DockerContainerManagerTests` (they need real services, Docker or administrator rights), the `CurrentTheme` tests in `MainWindowViewModelTests` (Avalonia dispatcher) and one cancellation test in `RestEndpointCheckerTests`.
- Cross-process tests (locks, deploy state, operation log, processes to close or kill) start `ServicesChecker.TestHelper`; its `Program.cs` lists the commands. `Mcp.Tests/Integration` starts the built `ServicesChecker.exe --mcp`, which is why that project builds the UI project without referencing its assembly.
- Acceptance scenarios run on the real service registration with configuration files in a temporary directory: `ScenarioE2ETests` (Infrastructure), `ScenarioUiTests` (UI) and `McpScenarioTests` (MCP).

## Documentation

- [README.md](README.md): user documentation, including configuration, the team profile, package sources and deployments, Docker modes and the MCP tools.
- [docs/roadmap.md](docs/roadmap.md): the project's tracker; each `SC-<n>` row is one piece of work.
- `docs/superpowers/`: specs, plans and reviews of roadmap rows.
- `docs/examples/`: example `packages.json` and team profile.
- `plan.md`, `docs/features.md` and `docs/test-plan.md` are early planning documents and do not describe the current code.
