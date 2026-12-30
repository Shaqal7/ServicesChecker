# Services Checker

A modern Windows desktop application for monitoring and managing Windows services, REST endpoints, log files, and Docker storage, and for fetching and deploying application packages.

![.NET Version](https://img.shields.io/badge/.NET-10.0-blue)
![Avalonia](https://img.shields.io/badge/Avalonia-11.2.3-purple)
![License](https://img.shields.io/badge/license-MIT-green)

## 🎯 Overview

**ServicesChecker** is a cross-platform desktop application built with Avalonia UI and .NET 10, designed to help developers and system administrators monitor and manage various system resources from a single, intuitive interface. The application follows Clean Architecture principles and implements modern MVVM patterns using CommunityToolkit.Mvvm source generators.

## ✨ Features

### 🔧 Services Management
- **Monitor Windows Services** - Real-time status tracking of Windows services
- **Monitor REST Endpoints** - Check availability and health of HTTP/REST APIs
- **Service Control** - Start, stop, and restart services with context menu actions
- **Smart Filtering** - Filter services by name and connection type
- **Docker Container Switching** - Easily switch between Docker containers
- **Auto-refresh** - Automatic status updates every 5 seconds

### 📦 Packages and Deployments
- **Fetch packages** from local or network folders into a working folder
- **Deploy** them over an installation: stop services, back up, copy, run a command, start services, check endpoints
- **Roll back** to the installation from before a deployment
- **Team profile** - share services, log files, package sources and deployments in one JSON file
- **MCP server** - let an MCP client check status and run the same operations

### 📄 Log File Management
- **Track Log Files** - Monitor multiple log file locations
- **Status Indicators** - Visual indicators for file existence
- **File Operations** - Delete files directly from the application
- **Persistent Tracking** - Maintain tracking even after file deletion
- **Browse & Add** - Easy file browser integration

### 📊 Docker Storage Statistics
- **Docker Desktop Status** - Check if Docker Desktop is installed
- **VHDX File Monitoring** - Track Docker virtual hard disk size and location
- **Disk Space Analysis** - Real-time disk space usage with progress visualization
- **Low Space Warnings** - Automatic alerts when disk space falls below 50GB
- **Auto-refresh** - Updates every 30 seconds

### 🎨 User Interface
- **Modern Fluent Design** - Beautiful, modern UI with Fluent theme
- **Dark/Light Mode** - Full theme support with automatic system detection
- **Responsive Layout** - Adaptive interface for different screen sizes
- **Tabbed Interface** - Organized tabs for Services, Configuration, and Statistics
- **Self-Update** - Checks GitHub for a new release at start-up and every 4 hours

## 🏗️ Architecture

The application follows **Clean Architecture** principles with clear separation of concerns:

```
ServicesChecker/
├── Domain/          # Core entities, enums (zero dependencies)
├── Application/     # Interfaces, use cases
├── Infrastructure/  # Implementations (Windows APIs, Docker CLI, file system, deployment operations)
├── Mcp/             # MCP server (ServicesChecker.exe --mcp), no Avalonia dependency
└── UI/              # Avalonia Views & ViewModels
```

### Technology Stack

- **UI Framework**: Avalonia UI 11.2.3
- **Runtime**: .NET 10.0
- **MVVM**: CommunityToolkit.Mvvm 8.4.0 (with source generators)
- **Dependency Injection**: Microsoft.Extensions.DependencyInjection
- **Service Management**: System.ServiceProcess.ServiceController
- **Theme**: Avalonia.Themes.Fluent

## 📋 Requirements

- **Operating System**: Windows 10/11 (for Windows service management features)
- **.NET SDK**: 10.0 or higher
- **Docker Desktop**: (Optional) Required for Docker-related features
- **Administrator Privileges**: Required for starting/stopping Windows services

## 🚀 Getting Started

### Installation

1. **Clone the repository**
   ```bash
   git clone https://github.com/Shaqal7/ServicesChecker.git
   cd ServicesChecker
   ```

2. **Restore dependencies**
   ```bash
   dotnet restore ServicesChecker.sln
   ```

3. **Build the solution**
   ```bash
   dotnet build ServicesChecker.sln
   ```

4. **Run the application**
   ```bash
   dotnet run --project src/ServicesChecker.UI
   ```

### Building for Release

```bash
dotnet build ServicesChecker.sln -c Release
```

### Cleaning Build Artifacts

```bash
dotnet clean ServicesChecker.sln
```

## 📖 Usage

### Services Tab

1. **Monitor Services**: View real-time status of configured Windows services and REST endpoints
2. **Control Services**: Right-click on a service to access Start/Stop/Restart options
3. **Filter Services**: Use the filter box to search by service name
4. **Switch Containers**: Select different Docker containers from the dropdown menu

The list is the merged configuration; the **Source** column says where each entry comes from (`Profile`, `Local` or `Local (overrides profile)`).

### Packages Tab

Lists the package sources and deployments from the [configuration](#-configuration), the fetched and deployed versions and the report of the last operation.

- **Fetch** / **Fetch all** - download the newest package of a source (see [fetching](#fetching)). One **Force** check box applies to both.
- **Deploy** - install the fetched package (see [deploying](#deploying)).
- **Update** - fetch and deploy in one operation.
- **Roll back** - restore the installation from the latest backup.
- **Refresh** - read the configuration and the state again.

Deploy, Update and Roll back ask for confirmation first. The confirmation shows the installation folder, the services that will be stopped, the processes that may be killed, the package (for Deploy the fetched version that will be copied, for Update the source it is fetched from) and the command run after copying. If the configuration changes before you confirm, or the source is fetched again before a confirmed Deploy starts (any fetch that replaces the package counts, also of a `wholeFolder` source and a forced one), nothing is run. When `deploy-state.json` does not record the fetched package (a fetch replaced it but could not save the state, or the state file was lost), Deploy from this tab is refused until the source is fetched again. A deployment can be cancelled only until its first service is stopped.

While an operation started on this tab runs, closing the window asks whether to close when it has finished, and a self-update is postponed.

### Configuration Tab

1. **Add Log Files**: Click "Browse" to add log file paths to monitor
2. **Track Status**: See if files exist or are missing with visual indicators
3. **Delete Files**: Remove files from disk with the delete action. This also works for log files listed by the profile. **Delete All From Disk**, and deleting a file listed by the profile, first show the files and ask for confirmation.
4. **Team profile and settings**: Set the profile file, the working folder for package downloads and the Docker mode, then **Save settings**. **Refresh profile** reads the profile again. The profile state and rejected configuration entries are shown here.

### Statistics Tab

1. **View Docker Status**: Check if Docker Desktop is installed
2. **Monitor Storage**: See VHDX file size and location
3. **Check Disk Space**: View available disk space with progress bar
4. **Warnings**: Get notified when disk space is low

## ⚙️ Configuration

### Files next to the executable

| File or folder | Content | Written by |
|---|---|---|
| `settings.json` | theme, window state, selected container, `profilePath`, `packagesRoot`, `dockerMode` | application |
| `services.json`, `logfiles.json` | local services and log files | application |
| `packages.json` | local `packageSources` and `deployments` | you (by hand) |
| `profile-cache.json` | last good copy of the profile | application |
| `deploy-state.json` | fetched and deployed versions, deployed files, backups | application |
| `logs\` | operation log, `operations-<yyyyMMdd>.log`, kept for 14 days | application |
| `locks\` | lock files of running operations | application |

A self-update does not overwrite these files and folders.

New settings, all optional:

| Setting | Default | Meaning |
|---|---|---|
| `profilePath` | none | absolute path (local or UNC) of the team profile |
| `packagesRoot` | none | absolute working folder; without it fetching and deploying are blocked |
| `dockerMode` | `auto` | `auto`, `enabled` or `disabled`, see [Docker](#docker) |

### Team profile

A profile is a JSON file with the optional sections `services`, `logFiles`, `packageSources` and `deployments`; see [profile.example.json](docs/examples/profile.example.json). `schemaVersion` defaults to 1, and a profile with a newer version is rejected.

> ⚠️ **Only use a profile you trust.** It is a shared file that can run commands on your machine (`postDeploy`), close and kill processes (`closeProcesses`, `killOnStopTimeout`), stop services, choose the folders that deployments write into and the packages that go there, and list log files that the application can delete. Keep it where only trusted people can write.

- The `SERVICESCHECKER_PROFILE` environment variable, when not empty, takes precedence over `profilePath`. A relative path is ignored.
- The window reads the profile at start, on **Save settings** and on **Refresh profile**. The MCP server reads it on every tool call.
- When the file cannot be read within 10 seconds, is not valid JSON or has a newer schema, the cached copy of the same path is used and marked with its date. Without a copy only local entries are available.
- Local entries are added to the profile entries. A local entry with the same key (`name`; `filePath` for log files, both ignoring case) replaces the profile entry as a whole.
- Profile entries cannot be removed in the application. To change one, add a local entry with the same key.
- An invalid or duplicate entry is rejected with a reason; the others keep working.

In the profile the service `type` is `windowsService` or `restEndpoint`; the `name` of a REST endpoint is its address. The local `services.json` accepts the same names (ignoring case) and also the numbers `0` (`windowsService`) and `1` (`restEndpoint`); the application writes numbers when it saves the file. An entry of `services.json` with an unknown value is rejected with a reason and stays in the file as written. A log file needs `filePath`; without `fileName` it is listed under the file name of the path. In the profile, `filePath` must be an absolute path without `.` or `..` segments, and neither `filePath` nor `fileName` may contain control or formatting characters; any other entry is rejected with a reason. The deletion confirmation shows each file by its full path, with such characters written as `[U+XXXX]`.

### Package sources and deployments

Put local entries in `packages.json` next to the executable; see [packages.example.json](docs/examples/packages.example.json). Backslashes must be doubled in JSON.

**`packageSources`**

| Field | Required | Default | Meaning |
|---|---|---|---|
| `name` | yes | - | unique name |
| `source` | yes | - | absolute folder path, local or UNC |
| `pick` | yes | - | `newestFolder`, `newestFile` or `wholeFolder` |
| `pattern` | no | `*` for folders, `*.zip` for files | candidate name pattern (top level only) |
| `orderBy` | no | `created` for folders, `modified` for files | `created`, `modified` or `name` (the newest or last wins) |
| `inner` | no | - | with `newestFolder`: pattern of the file taken from the picked folder |
| `action` | yes | - | `copy` or `extract` (needs a `.zip` from `newestFile` or `inner`) |
| `target` | yes | - | folder under `packagesRoot`: relative, no `..`, not starting with `_`, not nested in another target |

**`deployments`**

| Field | Required | Default | Meaning |
|---|---|---|---|
| `name` | yes | - | unique name |
| `from` | yes | - | name of a package source (local or from the profile) |
| `installDir` | yes | - | absolute path of an existing folder |
| `closeProcesses` | no | none | file names of programs (`AppA.exe`) closed before the services are stopped, only when they run from `installDir`; see [Deploying](#deploying) |
| `stopServices` | no | none | Windows services, stopped in this order and started in reverse |
| `stopTimeoutSeconds` / `startTimeoutSeconds` | no | 120 | per service |
| `killOnStopTimeout` | no | none | process names killed when a service does not stop, or its process does not end, in time |
| `excludeDirs` | no | none | package folders not copied; `*` means no subfolders |
| `excludeFiles` | no | none | package files not copied |
| `compareFiles` | no | none | files compared instead of overwritten |
| `postDeploy` | no | - | `command` (absolute path), `args`, `timeoutSeconds` (600); runs in `installDir` |
| `verifyEndpoints` | no | none | addresses that must answer 2xx after the start |
| `verifyTimeoutSeconds` | no | 120 | time allowed for each address |
| `keepBackups` | no | 2 | number of backups kept |

Patterns use `*` and `?`, ignore case and are **matched from the package root**: `app.config` is only the file in the root, `*.config` matches at any depth. Excluding a folder also excludes its subfolders.

> ⚠️ When a compared file differs, its changed lines are written to the operation log and returned in MCP responses, **so secrets in compared configuration files are exposed there**. Binary files get no line differences; long lines are cut to 500 characters.

### Fetching

The newest matching package is prepared in `packagesRoot\_staging` and replaces `packagesRoot\<target>` only after full success; a failure or cancellation leaves the previous one. A source that is already fetched is reported as up to date unless forced. A `wholeFolder` source has no version, so it is always fetched again. A target reached through a junction or symbolic link, and a ZIP entry leading outside its folder, are refused.

### Deploying

1. Everything is checked first (folders, programs to close, services, command, rights); on an error nothing changes.
2. The programs of `closeProcesses` that run from `installDir` or its subfolders are closed, then the services are stopped; the files are touched only when the processes of these services, and of services that depend on them, have ended too. Not waited for: a process shared by several services, one that may not be opened, and one of a service stopped outside the application. A backup of the files about to change is written to `packagesRoot\_backups`.
3. Package files are copied over the installation. Files that an earlier deployment installed and the package no longer contains are moved to the backup. Other local files are not touched. A compared file that is missing is copied.
4. If copying fails, or the deploy state cannot be saved afterwards, the installation is restored (`RolledBack`).
5. The `postDeploy` command runs. If it fails or times out, **the services stay stopped**.
6. All `stopServices` are started (also ones that were stopped before) and the endpoints are checked. A service or endpoint that does not come up gives a `Warning`.

An open program locks its files, so list the programs of the installation in `closeProcesses`. Each one is asked to close its main window and is **killed** when it still runs after 15 seconds. A program without a window to ask, or with a dialog open, may be killed at once. **Unsaved work in it is lost**; the confirmation in the window names the programs, an MCP client gets no such question. The same program running from another folder is left alone, also when `installDir` contains a junction that leads to that folder. When a program cannot be closed, the operation fails before the services and files are touched. Closed programs are not started again. A roll back closes them too; a skipped deploy closes nothing.

A deploy without force is **skipped** only when the fetched package is the last successfully deployed one *and* the installation still holds it from a successful run. The "Newer package fetched" mark follows the same rule. A `wholeFolder` source has no version, so **Deploy and Update on it always deploy, stopping the services**.

If a run was interrupted or could not restore the files, the next deployment is refused until you **Roll back**. A roll back restores the files from before the deployment and removes the backup it used.

Operations on the same source or deployment never run twice at once, whether started in the window or through MCP from the same installation: the second one fails immediately. Stopping and starting services needs administrator rights, and so does closing a program that runs as administrator.

### Docker

| Mode | Behaviour |
|---|---|
| `disabled` | no Docker elements, `docker` is never run |
| `auto` | like `disabled` when the `docker` command is not found, otherwise like `enabled` |
| `enabled` | Docker elements are shown; a message replaces the container list when Docker does not run |

## 🤖 MCP Server

`ServicesChecker.exe --mcp` runs without a window as an MCP server over standard input and output, using the same configuration as the application. Register it, for example in Claude Code:

```bash
claude mcp add servicechecker -- "<path>\ServicesChecker.exe" --mcp
```

The server has the rights of the client process that starts it: controlling Windows services needs a client run as administrator.

| Tool | Arguments | Does |
|---|---|---|
| `get_status` | - | services and endpoints with status, log files (name and path, not their content), sources, deployments, profile state, rejected entries |
| `start_service`, `stop_service` | `name` | controls a configured Windows service; refused while a deployment that stops it is busy |
| `fetch_packages` | `names` (optional), `force` | fetches the listed or all sources |
| `deploy`, `update` | `name`, `force` | deploys, or fetches and deploys |
| `rollback` | `name` | restores the latest backup |

Tools accept only names from the configuration, never paths or commands. In every result and progress message, control and formatting characters and unpaired surrogates of configured values, file content and command output are written as `[U+XXXX]` (tabs of file content and command output are kept). All tools except `get_status` are marked destructive. An operation that has started runs to its end even if the client cancels or disconnects. Every call is written to the operation log, including `get_status`, so frequent polling makes the log grow. The working folder is set in the application, on the Configuration tab.

While an MCP server of the same executable is running, the application postpones its self-update; close the client session first.

## 🛠️ Development

### Project Structure

```
src/
├── ServicesChecker.Domain/          # Core business entities and enums
│   ├── Entities/                    # ServiceInfo, LogFileInfo, DockerStorageInfo, etc.
│   └── Enums/                       # ServiceStatus, ServiceType, ThemeMode
│
├── ServicesChecker.Application/     # Business logic interfaces
│   └── Interfaces/
│       ├── Services/                # Service abstractions
│       └── Repositories/            # Repository abstractions
│
├── ServicesChecker.Infrastructure/  # External concerns implementation
│   ├── Services/                    # Windows API, Docker CLI, HTTP clients
│   ├── Persistence/                 # JSON repositories
│   ├── Configuration/               # Team profile, validation, merging
│   ├── Operations/                  # Fetch, deploy, locks, state, operation log
│   └── DependencyInjection/         # DI configuration
│
├── ServicesChecker.Mcp/             # MCP server mode
│
└── ServicesChecker.UI/              # Avalonia UI layer
    ├── ViewModels/                  # MVVM ViewModels with CommunityToolkit
    ├── Views/                       # AXAML views
    └── Converters/                  # Value converters
```

### Adding New Features

1. **Define entities** in `Domain` layer
2. **Create interfaces** in `Application` layer
3. **Implement services** in `Infrastructure` layer
4. **Register in DI** container via `InfrastructureServiceExtensions`
5. **Create ViewModels** using `[ObservableProperty]` and `[RelayCommand]` attributes
6. **Build views** in Avalonia AXAML

### MVVM Pattern

ViewModels leverage CommunityToolkit.Mvvm source generators for clean code:

```csharp
public partial class MyViewModel : ObservableObject
{
    [ObservableProperty]
    private string _myProperty = string.Empty;

    [RelayCommand]
    private async Task MyCommandAsync()
    {
        // Implementation
    }
}
```

## 🤝 Contributing

Contributions are welcome! Please feel free to submit a Pull Request. For major changes, please open an issue first to discuss what you would like to change.

1. Fork the repository
2. Create your feature branch (`git checkout -b feature/AmazingFeature`)
3. Commit your changes (`git commit -m 'Add some AmazingFeature'`)
4. Push to the branch (`git push origin feature/AmazingFeature`)
5. Open a Pull Request

## 📝 License

This project is licensed under the MIT License - see the LICENSE file for details.

## 🙏 Acknowledgments

- Built with [Avalonia UI](https://avaloniaui.net/) - A cross-platform UI framework
- Uses [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) for MVVM implementation
- Clean Architecture principles inspired by [Jason Taylor](https://github.com/jasontaylordev)

## 📞 Contact

Project Link: [https://github.com/Shaqal7/ServicesChecker](https://github.com/Shaqal7/ServicesChecker)

---

Made with ❤️ using .NET and Avalonia
