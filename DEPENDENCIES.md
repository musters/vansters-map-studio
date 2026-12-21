# Dependency inventory

## Application

The WPF shell targets Windows 11 x64 and uses the installed .NET 10 Windows Desktop shared framework. The development SDK is pinned in [global.json](global.json). The application is framework-dependent. It ships no NuGet packages, separately supplied native libraries, fonts or artwork. WPF uses the machine's system fonts.

Map text uses installed families through DirectWrite. The provisional theme requests Segoe UI and lists Segoe UI, Arial, Segoe UI Symbol and Segoe UI Emoji as fallbacks. The [font report](docs/font-resolution.md) identifies versions and licence metadata per resolved face on the rendering machine. Review the applicable terms for each installed font. The application never redistributes a font file.

FFmpeg and ffprobe are user-installed programs for video only. The app invokes the configured executables for capability checks and MP4 export. Neither is bundled or downloaded. The local release checks used Gyan.dev 9.1 Essentials for both programs with libx264. Both executables reported GNU GPL version 3 or later via `-L`. Record the actual tools and review their terms for each release.

The CPU renderer calls Windows-provided Direct2D, WIC, DirectWrite and COM APIs. The [trial report](docs/rendering-trial.md) records system versions and the Segoe UI fingerprint. No system binaries or font files are bundled. No third-party rendering or GIS libraries are approved.

Infrastructure uses Windows-provided kernel32.dll and ntdll.dll for managed asset access. [NtCreateFile](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntcreatefile) opens each reference relative to an open project directory handle. [OBJ_DONT_REPARSE](https://learn.microsoft.com/en-us/windows/win32/api/ntdef/ns-ntdef-_object_attributes) rejects reparse traversal during that operation. This avoids checking a string and then opening a potentially changed path. Unsafe code is confined to the native bindings in ProjectAssets. No additional runtime package is required.

## Test packages

All entries below belong exclusively to VanstersMapStudio.Tests. The versions and content hashes are locked in [packages.lock.json](tests/VanstersMapStudio.Tests/packages.lock.json). The licence identifiers come from the restored package manifests and the [xunit.abstractions licence](https://github.com/xunit/abstractions.xunit/blob/main/license.txt).

| Package | Version | Licence | Reference |
| --- | --- | --- | --- |
| Microsoft.NET.Test.Sdk | 17.11.1 | MIT | Direct |
| xunit | 2.9.2 | Apache-2.0 | Direct |
| xunit.runner.visualstudio | 2.8.2 | Apache-2.0 | Direct |
| Microsoft.CodeCoverage | 17.11.1 | MIT | Transitive |
| Microsoft.TestPlatform.ObjectModel | 17.11.1 | MIT | Transitive |
| Microsoft.TestPlatform.TestHost | 17.11.1 | MIT | Transitive |
| Newtonsoft.Json | 13.0.1 | MIT | Transitive |
| xunit.abstractions | 2.0.3 | Apache-2.0 | Transitive |
| xunit.analyzers | 1.16.0 | Apache-2.0 | Transitive |
| xunit.assert | 2.9.2 | Apache-2.0 | Transitive |
| xunit.core | 2.9.2 | Apache-2.0 | Transitive |
| xunit.extensibility.core | 2.9.2 | Apache-2.0 | Transitive |
| xunit.extensibility.execution | 2.9.2 | Apache-2.0 | Transitive |

## Redistribution review

Exclude all test outputs, including native coverage tools, from application releases. If distributing test tooling separately, review the exact package contents and included notices first.

- [MIT](https://opensource.org/license/mit) requires retaining the copyright and permission notices with copies or substantial portions.
- [Apache-2.0](https://www.apache.org/licenses/LICENSE-2.0#redistribution) requires a licence copy, applicable notices and attribution, and prominent notices on modified files. Preserve relevant NOTICE content where supplied.
- Check bundled components separately, including ThirdPartyNotices.txt in Microsoft.CodeCoverage and Microsoft.TestPlatform.TestHost. A package's top-level licence alone does not establish redistribution rights for every included file.

## Changing dependencies

1. Keep production free of direct third-party package references. Obtain approval before introducing any new third-party component. Record its purpose, alternatives, version, source, licence and distribution obligations. Review native files and fonts separately.
2. For an intentional dependency change, update the project and run `dotnet restore --force-evaluate -p:RestoreLockedMode=false` from the repository root. Inspect the changes in every lock file, including transitive packages and hashes. Update this inventory in the same change.
3. Run `dotnet restore --locked-mode`, `dotnet build` and `dotnet test`. Normal restores use locked mode. Investigate unexpected differences before regenerating any lock.
4. Before release, compare the actual files to the approved inventory and include required notices. Block release for any unreviewed package, binary or font.
