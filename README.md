# Vansters Map Studio

Vansters Map Studio is a Windows desktop app for turning recorded GPS tracks into animated route introductions and landmark minimaps for DaVinci Resolve.

**Current status:** The first development build opens a WPF window displaying the application name. GPX import, map editing, rendering and export are planned. You can build and run the shell without GPS data, map assets, FFmpeg or Resolve.

## Build and run

Use Windows 11 x64 and the **.NET SDK 10.0.402**. [global.json](global.json) pins this exact version and disables SDK roll-forward. The first build may need network access to restore the test packages.

From PowerShell in the repository root, run

```powershell
dotnet --version
dotnet build
dotnet test
dotnet run --project src/VanstersMapStudio
```

The startup test loads the compiled WPF window on an x64 process and checks its title and content. The last command opens the application. Close the window to exit.

If the SDK cannot be found, run `dotnet --list-sdks` and check for the version pinned in `global.json`. To work in an IDE, open [VanstersMapStudio.slnx](VanstersMapStudio.slnx).

## Planned first release

1. Import a recorded GPX track and preserve its original samples and segment gaps.
2. Display the route on a plain background or a licensed, georeferenced local map.
3. Add landmarks by selecting a route position, coordinates or distance. On a return trip, choose which visit to the same location should reveal the landmark.
4. Preview a 10–15 second intro. A marker follows the route, the travelled line turns from gray to red, and labelled stars appear along the way.
5. Save the project and its managed assets together, then export the graphics for Resolve.

| Planned output | Use in Resolve |
| --- | --- |
| H.264 MP4 at 1080p or 4K UHD | Play the full route introduction. |
| Transparent PNG | Place a landmark minimap over footage and set its duration in the editor. |
| Numbered RGBA PNG sequence | Import lossless frames as an image sequence. |

Video export will use user-installed FFmpeg for encoding and ffprobe for inspection. Editing and PNG export will work without either tool. Transparent video is deferred.

## Architecture and privacy

The C# and WPF shell uses MVVM with no NuGet package references. The window in `Views` binds to `MainWindowViewModel` in `ViewModels`. Shared property notification support lives in `Core`. Add domain data in `Models` and application services in `Services` as features need them. Only the test project references xUnit and test tooling.

The planned architecture separates the WPF interface from geographic calculations, rendering and export. Preview and export will evaluate the same scene at a given frame. The first rendering trial will use Direct2D, Windows Imaging Component (WIC) and DirectWrite.

GPS processing, map assets and exports will stay on the device. Keep personal recordings and licensed maps outside the repository or in the ignored `local/` directory at its root. Use synthetic data for shared test fixtures.

## Repository guide

| Path | Purpose |
| --- | --- |
| [src/VanstersMapStudio](src/VanstersMapStudio/) | WPF application and [version number](src/VanstersMapStudio/VanstersMapStudio.csproj) |
| [tests/VanstersMapStudio.Tests](tests/VanstersMapStudio.Tests/) | Automated tests |
| [BACKLOG.md](BACKLOG.md) | Product requirements, dependency order and acceptance criteria |
| [DEPENDENCIES.md](DEPENDENCIES.md) | Locked package versions, licences and dependency review |
| [AGENTS.md](AGENTS.md) | Engineering and verification instructions |

## License

The project is distributed under the [MIT License](LICENSE). Check the usage rights and attribution requirements for any map data or artwork you supply.
