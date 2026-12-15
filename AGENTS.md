# Vansters Map Studio

Native Windows 11 x64 desktop application using C#, .NET 10 LTS, WPF and MVVM. GPS, maps, rendering and exports stay local. No telemetry or uploads.

## Implementation contract

- Read BACKLOG.md in full before editing. It governs product scope, architecture, dependencies and acceptance. Inspect existing code and tests first.
- Implement one requirement at a time in dependency order. Keep IDs stable. Leave incomplete requirements open, including those awaiting later integration or manual acceptance.
- Document rationale before changing architecture or dependencies. Keep business logic out of code-behind and WPF out of the domain and export renderer.
- Use first-party MVVM helpers and manual dependency injection. No CommunityToolkit.Mvvm. No direct third-party NuGet references in production projects. No NuGet packages in the WPF app. xUnit and related test packages are allowed only in VanstersMapStudio.Tests.
- Prefer .NET and Windows APIs. No unlicensed code. Obtain explicit consent before introducing any new third-party component, including through another project. SkiaSharp, ProjNet and NetTopologySuite are unapproved. User-installed FFmpeg and ffprobe are approved as external tools only. Do not bundle or download them.
- Keep Help and README synchronized with user-facing changes. Version lives in VanstersMapStudio.csproj (<Version>).

## Engineering and review

- Use nullable references, named constants, invariant serialization, cancellation for long operations and explicit disposal of native resources.
- Review correctness, races, UI responsiveness, bitmap and frame-buffer lifetime, memory bounds, process cleanup, GPS privacy and safe writes. Perform a second review against requirements and acceptance criteria.
- Settings Save must validate the proposed values, prepare required folders and persist successfully before replacing live AppSettings. Preserve prior settings on failure.
- Protect original assets, project data and existing exports. Apply the shared export safeguards to every format. No placeholder success or silent data loss.

## Verification

- Add tests with each implementation. Build and run dotnet test from the repository root after every build or code change. Record manual checks separately. Report skips and failures explicitly.
- Update backlog status only after implementation, tests and applicable manual checks are complete.

## Out of scope

No installer or MSIX without an explicit request. Transparent video is deferred. Transparent PNG output remains in scope.
