# Vansters Map Studio — Product and Engineering Backlog

Version 1.2 | Planning baseline | Windows 11 x64

## Objective

Build a local-first native desktop application for Vanny Vansters. Turn recorded GPS tracks into geographically accurate 10–15 second animated introductions and landmark minimaps for DaVinci Resolve. Show the route in gray, turn the travelled portion red, move an activity marker and reveal labelled landmark stars. Start with hiking and support canoeing and road trips through the same engine.

## Architectural decisions and constraints

- C# and .NET 10 LTS with WPF, first-party MVVM helpers and a manual composition root. Pin the SDK in global.json, initially 10.0.402. No CommunityToolkit.Mvvm, browser runtime, cloud dependency, telemetry or required AI.
- Use VanstersMapStudio.slnx with production projects under src and VanstersMapStudio.Tests under tests. Introduce projects as needed. VanstersMapStudio is the WPF shell. Core owns domain models, contracts, geography and deterministic scene evaluation. Infrastructure, Rendering and Export depend on Core and communicate through contracts. The shell composes them. No WPF or renderer-specific types in Core.
- Prefer .NET and Windows APIs. No NuGet packages in the WPF app or direct third-party NuGet references in production. Pin xUnit and related test packages only in VanstersMapStudio.Tests. No unlicensed code. Document need, alternatives, compatibility and licensing and obtain explicit consent before any new third-party dependency. SkiaSharp, NetTopologySuite and ProjNet are unapproved.
- The selected CPU backend under REQ-005 uses Direct2D software rendering to WIC bitmaps and DirectWrite for text behind IFrameRenderer. These Windows APIs support offscreen rendering without adding a runtime package. The [trial](docs/rendering-trial.md) records offscreen output, resource lifetime, fidelity and 4K cost. WPF will display preview frames. GPU rendering and hardware encoding are independent optional optimizations.
- Use user-installed FFmpeg for video encoding and ffprobe for inspection. Do not download or redistribute either. Editing and PNG output must work without these tools.
- Preview and export share one scene evaluator. WGS84 longitude then latitude, double precision, distances in metres, UTC timestamps, rational frame rates, zero-based integer frames and physical output pixels. Start with local WGS84 UTM. Persist zone and hemisphere.
- Use a portable folder containing a versioned JSON .vmsproj document and managed Assets with relative references, hashes and provenance. Preserve originals. Keep application preferences and disposable caches separate.
- Use recorded GPX first. No assumed rights to official Nastawgan Trails GPX. Never scrape public map tiles. Review dataset-specific terms, including https://www.openstreetmap.org/copyright and https://open.canada.ca/en/open-government-licence-canada where relevant.
- Use synthetic fixtures until real Hermit Lake data and permissions are available. Brand artwork, final FPS, GPU model and Resolve edition remain unconfirmed.

## Implementation contract

Read this entire file and AGENTS.md before editing. Inspect existing code and tests. Work on one requirement at a time in dependency order. Document rationale before architectural changes. Append stable IDs without renumbering. Do not implement unrelated later features. No placeholder successes or silent data loss. Use nullable references, invariant serialization, async cancellation and explicit disposal of native resources.

Add tests with each implementation, build, run dotnet test from the repository root after every build or code change, review twice and keep Help and README current. Record manual checks separately. Leave each item open until implementation, tests and all applicable acceptance checks pass. Skipped integration tests do not prove acceptance.

Dependencies govern implementation order. Later acceptance checks can keep an implemented foundation open without blocking work that consumes its tested capabilities. REQ-013 covers the full round trip including REQ-012 and later models. REQ-037 awaits intro and minimap exports. REQ-104 awaits the complete UI workflow. REQ-129 uses test output adapters first and stays open through format-specific failure tests. Verify REQ-089 and REQ-092 in Resolve under REQ-113. For requirements with no listed prerequisites, follow the milestone order and applicable cross-cutting constraints. Implementation prerequisites do not imply runtime dependencies on video tools for PNG output. Apply privacy, accessibility, error handling, testing and documentation throughout.

## Delivery sequence

P0 is the first usable release. P1 covers follow-up improvements and P2 optional work. Each number below is the suffix of a stable REQ ID. Read each row left to right, one requirement at a time. The sequence covers each P0 item once. The final verification row closes work developed throughout the earlier milestones.

| Milestone | P0 implementation or verification order |
| --- | --- |
| Desktop and engineering foundations | 001 → 008 → 002 → 003 → 004 → 009 → 010 → 020 → 121 |
| Tolerances and native rendering, geography and video trials | 125 → 005 → 006 → 046 → 007 → 088 → 093 → 094 |
| Portable project and safe storage | 049 → 050 → 011 → 038 → 039 → 120 → 015 → 013 → 118 → 016 → 012 → 119 → 122 → 017 |
| Recorded route and geographic bounds | 021 → 024 → 025 → 026 → 027 → 028 → 029 → 034 |
| Route-only preview and styling | 047 → 048 → 051 → 052 → 053 → 124 → 056 → 059 → 060 → 037 |
| Deterministic timeline and workspace | 067 → 085 → 068 → 069 → 086 → 087 → 073 → 074 → 104 |
| Licensed maps and attribution | 036 → 022 → 040 → 041 |
| Landmarks and minimaps | 061 → 062 → 076 → 064 → 065 → 077 → 063 → 078 → 079 → 081 → 082 → 084 → 123 |
| Shared export safeguards | 126 → 128 → 095 → 096 → 097 → 098 → 099 → 101 → 129 |
| User-facing output formats | 092 → 091 → 089 |
| Workflow, quality and release verification | 105 → 107 → 108 → 110 → 111 → 112 → 113 → 114 → 117 |

Keep verification evidence under the relevant item. Revisit deferred acceptance checks as soon as the required workflow exists.

## First-release output plan

| Deliverable | How it is used | Required tools at runtime |
| --- | --- | --- |
| Opaque H.264 MP4 intro (REQ-089) | 10–15 seconds, including a 3840×2160 UHD preset | User-installed FFmpeg encodes and decodes test samples. User-installed ffprobe inspects the finished stream. |
| Transparent landmark PNG (REQ-092) | One still per manual export. Place bottom left and set the duration in Resolve. | Built-in Windows APIs |
| PNG sequence (REQ-091) | Lossless, numbered RGBA frames for manual import as an image sequence | Built-in Windows APIs |

Transparent PNG support is required in P0. Animated minimap controls (REQ-080) and batch generation (REQ-083) are P1. Transparent MOV video (REQ-090) is P2. None of these later features gates the P0 workflow.

### Starting points for H.264 evaluation

Use these as comparison cases for REQ-085, REQ-089 and REQ-128. They are provisional targets for testing, independent of the final timeline FPS. A quality-based encode can vary with scene complexity.

| Profile | Pixels | Target video bitrate | Estimated video payload for 15 seconds |
| --- | --- | --- | --- |
| HD draft | 1920×1080 | 8 Mb/s | 15 MB |
| HD high quality | 1920×1080 | 16 Mb/s | 30 MB |
| UHD draft | 3840×2160 | 20 Mb/s | 37.5 MB |
| UHD high quality | 3840×2160 | 40 Mb/s | 75 MB |
| UHD very high quality | 3840×2160 | 60 Mb/s | 112.5 MB |

Estimate decimal MB as target Mb/s × seconds ÷ 8, excluding container overhead. Compare fine text, red strokes and file size on a representative map before selecting defaults. Report working memory separately in MiB.

The release demonstration includes save/reopen, gray-to-red animation, landmark stars, a licensed local raster and a route-only run. Verify the intro and transparent minimap in Resolve. No paid map service is required.

## Architecture and engineering

### REQ-001 --- Windows desktop application

**Priority:** P0\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Target Windows 11 x64 using WPF and C# on .NET 10 LTS; use SDK-style projects and pin SDK via global.json.

**Acceptance criteria:**

- [ ] dotnet build and dotnet run succeed on a clean Windows 11 development machine; no browser runtime required.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (2026-12-15)** — Windows 11 x64, SDK 10.0.402. Repository and fresh source copy both built without warnings and passed the x64 WPF startup test. Automated dotnet run --no-build check found the expected window and closed it with exit code 0. A fresh GitHub clone of 5fbd763 on the same Windows 11 host also passed build, test and launch with exit code 0. Independent clean-machine verification remains pending. No manual checks recorded.

### REQ-002 --- MVVM separation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-001

**Requirement:** Use Core, Models, Services, ViewModels and Views with first-party MVVM helpers and xUnit tests. Keep business logic outside code-behind.

**Acceptance criteria:**

- [x] View models can be instantiated and tested without opening a window; code-behind is limited to view concerns.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — Five tests passed, including view model construction without WPF startup, property notifications and compiled XAML bindings. The application launched through Views/MainWindow.xaml and closed with exit code 0. Code-behind only initializes the view.

### REQ-003 --- Solution boundaries

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-002

**Requirement:** Separate desktop UI, domain and geographic logic, infrastructure, rendering, export and tests as described above. Keep domain code independent of WPF.

**Acceptance criteria:**

- [x] Dependency graph has no cycles; domain tests run without UI initialization.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — Locked restore and the six-project build succeeded. All ten tests passed. The isolated Core assembly check passed without starting WPF. Reference checks cover all five production projects. Domain feature tests will follow their implementations.

### REQ-004 --- Dependency injection

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-003

**Requirement:** Register services at composition root with explicit lifetimes; inject interfaces for storage, rendering and export.

**Acceptance criteria:**

- [x] Tests replace services with fakes without global mutable state.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — All 15 tests passed. Fake storage, preview and export capabilities were independently injected without opening a window. Separate compositions isolate state and each window receives a new view model. The shell launched and closed with exit code 0. Default registrations report unavailable capabilities until their operational requirements are implemented.

### REQ-005 --- Rendering abstraction

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-003, REQ-008, REQ-125

**Requirement:** Define IFrameRenderer for immutable scene, camera, output size and frame state. Test Direct2D software rendering into WIC bitmaps with DirectWrite text. Document results before selecting a backend.

**Acceptance criteria:**

- [x] Render a synthetic route, raster and text to an offscreen bitmap without WPF. Check repeated rendering, resource disposal, 4K pixel dimensions and text fidelity against documented tolerances. The renderer can change without changing the project model.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Native CPU rendering trial](docs/rendering-trial.md) records independent WPF-free runs at 960 × 720 and 3840 × 2160 with identical repeated pixels, text coverage, resource measurements and failure recovery. Release build passed with zero warnings and all 68 tests passed. Direct2D, WIC and DirectWrite selected as the CPU backend. Editor integration and full golden-frame regression remain separate.

### REQ-006 --- GIS abstraction

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-003, REQ-125

**Requirement:** Isolate coordinate transforms and spatial operations. Use explicit CRS and axis ordering. Start with first-party WGS84 and local UTM support.

**Acceptance criteria:**

- [x] Known control points project correctly and domain does not depend on a tile provider.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — The [fixed-zone WGS84 transform](docs/accuracy.md#local-wgs84-transform) passed independent forward and inverse controls, invalid-input checks and 1,800 round trips. Core has no provider or package dependency. Locked restore and Release build passed with all 84 tests. Project integration remains under REQ-046.

### REQ-007 --- Encoder abstraction

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-003, REQ-008

**Requirement:** Define IVideoEncoder and implement an external FFmpeg process adapter. Use explicit arguments, drain diagnostics without blocking, propagate process errors and dispose streams and processes. Support CPU encoding without a GPU.

**Acceptance criteria:**

- [x] Fake encoder tests cover frame order, early exit and failure. A real encoder receives frames in order. A nonzero exit cannot publish output. Redact paths and GPS data in diagnostics.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

Verification: EncoderTests covered frame order, blocked pipes, cancellation, failed input, early termination, diagnostic privacy and preservation of existing output. Local FFmpeg N-92722-gf22fcd4483 with libx264 encoded three 32x32 frames at 30000/1001 fps. Decoding confirmed blue, green and red in order. All 104 Release tests passed with no skips.

### REQ-008 --- Dependency governance

**Priority:** P0\
**Status:** Complete\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Pin NuGet versions and record package, native binary and font licences; prefer permissive libraries.

**Acceptance criteria:**

- [x] Third-party inventory identifies versions, licences and redistribution obligations; no unreviewed dependency ships.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Dependency inventory](DEPENDENCIES.md) covers all 13 test packages. Locked restore and build passed with no warnings, all three tests passed, and an isolated xUnit version change failed normal restore with NU1004 as expected. Application output contained only first-party build files.

### REQ-009 --- Build automation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-001, REQ-008

**Requirement:** Provide reproducible CLI build and test commands and Windows CI.

**Acceptance criteria:**

- [x] CI runs restore, build and tests on clean checkout.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Hosted Windows CI run 4](https://github.com/musters/vansters-map-studio/actions/runs/50716970116) restored and built the pushed clean checkout with zero warnings or errors. All 677 tests passed; 10 optional video-tool integration tests were skipped because FFmpeg and ffprobe were not configured on the runner. The local `dotnet test` run also passed with 677 tests and 10 skips.

### REQ-010 --- Logging

**Priority:** P0\
**Status:** Complete\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Use structured local logs with severity and rolling retention; omit GPS coordinates and personal paths by default.

**Acceptance criteria:**

- [x] Failed import/export has actionable diagnostic ID; logs contain no route coordinates by default.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — Local JSON Lines logging is wired to startup and shutdown. All 21 tests passed, including synthetic import/export diagnostics, privacy, rotation, concurrent writers, cancellation and unavailable storage. A launch and normal exit produced both lifecycle records. Under REQ-107, [workflow tests](tests/VanstersMapStudio.Tests/ErrorHandlingTests.cs) matched local diagnostic IDs to import and export failures, verified that paths, route data and encoder text stayed out of the records, and checked that logging failures preserved guidance.

## Project lifecycle and persistence

### REQ-011 --- Create adventure project

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-003, REQ-050

**Requirement:** Create a named project with activity type, title, region and optional date.

**Acceptance criteria:**

- [x] New project opens with empty route and default theme.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Adventure project creation](README.md#create-an-adventure-project) opens an in-memory summary with an empty route and independent default theme. Tests cover all three activities, dates, invalid drafts, declined replacement and compiled WPF bindings. Locked Release build passed with all 130 tests. Project file save and reopen remain under REQ-013 and REQ-012.

### REQ-012 --- Open project

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-013, REQ-016, REQ-120, REQ-121

**Requirement:** Open a project from disk and validate schema before loading.

**Acceptance criteria:**

- [x] Invalid project produces actionable error without replacing current state.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Open project](README.md#open-a-project) validates a candidate before replacing the active project. Release tests covered the WPF Open binding, moved folders, version 1 migration on explicit save, route and UTM constraints, configured limits, cancellation, declined replacement and malformed or unsupported files. Failed opens preserved the active project and save destination. All 214 tests passed. REQ-119 adds checks of managed file contents on open.

### REQ-013 --- Save project

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-011, REQ-015, REQ-120

**Requirement:** Persist versioned JSON with relative asset references and invariant numeric serialization.

**Acceptance criteria:**

- [x] Save/reopen preserves source identities, asset hashes, approvals, route occurrences, projection, layer settings, camera, timeline, theme, landmarks, minimap settings and export presets. References remain portable when the folder moves.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

Verification (REQ-013) — [File → Save](README.md#save-a-project) initially wrote version 1 JSON (now version 2 under REQ-016). Tests inspected serialized fields under fr-CA, verified a moved asset against its saved digest, checked the compiled WPF Save binding and exercised cancellation, size limits, missing assets, external changes and repeat saves. The locked Release build passed with all 181 tests. REQ-012 verified a save, move, open and repeat save with current models. The [portable project test](tests/VanstersMapStudio.Tests/ProjectRoundTripTests.cs) combined managed recording, terrain and reference assets with a linked second-visit minimap. After moving the folder and saving again, it verified asset hashes, sources, approvals, grid, geometry, layers, theme, custom timeline, fractional preset, landmark and minimap camera and layout. Re-exporting without fresh approvals reproduced the decoded pixels and credits for an intro still and the minimap. Locked restore passed. Two final warning-free Release builds each passed 678 tests without skips.

### REQ-014 --- Save As

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-013

**Requirement:** Copy project and referenced assets to a new location without changing original.

**Acceptance criteria:**

- [ ] Original remains byte-identical; new project opens independently.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-015 --- Project asset storage

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-011, REQ-038, REQ-120, REQ-121

**Requirement:** Copy imported GPX and approved map assets into project-managed storage; record hashes and provenance.

**Acceptance criteria:**

- [x] Moving entire project folder preserves referenced assets.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Managed asset tests](tests/VanstersMapStudio.Tests/ManagedAssetStoreTests.cs) copied GPX and synthetic map bytes, moved the project directory, restored asset records from JSON and verified both copies against their hashes. Tests also covered source links, size limits, invalid records, changed content, cancellation and interrupted writes. All 176 Release tests passed. REQ-021 adds recorded GPX parsing and a saved-project round trip.

### REQ-016 --- Schema migration

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-013

**Requirement:** Version project format and implement explicit migrations; reject unsupported future versions safely.

**Acceptance criteria:**

- [x] Migration fixtures load; future schema is not silently overwritten.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Schema fixtures](tests/VanstersMapStudio.Tests/ProjectSchemaTests.cs) migrated a version 1 pending save to a separate version 2 copy with a persistent project ID. Tests covered unchanged version 2 bytes, invalid or duplicate versions, identity validation and future-version rejection during recovery and replacement. Locked Release build passed with all 201 tests. REQ-012 verified opening a version 1 file and upgrading it only on explicit save.

### REQ-017 --- Dirty state

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-013, REQ-118

**Requirement:** Track edits and prompt on close, new or open.

**Acceptance criteria:**

- [x] Cancel retains unsaved changes; save/discard behave as selected.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Unsaved changes](README.md#unsaved-changes) tracks new projects, theme edits, source and asset registrations and commercial-use approvals. All 224 Release tests passed. Coverage includes the WPF title indicator, the shared save/discard/cancel decision, cancelled and failed first saves, edits during publication, reopening the same file after saving and detaching the previous project.

### REQ-018 --- Autosave recovery

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-013

**Requirement:** Write atomic recovery snapshots separately from user saves.

**Acceptance criteria:**

- [ ] Simulated interruption offers recovery without overwriting last saved project.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-019 --- Recent projects

**Priority:** P1\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Store recent project paths locally and allow removal.

**Acceptance criteria:**

- [ ] Missing files are handled gracefully.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-020 --- Application settings

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-002, REQ-004

**Requirement:** Provide a Settings dialog backed by a versioned local JSON file under AppData, separate from projects. Store tool locations and resource limits locally. Validate proposed values, prepare folders and persist atomically before updating live settings.

**Acceptance criteria:**

- [x] Preferences survive restart. Invalid files produce a warning and safe defaults. Failed save preserves prior preferences and project state.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — Debug build passed without warnings and all 35 tests passed. Coverage includes reloading saved preferences, discarded edits, invalid and unsupported files, conflicting writes, locked destinations, cancellation and WPF bindings. Windows UI Automation opened Settings and verified the four fields without saving. Tool probing and comprehensive resource enforcement remain under REQ-088 and REQ-121.

## GPS import and route processing

### REQ-021 --- Import recorded GPX

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-015, REQ-121

**Requirement:** Import Strava GPX tracks and track segments with latitude, longitude, optional elevation and timestamps; prohibit XML external entities.

**Acceptance criteria:**

- [x] Valid GPX 1.0/1.1 loads; malformed or malicious XML is rejected safely.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Recorded GPX import](README.md#import-a-recorded-gpx) validates a bounded stream before copying the recording into managed storage. An optional asset ID links saved geometry to its verified original for track, elevation and UTC time data. [Synthetic GPX tests](tests/VanstersMapStudio.Tests/GpxImportTests.cs) covered 1.0 and 1.1, multiple tracks and segments, missing fields, limits, cancellation, malformed XML, DTDs, external entities, private diagnostics and reopening with a changed or intact managed copy. The Release build had zero warnings and all 229 tests passed.

### REQ-022 --- Import official route

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-021, REQ-038, REQ-039

**Requirement:** Import separate GPX track or route as reference geometry. Keep it hidden by default pending licence review. Never substitute it for the recording or snap the recording to it.

**Acceptance criteria:**

- [x] Recorded and official layers retain independent identities and visibility.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Reference GPX tests](tests/VanstersMapStudio.Tests/ReferenceRouteTests.cs) cover track and route parsing, independent sources and visibility, recording preservation, preview permission, save and reopen, changed assets, cancellation and basemap replacement. Release build clean. All 427 tests passed with no skips.

**Visual checks** — Inspected offscreen WPF renders of the [import and review workflow](README.md#import-an-official-reference-route) and a synthetic route. The cyan reference draws beneath the recording and the marker follows the recording. Dashed comparison remains in REQ-035.

### REQ-023 --- Import GeoJSON

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-015

**Requirement:** Support LineString and MultiLineString in WGS84 as alternate route inputs.

**Acceptance criteria:**

- [ ] Valid features load; unsupported geometries are explained.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-024 --- Route validation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-021

**Requirement:** Reject nonfinite or out-of-range coordinates; flag empty segments and suspicious jumps.

**Acceptance criteria:**

- [x] Invalid points produce diagnostics; source file remains unchanged.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Route validation](README.md#route-validation) identifies invalid GPX coordinates by track, segment, point and axis. [Synthetic GPX tests](tests/VanstersMapStudio.Tests/GpxImportTests.cs) covered nonfinite, missing and out-of-range coordinates, source and project preservation, empty segments, timed and untimed jumps, segment boundaries, antimeridian crossings and warnings on reopen. Release built without warnings and all 241 tests passed.

### REQ-025 --- Preserve original data

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-021

**Requirement:** Keep raw imported samples immutable; store processing settings separately.

**Acceptance criteria:**

- [x] Reset processing restores original geometry exactly.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Route processing](README.md#route-processing) keeps immutable recorded samples and saves display settings separately from original geometry. [GPX tests](tests/VanstersMapStudio.Tests/GpxImportTests.cs) verified exact reset after saving and reopening, repeated positions with distinct timestamps and elevations, empty segments, read-only protection, dirty state, independent theme edits and byte-identical source and managed GPX files. Both commands ran through the compiled WPF window. Release built without warnings and all 243 tests passed.

### REQ-026 --- Segment gaps

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-024

**Requirement:** Represent GPX segment boundaries explicitly; do not draw or count artificial connections by default.

**Acceptance criteria:**

- [x] Two disconnected segments show a gap and no connecting distance.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Segment gap tests](tests/VanstersMapStudio.Tests/SegmentGapTests.cs) imported, saved and reopened synthetic recordings with separate segments, separate tracks and intervening empty or single-point segments. Direct2D rendered both strokes with a transparent gap. The original sample pairs covered 111.319491 m on an equatorial fixture, excluding the gap. Display processing retained zero-length pairs for measurement. Release built without warnings and all 247 tests passed. General WGS84 cumulative distances follow under REQ-027.

### REQ-027 --- Distance calculation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-026, REQ-006

**Requirement:** Compute cumulative geodesic distance in metres using WGS84-compatible algorithm.

**Acceptance criteria:**

- [x] Known distance fixtures meet documented tolerance; duplicate points add zero.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Cumulative distance tests](tests/VanstersMapStudio.Tests/RouteDistanceTests.cs) checked both reference pairs in both directions. Worst absolute error was 0.00035613 m on the long pair against the [0.01 m limit](docs/accuracy.md#geographic-controls). Duplicate positions added exactly zero. Tests covered poles, antimeridian crossings, antipodes, disconnected segments, display processing, cancellation and reopening. Release built without warnings and all 251 tests passed.

### REQ-028 --- Route interpolation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-027

**Requirement:** Interpolate marker position by cumulative distance, with clamping and segment-aware handling.

**Acceptance criteria:**

- [x] Start/end and intermediate positions match fixtures. Duplicate samples and zero-length segments never divide by zero. Document and test a deterministic tie rule at equal cumulative distances across gaps. Never interpolate across a gap. Explain when a route has no travel distance.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Interpolation tests](tests/VanstersMapStudio.Tests/RouteInterpolationTests.cs) covered clamped endpoints, unequal leg lengths, projected intermediate positions, repeated samples, nonfinite requests and stationary routes. The [gap rule](README.md#marker-position-by-distance) selects the arriving segment at a tie and the next moving segment at the next greater distance. Reopened GPX fixtures verified alignment with both stroke endpoints. The project summary explains zero travel. Release built without warnings and all 257 tests passed.

### REQ-029 --- Timestamp handling

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-021

**Requirement:** Normalize valid timestamps to UTC; detect missing or nonmonotonic values.

**Acceptance criteria:**

- [x] Distance mode remains usable with absent timestamps; time mode explains invalid data.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Recording timestamps](README.md#recording-timestamps) checks UTC order across all original samples and explains missing, equal or backward times in the project summary. [GPX tests](tests/VanstersMapStudio.Tests/GpxImportTests.cs) covered offsets, zone-free and fractional times, stationary samples, track and segment boundaries, missing values, save/reopen and distance interpolation with unusable timing. Release built without warnings and all 264 tests passed. Timeline mapping and pause compression remain under REQ-070.

### REQ-030 --- Elevation statistics

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-027

**Requirement:** Compute optional elevation gain/loss using documented filtering and missing-data policy.

**Acceptance criteria:**

- [ ] Missing elevations display unavailable rather than zero; fixture results are repeatable.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-031 --- Route simplification

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-025, REQ-027

**Requirement:** Offer configurable display simplification preserving endpoints and segment boundaries; retain full-resolution statistics.

**Acceptance criteria:**

- [ ] Simplified route stays within selected tolerance and does not change raw distance.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-032 --- Route trimming

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-025, REQ-027

**Requirement:** Allow non-destructive start/end trimming for privacy or recording artifacts.

**Acceptance criteria:**

- [ ] Exported geometry and statistics exclude trimmed portions; reset restores source.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-033 --- Route direction

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-028

**Requirement:** Allow reversing presentation direction without mutating source; disable timestamp mode if incompatible.

**Acceptance criteria:**

- [ ] Marker and distance order reverse consistently.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-034 --- Route bounds

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-024

**Requirement:** Compute padded bounds including visible route and optionally landmarks.

**Acceptance criteria:**

- [x] Fit view contains all selected geometry; degenerate bounds remain usable.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Route bounds tests](tests/VanstersMapStudio.Tests/RouteBoundsTests.cs) checked route and landmark selection, UTM grid compatibility, pixel margins in minimap, 4K and portrait frames, a Direct2D stroke, empty and single-point selections, near-coincident locations, single-axis routes and cancellation. [Fit defaults](README.md#route-bounds) use 5% of the shorter frame dimension and a 100 m span for coincident points. Release built without warnings and all 272 tests passed. REQ-047 uses these bounds for interactive Fit.

### REQ-035 --- Route comparison

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-022, REQ-039

**Requirement:** Show official route as independent dashed reference, default hidden pending licence approval.

**Acceptance criteria:**

- [ ] Deviations remain visible; no automatic snapping to official trail.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

## Map data and licensing

### REQ-036 --- Offline base map import

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-046, REQ-015, REQ-038, REQ-121

**Requirement:** Import a georeferenced raster with explicit CRS and extent or world file. Require a matching project UTM CRS initially and document QGIS reprojection and export. Diagnose unsupported transforms.

**Acceptance criteria:**

- [x] Raster and route align at known control points without network access.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Offline map import and QGIS preparation](README.md#import-an-offline-map) cover north-up PNGs in the project UTM grid. [Offline tests](tests/VanstersMapStudio.Tests/OfflineMapTests.cs) imported explicit edges and world files, reopened without the originals and checked three native raster pixels and a projected route vertex using the [independent controls](docs/accuracy.md#synthetic-raster-and-viewport). Checks also covered unsupported transforms, wrong CRS, disjoint bounds, permission, invalid URLs, resource limits, cancellation, damaged files, read-only access and hiding a changed map. Release built without warnings. All 421 tests passed with no skips.

**Visual checks** — Inspected the compiled WPF dialog and workspace offscreen. A synthetic 900×700 terrain image appeared beneath the route, progress, marker and labels at frame 228. Copy permission stays visible below the scrollable form. Real recording and licensed map alignment remain part of release verification.

### REQ-037 --- Route-only fallback

**Priority:** P0\
**Status:** Open\
**Dependencies:** REQ-005, REQ-034, REQ-051, REQ-056

**Requirement:** Render route and landmarks on plain background without a base map.

**Acceptance criteria:**

- [ ] Intro and minimap export successfully offline with no map dataset.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-037)** — The viewport uses the shared [route-only map](src/VanstersMapStudio.Core/Rendering/RouteOnlyMap.cs). [Tests](tests/VanstersMapStudio.Tests/RouteOnlyMapTests.cs) rendered synthetic routes and supplied landmarks without map assets or source records. Preview and decoded PNG checks covered opaque 1280×720 and transparent 960×720 frames. Tests also covered zoom, styling, layer visibility, invalid input and cancellation. Release built without warnings and all 355 tests passed with no skips.

**Visual checks** — Inspected two offscreen 960×540 frames. The activity icon stayed readable while passing a star, both stars appeared once it moved on and both names fit inside the frame.

**Remaining** — REQ-061 and REQ-064 connected saved landmarks and timed reveals to the route preview. Verify offline intro and minimap exports through the shared export safeguards when REQ-089 and REQ-092 are available.

### REQ-038 --- Map source registry

**Priority:** P0\
**Status:** Complete\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Record provider, dataset version, licence, attribution, acquisition date, permitted use and public source URL where applicable. Identify user recordings and original artwork as local sources without requiring a public URL.

**Acceptance criteria:**

- [x] Each visible layer resolves to a provenance record.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

Verification so far (REQ-038) — The [project registry](README.md#map-sources) resolves visible layer references in order and identifies missing links. Tests cover shared records, local recordings and artwork, offline third-party data, JSON round trips, invalid metadata, duplicate IDs and separate projects. The Release build passed with all 141 tests. The REQ-117 review confirmed source selection in MapSourceRegistryTests, CustomIconTests and ExportSnapshotTests.

REQ-036 and REQ-022 link managed terrain and reference assets to independent persisted source records. REQ-129 verified that only reviewed visible sources reach publication.

### REQ-039 --- Licence approval

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-038

**Requirement:** Require explicit user review of commercial video rights before export of third-party layers. Bind approval to the source identity, content hash and terms. Invalidate it when the content or terms change.

**Acceptance criteria:**

- [x] Unknown or stale rights block export of visible affected layers. Identify the layer and let the user hide it and continue. Approval survives reopening an unchanged project.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

Verification so far (REQ-039) — [Commercial video review](README.md#commercial-video-review) checks source records and supplied SHA-256 digests. Tests cover explicit confirmation, unknown terms, stale records, hiding, cancellation, JSON round trips and compiled WPF bindings. All 149 Release tests passed. The REQ-117 review confirmed verified asset hashes, unchanged approvals after moving and reopening a project (OpenProjectTests), and blocking or explicitly hiding unverified layers in ExportCoordinatorTests.

### REQ-040 --- Attribution rendering

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-039, REQ-056, REQ-059

**Requirement:** Render readable attribution for visible sources in intro and minimap according to source terms.

**Acceptance criteria:**

- [x] Attribution remains inside safe area and visible in exported frames.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-040)** — [Source attribution](README.md#check-source-attribution) follows visible offline maps, reference routes and custom icons. [Rendering tests](tests/VanstersMapStudio.Tests/AttributionTests.cs) checked safe ink bounds, contrasting pixels in HD and UHD intro output, decoded transparent PNGs, wrapping, hidden layers, duplicate credits, cancellation and rejection of unrenderable frames. Viewport tests covered source capture, overlap warnings and resize recovery. Release built with no warnings. All 433 tests passed with zero skips.

**Visual checks** — Inspected a synthetic HD intro crop and 960×720 frame. White credits with black outlines remained legible across a red route. At 321×181, wrapping crossed the region label. The preview now warns on overlap.

**Integration** — REQ-084 verified minimap credits in preview and decoded PNGs. The REQ-117 review confirmed safe ink bounds and that the same reviewed selection controls visible layers and credits in AttributionTests, StillExportTests and ExportSnapshotTests.

### REQ-041 --- Attribution manifest

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-038, REQ-039

**Requirement:** Generate text and JSON credits alongside exports including URLs and licence notes.

**Acceptance criteria:**

- [x] Credits reflect only used sources and include required notices.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-041)** — [Export credit files](README.md#export-credit-files) use the same verified and reviewed selection as the returned export layers. [Manifest tests](tests/VanstersMapStudio.Tests/AttributionManifestTests.cs) cover shared sources, exclusions, stale approvals, Unicode notices, privacy, deterministic output, sequence naming, cancellation, write failure and preservation of existing files. Release built without warnings. All 440 tests passed with zero skips.

**Manual checks** — Inspected synthetic text and JSON files. Both listed the shared map once, retained the artist’s notice and omitted the source hidden during review.

**Follow-up (REQ-129)** — Coordinator tests verified credit publication for all four output kinds, including exclusion of a hidden reference from the PNG outputs. The REQ-117 run also passed StillExportTests, PngSequenceTests and real MP4 publication with both credit files.

### REQ-042 --- Local vector data

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-046, REQ-038

**Requirement:** Support imported licensed GeoJSON layers for water, roads, forest and trails.

**Acceptance criteria:**

- [ ] Layer style and visibility work offline; unsupported features report errors.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-043 --- Offline data acquisition

**Priority:** P1\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Document obtaining OSM extracts and Canadian open data; do not bulk download public OSM tiles.

**Acceptance criteria:**

- [ ] No automated public tile scraping; downloaded assets have source records.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-044 --- Elevation data

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-046, REQ-038

**Requirement:** Import licensed georeferenced DEM and derive hillshade or contours with documented units and no-data handling.

**Acceptance criteria:**

- [ ] Known DEM fixture produces aligned terrain; missing cells do not create false elevations.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-045 --- Map cache

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-015

**Requirement:** Cache processed local assets by source hash, CRS and processing settings.

**Acceptance criteria:**

- [ ] Changed source invalidates cache; cache deletion does not delete originals.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

## Map composition and styling

### REQ-046 --- Coordinate projection

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-006

**Requirement:** Project into the saved local WGS84 UTM zone and hemisphere. Document supported extents and reject unsupported zone crossings, polar and antimeridian cases with guidance.

**Acceptance criteria:**

- [x] Route, landmarks and basemap use identical world-to-screen transform; unsupported extents fail clearly.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Project projection](docs/accuracy.md#project-grid-and-layer-alignment) passed grid JSON round-trip, independent raster controls, invalid extent tests and native camera translation checks for route, text and raster layers. Locked Release build passed with all 96 tests. Full project files and real-data alignment remain separate checks.

### REQ-047 --- Map viewport

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-046, REQ-005, REQ-034

**Requirement:** Implement pan, zoom and fit with consistent screen/world conversions.

**Acceptance criteria:**

- [x] Zoom around cursor preserves its geographic position within tolerance.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Open map](README.md#explore-the-route-map) displays a static route in a WPF window with pointer and keyboard navigation. [Viewport tests](tests/VanstersMapStudio.Tests/ViewportTests.cs) verified cursor anchoring within the 0.25 pixel and inverse geographic tolerances, drag direction, display scaling, frame limits, resize, fit, unsupported grid guidance and cancellation. The compiled WPF window rendered Direct2D frames and exercised the zoom command. Release built without warnings and all 282 tests passed.

### REQ-048 --- Layer ordering

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-005

**Requirement:** Draw background, terrain, water, roads, reference route, recorded route, markers, labels and attribution in explicit order.

**Acceptance criteria:**

- [x] Overlapping layers follow configured order in preview and export.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Layer order tests](tests/VanstersMapStudio.Tests/LayerOrderTests.cs) supplied overlapping shapes for all nine layers in reverse order across static and frame-specific inputs. The WPF preview and decoded PNG matched pixel-for-pixel with the default order and with water and roads swapped. Tests covered stable within-layer order, invalid configurations and cancellation. Release built without warnings and all 286 tests passed. [Layer order](README.md#layer-order) is configured per scene in code.

### REQ-049 --- Theme model

**Priority:** P0\
**Status:** Complete\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Store reusable versioned themes with colors, fonts, line widths and marker styles.

**Acceptance criteria:**

- [x] Theme changes propagate to both compositions; project can override defaults.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

Verification so far (REQ-049) — The version 1 theme and project overrides round-trip through JSON. Five model tests cover inheritance, field overrides, independent projects, snapshot stability, validation and notifications to two test subscribers. The locked Release build and all 124 tests passed. Under REQ-077, [composition tests](tests/VanstersMapStudio.Tests/MinimapTests.cs) verified a project landmark color override in the intro and two independent minimaps, plus a changed background in the reopened minimap preview.

### REQ-050 --- Default theme

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-049

**Requirement:** Provide provisional dark charcoal green #202625, water #304B55, contours #48524A, gray #858585, red #E64640, gold #F7D36B and text #F5F5F5.

**Acceptance criteria:**

- [x] Default theme matches tokens; all colors editable and not represented as approved brand standards.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — The [provisional theme](README.md#project-themes) matches all seven colors. Tests independently override all eight roles, round-trip through JSON and restore the defaults. Native rendering fixtures use the default strokes and labels. The locked Release build passed with all 126 tests. Color editing is verified at the model level. The editor follows separately.

### REQ-051 --- Route stroke

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-048, REQ-050, REQ-034, REQ-047, REQ-026

**Requirement:** Render complete recorded route in gray with configurable width, caps and joins.

**Acceptance criteria:**

- [x] Route is visible at zero progress and stays aligned at all zoom levels.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Route stroke tests](tests/VanstersMapStudio.Tests/RouteStrokeTests.cs) checked the gray base route at zero progress, width and alignment across zoom levels, native pixels for both caps and corners, invalid edits, read-only protection and save/reopen. The [compiled viewport test](tests/VanstersMapStudio.Tests/ViewportTests.cs) changed all three [stroke controls](README.md#style-the-recorded-route) and verified that Apply preserved the camera. Release built without warnings and all 295 tests passed.

### REQ-052 --- Progress stroke

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-051, REQ-028

**Requirement:** Render travelled portion in red above gray route; support partial segment endpoint.

**Acceptance criteria:**

- [x] At 0% no red; at 100% entire route red; no future segment colored.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Progress stroke tests](tests/VanstersMapStudio.Tests/ProgressStrokeTests.cs) compared preview and decoded PNG pixels at 0%, 25%, 50%, 75% and 100%, checked segment gaps and verified the interpolated tip with all three cap styles. [GPX tests](tests/VanstersMapStudio.Tests/GpxImportTests.cs) covered collapsed repeated points and the [viewport test](tests/VanstersMapStudio.Tests/ViewportTests.cs) exercised the [Progress slider](README.md#preview-route-progress). Release built without warnings and all 303 tests passed.

### REQ-053 --- Activity marker

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-052

**Requirement:** Render a configurable hiking, canoe or vehicle icon at the current position. Custom icon import follows in REQ-055.

**Acceptance criteria:**

- [x] Marker follows exact progress endpoint and maintains screen-space size.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Activity marker tests](tests/VanstersMapStudio.Tests/ActivityMarkerTests.cs) verified endpoint alignment at the start, finish, partial progress and segment gaps. Direct2D rendered three distinct icons at 24 and 48 px with identical pixels across three zoom levels. The [viewport test](tests/VanstersMapStudio.Tests/ViewportTests.cs) exercised the [marker controls](README.md#configure-the-activity-marker). [Project tests](tests/VanstersMapStudio.Tests/RouteStrokeTests.cs) checked invalid input, read-only protection and save/reopen. Release built without warnings and all 308 tests passed.

### REQ-054 --- Marker orientation

**Priority:** P1\
**Status:** Complete\
**Dependencies:** REQ-053

**Requirement:** Optionally orient marker to route tangent with stable behavior at stationary points.

**Acceptance criteria:**

- [x] Heading changes smoothly; disabled mode remains upright.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Orientation tests](tests/VanstersMapStudio.Tests/MarkerOrientationTests.cs) checked smooth turns through angle wraparound, repeated positions, gaps, upright mode and native pixel rotation about the badge centre. [Viewport](tests/VanstersMapStudio.Tests/ViewportTests.cs), [project](tests/VanstersMapStudio.Tests/RouteStrokeTests.cs) and [theme tests](tests/VanstersMapStudio.Tests/ThemeTests.cs) covered [Follow direction](README.md#configure-the-activity-marker), read-only protection, save/reopen and explicit upright overrides. Release built without warnings and all 312 tests passed.

### REQ-055 --- Custom icon import

**Priority:** P1\
**Status:** Complete\
**Dependencies:** REQ-053, REQ-015

**Requirement:** Import PNG or sanitized SVG assets with recorded rights and size limits.

**Acceptance criteria:**

- [x] Invalid assets fail safely; transparent icons render correctly.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Custom icon tests](tests/VanstersMapStudio.Tests/CustomIconTests.cs) checked transparent and partially opaque PNG pixels, aspect ratio, rotation, restricted SVG drawing, size limits, corrupt input, prohibited XML, cancellation, rights, read-only protection and verified save/reopen. The [WPF test](tests/VanstersMapStudio.Tests/ViewportTests.cs) checked the rights dialog and disabled import without project storage. [Supported formats and limits](README.md#import-a-custom-activity-icon) are documented. Release built without warnings and all 321 tests passed.

### REQ-056 --- Map labels

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-049, REQ-005, REQ-124

**Requirement:** Render configurable title, region and geographic labels with font fallback and halo.

**Acceptance criteria:**

- [x] Text remains readable at target resolution and does not clip silently.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Map label tests](tests/VanstersMapStudio.Tests/MapLabelTests.cs) compared preview and decoded PNG pixels at 960×720, 1920×1080 and 3840×2160. Tests covered contrasting halos, clipping at all four edges, camera movement, fallback measurement, invalid coordinates, failed rendering, cancellation, read-only protection and save/reopen. The [compiled viewport](tests/VanstersMapStudio.Tests/ViewportTests.cs) exercised the [label editor](README.md#edit-map-labels) and displayed substitution, missing glyph and clipping warnings. Release built without warnings and all 337 tests passed with zero skips.

**Visual checks** — Inspected the offscreen editor, a synthetic 960×720 route preview and native-size heading and place-name crops from a 3840×2160 frame. The title, region and accented place name were legible with the default halo. Resolve placement and final composition checks remain under REQ-113.

### REQ-057 --- Scale bar

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-047

**Requirement:** Compute scale from current camera and projection; allow hiding.

**Acceptance criteria:**

- [ ] Known map scale matches measured screen distance within documented tolerance.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-058 --- North indicator

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-047

**Requirement:** Display north arrow accounting for camera rotation; allow hiding.

**Acceptance criteria:**

- [ ] Arrow reflects camera bearing correctly.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-059 --- Safe areas

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-047

**Requirement:** Provide configurable title/action safe margins and preview guides.

**Acceptance criteria:**

- [x] Guides are not exported; out-of-bounds labels produce warning.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Safe area tests](tests/VanstersMapStudio.Tests/SafeAreaTests.cs) confirmed the compiled WPF overlay displayed both guides while the underlying frame and decoded PNG matched pixel for pixel. Tests covered fractional margins, high DPI and capped dimensions, pan and resize, a halo crossing the title boundary, warnings with guides hidden, invalid edits, older projects, save/reopen and read-only sessions. The locked Release build passed without warnings. All 346 tests passed with zero skips.

**Visual checks** — Inspected the [margin editor and guides](README.md#check-safe-areas) offscreen with a synthetic 960×720 map and normal and minimum window layouts. The dashed title and solid action guides stayed distinct. The narrow view warned about region clipping. Overlap handling remains separate under REQ-066.

### REQ-060 --- Layer controls

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-048

**Requirement:** Expose visibility, opacity and supported style controls for each layer.

**Acceptance criteria:**

- [x] Changes appear immediately in preview and persist.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (REQ-060)** — The [Layers panel](README.md#edit-map-layers) edits visibility, opacity and colors for the background, recorded route, markers and labels. The route and progress have independent widths and colors and fade together. [Layer tests](tests/VanstersMapStudio.Tests/LayerControlTests.cs) covered compiled WPF controls, rapid edits, project saving and reopening, older and malformed files, read-only access, hidden text, custom icons, protected attribution and preview and decoded PNG pixels. Release built without warnings and all 351 tests passed with no skips.

**Visual checks** — Inspected offscreen WPF previews of a synthetic route at normal and minimum window sizes. All four route-only layer rows fit at the default size. The narrow panel scrolls and the viewport warns about clipped labels.

**Imported layers** — [Round-trip checks](tests/VanstersMapStudio.Tests/ProjectRoundTripTests.cs) confirmed automatic preview refresh, unchanged camera, visibility and opacity persistence, matching restored pixels and rejection of changed assets for terrain and reviewed reference GPX. An unreviewed reference has no control until local display permission is granted. Water and roads in raster artwork share terrain opacity. Separate vector controls belong with REQ-042. Locked restore passed. Two final Release builds had no warnings and all 680 tests passed twice without skips. No live desktop check performed.

## Landmarks and timeline

### REQ-061 --- Create landmark

**Priority:** P0\
**Status:** Open\
**Dependencies:** REQ-028, REQ-047, REQ-013, REQ-029

**Requirement:** Let users click a route, enter coordinates or type a distance. Show candidate crossings with segment, distance and time when available. Highlight the selected occurrence and require a choice for ambiguity. Save a stable landmark ID, route identity, segment, sample interval, fractional position, coordinates and cumulative distance in the project.

**Acceptance criteria:**

- [ ] A keyboard user can choose the second visit to the same coordinates. After save/reopen the same visit is highlighted and drives reveal and minimap progress. Gaps cannot be selected as traversed edges.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-061)** — [Landmark tests](tests/VanstersMapStudio.Tests/LandmarkTests.cs) exercised the compiled visit list, click and coordinate searches, distance input, repeated vertices and interior crossings, gap endpoints, UTC interpolation, read-only access and rejection of mismatched anchors. Selecting the second pass and reopening restored the same landmark, progress and preview pixels. Two WPF tests initially failed during concurrent XAML loading. Grouping compiled window tests for sequential execution resolved the failures. Release built without warnings and all 445 tests passed with zero skips.

**Visual checks** — Inspected the [landmark panel](README.md#create-a-landmark) offscreen on a synthetic crossing. The second visit showed the return leg in red and the gold star at the crossing with its chosen name.

**Remaining** — REQ-064 verified timed reveal at the reopened second visit. REQ-077 verified the second visit in a static minimap. REQ-078 verified minimap progress after reopening the second visit. Keep open for physical keyboard navigation.

### REQ-062 --- Edit landmark

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-061

**Requirement:** Edit label, icon, color, description and label offset.

**Acceptance criteria:**

- [x] Changes persist and appear in both compositions.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-062)** — [Edit a landmark](README.md#edit-a-landmark) changes the selected label, icon, color, on-map description and text offset without changing its ID or recorded visit. [Editor tests](tests/VanstersMapStudio.Tests/LandmarkTests.cs) exercised the compiled dialog, read-only protection and save/reopen pixel agreement. [Style tests](tests/VanstersMapStudio.Tests/LandmarkEditingTests.cs) covered discarded drafts, stale and invalid edits, theme inheritance, older projects, intro output and decoded 960×720 PNGs. Release built without warnings. All 451 tests passed with zero skips.

**Visual checks** — Inspected an offscreen WPF editor and synthetic map. A custom teal diamond stayed at the visit while the name and description moved together by +12 px horizontally and −8 px vertically.

**Integration checks** — REQ-064 verified edited landmarks in timed intro reveals. REQ-077 verified the saved icon, color, label, description and offsets in a linked minimap after reopening.

### REQ-063 --- Delete landmark

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-061, REQ-076, REQ-077

**Requirement:** Remove landmark with undo support.

**Acceptance criteria:**

- [x] Associated minimap is flagged or removed only with confirmation.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Delete a landmark](README.md#delete-a-landmark) lists linked minimaps and defaults to Cancel. [History tests](tests/VanstersMapStudio.Tests/EditHistoryTests.cs) verified one-step undo and redo, the saved checkpoint, save and reopen, and preservation of standalone visits and other links at repeated crossings. [Viewport tests](tests/VanstersMapStudio.Tests/LandmarkTests.cs) covered the compiled confirmation list, stale review, read-only and disposed views, cleared selections and refreshed intro pixels. The initial build needed a test import and the first WPF check inspected the list before binding completed. After correcting both tests, Release built without warnings and all 472 tests passed twice with zero skips.

**Manual checks** — No live desktop check performed. Automated tests exercised compiled controls and offscreen rendering.

### REQ-064 --- Landmark reveal

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-061, REQ-069, REQ-056

**Requirement:** Reveal star and label when progress crosses configured route distance.

**Acceptance criteria:**

- [x] Seeking before/after threshold gives correct visibility without playback history.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Landmark reveals](README.md#preview-landmark-reveals) use the same scheduled distance as the progress stroke and activity marker. [Seek tests](tests/VanstersMapStudio.Tests/LandmarkEditingTests.cs) covered easing, start and finish, reverse seeks, snapshot isolation and preview and output agreement. [Gap tests](tests/VanstersMapStudio.Tests/TravelEasingTests.cs) checked both endpoints before, at and after the shared threshold. [Viewport tests](tests/VanstersMapStudio.Tests/LandmarkTests.cs) compared rendered pixels after reopening an edited second visit, restoring manual inspection and highlighting an unsaved candidate. After adding a missing test namespace, Release built without warnings and all 459 tests passed twice with zero skips.

**Manual checks** — No live desktop check performed. Automated checks used synthetic routes, WPF and Direct2D.

### REQ-065 --- Landmark animation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-064

**Requirement:** Support configurable fade/scale duration and optional hold.

**Acceptance criteria:**

- [x] Animation is deterministic at arbitrary frames; zero duration works.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Landmark animation](README.md#animate-a-landmark) uses whole milliseconds per saved visit. Fade and scale begin together. A positive hold delays fade-out after both finish. Zero hold preserves visibility. [Animation tests](tests/VanstersMapStudio.Tests/LandmarkEditingTests.cs) verified nonsequential seeks, matching preview and output state at 30 and 30000/1001 fps, repeatable HD pixels, halo opacity under a partially visible label layer, zero durations, a one-frame hold and invalid edits. Compiled editor, save and reopen and history tests covered timing changes. Release built without warnings and all 463 tests passed twice with zero skips.

**Manual checks** — No live desktop check performed. Automated tests exercised compiled WPF controls and offscreen Direct2D rendering.

### REQ-066 --- Label collision

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-056, REQ-064

**Requirement:** Detect overlapping landmark labels and allow manual offset overrides.

**Acceptance criteria:**

- [ ] Preview warns on unresolved collisions; export honors manual placement.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-067 --- Intro duration

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-011

**Requirement:** Default 15 seconds, configurable including 10--15 seconds; define exact frame count.

**Acceptance criteria:**

- [x] 30 fps and 15 seconds yields 450 frames indexed 0--449.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — The [project summary](README.md#set-the-intro-duration) accepts seconds to millisecond precision and shows the applied frame range at a provisional 30 fps. [Timing tests](tests/VanstersMapStudio.Tests/IntroTimingTests.cs) and [compiled WPF controls](tests/VanstersMapStudio.Tests/StartupTests.cs) verified 450 frames at 15 seconds and 300 at 10 seconds, rational rates, rounding half frames up, actual duration, invalid input, localized editing, save/reopen, older files and read-only access. Release built without warnings. All 367 tests passed with no skips.

**Visual checks** — Inspected the summary offscreen at widths of 850 and 440 pixels. The default showed frames 0–449. At 10.05 seconds the narrow view showed frames 0–301 and the rounded playback duration without clipping.

### REQ-068 --- Intro phases

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-067, REQ-047, REQ-085

**Requirement:** Provide editable establish, camera approach, route travel and final hold phases. P0 interpolates automatically between calculated camera endpoints. User-authored camera keyframes remain P1.

**Acceptance criteria:**

- [x] Default phases at 15 seconds span 0–2, 2–4, 4–13 and 13–15 seconds. A 10-second preset has valid ordered phases. Document how duration changes affect boundaries. Reject invalid ranges and test direct seeking at every boundary.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Intro phases](README.md#edit-intro-phases) scale automatically or use fixed custom starts. [Phase tests](tests/VanstersMapStudio.Tests/IntroPhaseTests.cs) verified 10 and 15 seconds, both sides of every phase boundary, rational rates, direct and sequential camera evaluation, invalid ranges, persistence and read-only use. Compiled WPF tests exercised the editor, the camera slider and stable map sizing on pan. Release built without warnings and all 389 tests passed with no skips.

**Visual checks** — Inspected the custom 10-second editor and a synthetic route at the midpoint of the default approach. The camera controls fit the regular and minimum viewport sizes. At minimum size, labels overlapped and the viewport warned that the region could be clipped. Collision handling remains under REQ-066.

### REQ-069 --- Distance-based progress

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-068, REQ-028

**Requirement:** Map travel phase to cumulative route distance with selectable easing.

**Acceptance criteria:**

- [x] Progress is monotonic and reaches 100% by final hold.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Travel easing](README.md#choose-travel-easing) drives the marker and stroke from cumulative recorded distance. [Tests](tests/VanstersMapStudio.Tests/TravelEasingTests.cs) verified monotonic progress for all four curves, phase boundaries, backward seeks, segment gaps, persistence and restoration of manual progress. Release built without warnings and all 396 tests passed with no skips.

**Visual checks** — Inspected the offscreen WPF editor and a synthetic route with Ease in and out at 15 seconds and 30 fps. At frame 228 the red stroke met the marker at 35.2%. At frame 390 the entire route was red and progress showed 100%.

### REQ-070 --- Time-based progress

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-029, REQ-068

**Requirement:** Optionally map valid GPS timestamps to timeline, with configurable pause compression.

**Acceptance criteria:**

- [ ] Missing timestamps disable mode with explanation; stationary periods are handled.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-071 --- Progress keyframes

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-069

**Requirement:** Allow explicit frame/distance anchors for landmark holds and pacing.

**Acceptance criteria:**

- [ ] Anchors interpolate monotonically; conflicting anchors rejected.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-072 --- Camera keyframes

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-047, REQ-068

**Requirement:** Animate center, zoom and optional bearing with interpolation.

**Acceptance criteria:**

- [ ] Seeking directly to a frame yields same camera as sequential playback.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-073 --- Timeline scrubbing

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-086

**Requirement:** Provide playhead, frame/time display and seek controls.

**Acceptance criteria:**

- [x] First, last and arbitrary frames render correctly while paused.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Timeline scrubbing](README.md#scrub-the-intro-timeline) supports slider, keyboard, endpoint buttons and direct frame entry. [Viewport tests](tests/VanstersMapStudio.Tests/ViewportTests.cs) compared the paused WPF preview at frames 449, 0 and 228 against separately rendered Direct2D frames. They also covered rapid seeks, read-only projects and invalid input. [Timing tests](tests/VanstersMapStudio.Tests/IntroTimingTests.cs) checked fractional rates, the final frame start and large indices. Release built without warnings. All 404 tests passed with no skips.

**Visual checks** — Inspected the compiled WPF viewport offscreen with a synthetic route. At 940×638 the playhead showed Travel at frame 228 of 0–449 and 7.600 s. At 424×448 all seek controls fit and the final hold showed frame 449 at 14.967 s. Map labels overlapped at the smaller size and the viewport warned of possible clipping. Label collision handling remains under REQ-066.

### REQ-074 --- Playback controls

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-073

**Requirement:** Provide play, pause, stop and frame step.

**Acceptance criteria:**

- [x] Playback follows project FPS; slow preview may skip display frames but not export frames.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Playback tests](tests/VanstersMapStudio.Tests/PlaybackTests.cs) covered exact boundaries at 24, 60, 30000/1001 and 60000/1001 fps, pause and resume, stop, stepping, seeking, end of playback, replay and disposal. A delayed render published frame 3 before catching up to frame 63. [Encoder tests](tests/VanstersMapStudio.Tests/EncoderTests.cs) verified sequential frame delivery independently of the preview clock. Release built without warnings and all 410 tests passed with no skips.

**Visual checks** — Inspected [playback controls](README.md#play-the-intro) in the compiled WPF viewport offscreen. The live preview advanced from frame 228 to 265. The 940×638 view showed Pause during travel. At 424×448 all controls fit on the final frame. The existing map label overlap and clipping warning remain under REQ-066.

### REQ-075 --- Summary overlay

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-027, REQ-056, REQ-030, REQ-029

**Requirement:** Optionally show total distance, elevation and duration with explicit units and missing-value handling.

**Acceptance criteria:**

- [ ] Displayed metrics match processed route; unavailable values are omitted.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-076 --- Undo and redo

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-017, REQ-062

**Requirement:** Support reversible edits to landmarks, styles, camera and timeline.

**Acceptance criteria:**

- [x] Undo/redo restores exact prior project state; new edit clears redo branch.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Undo and redo](README.md#undo-and-redo) keeps 100 project steps and separate temporary camera navigation. [History tests](tests/VanstersMapStudio.Tests/EditHistoryTests.cs) verified exact landmark occurrence and style restoration, grouped labels and opacity, camera phases, timeline easing, camera gestures, redo invalidation, save checkpoints, reopening, read-only access and bounded retention. Compiled WPF tests exercised the project menu commands and checked map navigation bindings. An initial layer test exposed a zero-distance pan returning before rendering finished. Restoring the render wait fixed it. Release built without warnings and all 457 tests passed with zero skips.

**Manual checks** — No live desktop check performed. Command and camera behavior were checked through automated tests.

## Minimap compositions

### REQ-077 --- Minimap creation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-061, REQ-049

**Requirement:** Create independent composition for any landmark or selected route distance.

**Acceptance criteria:**

- [x] Each minimap references shared route and theme but has its own settings.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Create a minimap](README.md#create-a-minimap) from a saved landmark or a selected route visit. [Minimap tests](tests/VanstersMapStudio.Tests/MinimapTests.cs) checked independent settings, shared route and theme, linked edits, gap endpoints, persistence, malformed links, older projects, read-only access, clipping warnings and discarded previews. [History tests](tests/VanstersMapStudio.Tests/EditHistoryTests.cs) covered dirty state, undo and redo. [Compiled WPF tests](tests/VanstersMapStudio.Tests/LandmarkTests.cs) exercised the editor fields and project list. Locked restore passed. Release built without warnings and all 469 tests passed with zero skips.

**Manual checks** — No live desktop check performed. Automated checks used synthetic routes and offscreen rendering. The preview is static. REQ-078 added travel progress. REQ-079 added camera controls. REQ-081 added panel layout.

### REQ-078 --- Minimap progress

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-077, REQ-052, REQ-053

**Requirement:** Show gray full route and red travelled portion at selected occurrence.

**Acceptance criteria:**

- [x] Progress matches intro at equivalent distance, including repeated crossings.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Minimap progress](README.md#check-minimap-progress) uses the saved visit distance and the same travelled stroke as the intro. [Minimap tests](tests/VanstersMapStudio.Tests/MinimapTests.cs) reopened a standalone first pass and a linked return visit at the same coordinates. The route strokes and rendered pixels matched intro frames at 25% and 75% with marker and label layers hidden. Tests covered zero, partial and full progress, theme overrides, cancellation and a selected departure across a gap. Locked restore and Release build passed without warnings. All 476 tests passed twice with zero skips.

**Manual checks** — No live desktop check performed. Automated WPF and Direct2D checks verified red and gray segments separated by background pixels.

### REQ-079 --- Minimap camera

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-077, REQ-047

**Requirement:** Support whole-route overview and local zoom around current position.

**Acceptance criteria:**

- [x] Marker remains visible and camera can be overridden.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Minimap camera](README.md#set-the-minimap-camera) defaults to whole-route overview. Local zoom follows the saved visit with independent zoom and marker position overrides. [Minimap tests](tests/VanstersMapStudio.Tests/MinimapTests.cs) checked portrait and landscape bounds, edge placement, high zoom on a short route, gap endpoints, unchanged progress, capped preview pixels, invalid inputs, older projects and restored framing. Compiled WPF and history tests checked controls, undo and redo. Locked restore passed. Release built without warnings and all 482 tests passed twice with no skips.

**Manual checks** — No live desktop check performed. Automated checks used synthetic routes and offscreen rendering. REQ-081 added label fitting and panel padding.

### REQ-080 --- Minimap animation

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-078, REQ-086

**Requirement:** Support static or animated progress around selected point with optional fade in/out.

**Acceptance criteria:**

- [ ] Clip duration and start/end progress are configurable; seeking is deterministic.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-081 --- Minimap layout

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-077, REQ-056, REQ-085

**Requirement:** Provide configurable panel opacity, rounded corners, padding and label density. Use 960x720 as an editable starting size for a transparent PNG minimap.

**Acceptance criteria:**

- [x] Outside panel is transparent; labels fit at default 960x720.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — MinimapLayoutTests checks decoded PNG corners, antialiasing, background and terrain opacity, route visibility, measured 960×720 label bounds, padding, density and scaled portrait previews. MinimapTests, LandmarkTests and EditHistoryTests cover persistence, legacy defaults, invalid settings, WPF controls and undo/redo. Release built cleanly and all 492 tests passed twice with no skips.

**Manual checks** — No live desktop check performed. Automated tests used synthetic routes and offscreen rendering. Static export was verified under REQ-092.

### REQ-082 --- Overlay placement preview

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-081, REQ-059

**Requirement:** Preview the overlay bottom left over a neutral background or sample footage. Suggest approximately 10% of the target frame area, preserving aspect ratio. Allow placement and scale adjustment with safe margins. Keep placement independent of the exported PNG pixel dimensions.

**Acceptance criteria:**

- [x] Show export dimensions, displayed size and percentage of target area. On 3840×2160, 960×720 at native size covers about 8.3% and 1052×789 covers about 10%. Preview scaling leaves the PNG dimensions unchanged. Exclude placement, footage and guides from the PNG.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Overlay placement](README.md#preview-minimap-placement) uses the project intro resolution and safe margins. [Placement tests](tests/VanstersMapStudio.Tests/OverlayPlacementTests.cs) checked both UHD examples, suggested size, fractional margins and extreme aspect ratios. [Compiled WPF tests](tests/VanstersMapStudio.Tests/LandmarkTests.cs) changed scale and position, sampled the neutral frame, minimap and guide, and confirmed the original pixels and decoded PNG stayed independent of placement. Locked restore succeeded. Release built without warnings and all 499 tests passed twice with no skips.

**Manual checks** — No live desktop check performed. Rendering and PNG checks ran offscreen. Static export was verified under REQ-092.

### REQ-083 --- Minimap batch generation

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-077, REQ-100

**Requirement:** Generate one minimap per selected landmark with stable names.

**Acceptance criteria:**

- [ ] Batch output count matches selected landmarks; collisions handled safely.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-084 --- Minimap attribution

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-081, REQ-040

**Requirement:** Include readable source attribution or approved alternative placement per licence.

**Acceptance criteria:**

- [x] Export validation rejects missing required credits.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-084)** — [Minimap attribution tests](tests/VanstersMapStudio.Tests/MinimapAttributionTests.cs) checked visible map and reference notices, hidden layers, duplicate text, explicit None, unused activity icons, padded bounds and contrasting pixels in decoded transparent PNGs. The PNG renderer adapter rejects missing sources, missing or changed notices, duplicate blocks, absent rendered text, insufficient space and overlapping labels. [Offline map tests](tests/VanstersMapStudio.Tests/OfflineMapTests.cs) checked credits after import and reopen with panel opacity zero and visit labels hidden. Locked restore passed. Release built without warnings and all 506 tests passed twice with no skips.

**Manual checks** — No live desktop check performed. Tests used synthetic sources and offscreen rendering.

**Follow-up (REQ-092)** — The static PNG workflow tested review cancellation, export-only hiding and inclusion of approved credits. An unrenderable required notice blocked publication of the entire set. The shared renderer checks for missing credit text before encoding.

## Export and rendering pipeline

### REQ-085 --- Export presets

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-067

**Requirement:** Provide 1920×1080 and 3840×2160 intro presets, configurable FPS and independent minimap pixel size. Support 24, 25, 30, 50, 60 and rational rates such as 30000/1001. Persist the selected quality or bitrate mode and applicable values.

**Acceptance criteria:**

- [x] Presets survive save/reopen. Document a single frame-count rounding rule and test integer and rational rates, first and last frame indices and actual duration. Preview, preflight, export and validation agree.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-085)** — The [project summary](README.md#configure-export-presets) applies duration, resolution, rational FPS, H.264 mode and independent minimap dimensions together. [Preset tests](tests/VanstersMapStudio.Tests/ExportPresetTests.cs) covered integer and fractional rates, frame counts and indices, playback duration, both modes, read-only sessions, older projects, invalid edits and save/reopen. [Encoder tests](tests/VanstersMapStudio.Tests/EncoderTests.cs) sent three synthetic frames at 30000/1001 fps through the installed FFmpeg in HD quality mode and UHD target bitrate mode. Release built without warnings. All 381 tests passed with no skips.

**Visual checks** — Inspected the compiled WPF summary offscreen at widths of 850 and 440 pixels. Quality and bitrate fields switched with the mode. The UHD example showed 450 frames indexed 0–449, 15.015 seconds of playback and a separate 1052×789 minimap.

**Integration** — REQ-074 verified timed preview and REQ-128 verified preflight against the applied preset and rounded duration. VideoExportTests and OutputValidationTests covered both encoding modes, fractional rates and file checks. The REQ-117 sample matched the preset and manifest at 360 frames and 30 fps. Compare representative map quality and size before finalizing the provisional defaults.

### REQ-086 --- Deterministic frame evaluation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-005, REQ-069, REQ-085

**Requirement:** Compute scene state from immutable project snapshot and integer frame index; no wall-clock animation.

**Acceptance criteria:**

- [x] Repeated renders of same frame with same renderer/assets match within documented tolerance.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — The preview uses an immutable [intro snapshot](src/VanstersMapStudio.Core/Rendering/IntroSnapshot.cs). [Tests](tests/VanstersMapStudio.Tests/IntroSnapshotTests.cs) revisited seven indices across all four phases at 30000/1001 fps. Camera and foreground values matched exactly. Repeated Direct2D renders met the [two-level limit](docs/accuracy.md#intro-frame-repeatability) in every channel. Tests also covered live project edits, invalid indices, short schedules and cancellation. Release built without warnings and all 399 tests passed with no skips.

### REQ-087 --- Offscreen rendering

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-086

**Requirement:** Render at output pixel dimensions independent of display DPI and preview size.

**Acceptance criteria:**

- [x] 4K output has exact dimensions even on lower-resolution monitor.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Offscreen rendering](src/VanstersMapStudio.Core/Rendering/IntroSnapshot.cs) uses the captured intro preset and a caller-owned buffer. [Snapshot tests](tests/VanstersMapStudio.Tests/IntroSnapshotTests.cs) rendered 1920×1080 and 3840×2160 Direct2D frames after evaluating previews at simulated 100%, 150% and 200% scaling. Checks covered the projected route position, title ink bounds, last pixel, invalid buffers, cancellation and preset changes. Release built without warnings. All 402 tests passed with no skips.

**Display check** — Windows reported 2560×1600 on the test machine before and after the UHD run. The 3840×2160 output occupied exactly 33,177,600 bytes of packed BGRA pixels.

### REQ-088 --- FFmpeg and ffprobe discovery

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-007, REQ-020

**Requirement:** Let users select local FFmpeg and ffprobe executables in Settings. Probe versions and FFmpeg encoder capabilities. Keep paths machine-local. Never download, bundle or launch a tool specified by a project file.

**Acceptance criteria:**

- [x] Missing, incompatible or failing tools identify the affected executable and corrective action. Disable only affected video operations. Project editing, preview, still PNG and PNG sequence exports work with neither executable installed.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

Verification so far (REQ-088) — Settings checks both versions and libx264 availability on request. Release tests covered the compiled dialog, independent capability results, missing and incompatible tools, failure, cancellation and timeouts. Local FFmpeg passed discovery and encoding. A stand-in process exercised ffprobe responses. FFmpeg and ffprobe 9.1 subsequently passed discovery and real publication. With neither test path configured, 23 focused checks passed covering tool errors, editing, preview, stills and PNG sequences.

### REQ-089 --- Opaque video export

**Priority:** P0\
**Status:** Open\
**Dependencies:** REQ-088, REQ-087, REQ-085, REQ-039, REQ-095, REQ-096, REQ-097, REQ-099, REQ-101, REQ-129

**Requirement:** Encode opaque intro MP4 with H.264, compatible yuv420p and explicit SDR color handling. Offer configurable quality and target bitrate when supported. Warn about fine line and label quality at low bitrates.

**Acceptance criteria:**

- [ ] ffprobe verifies H.264, yuv420p, dimensions, FPS, frame count, duration and SDR tags. Compare quality and bitrate modes where supported. Reject incompatible dimensions before encoding.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-089)** — [Export an MP4 intro](README.md#export-an-mp4-intro) uses the applied duration, preset, frame rate and rate control. [Video workflow tests](tests/VanstersMapStudio.Tests/VideoExportTests.cs) exercised disabled video with PNG still available, missing tools, opaque background checks, odd dimension rejection before startup and preservation of prior output. Real FFmpeg encoded and decoded a six-frame HD route with stand-in ffprobe metadata. CRF 18 produced 23,658 bytes and an 8 Mb/s target produced 28,009 bytes on this short fixture. Both passed sample checks. Locked restore succeeded. Two clean Release builds and test runs each passed 650 tests with one skip for the unavailable real ffprobe executable.

**Remaining** — Real ffprobe 9.1 verified the stream and timing. Quality and bitrate tests passed with both tools. Resolve playback and compositing are tracked by REQ-113; WPF checks ran offscreen and no live desktop or Resolve check has been performed. No video tools were downloaded or bundled.

### REQ-090 --- Alpha video export (deferred)

**Priority:** P2\
**Status:** Open\
**Dependencies:** REQ-088, REQ-087, REQ-081, REQ-093, REQ-039, REQ-095, REQ-096, REQ-097, REQ-099, REQ-101, REQ-129

**Requirement:** Encode minimap to MOV ProRes 4444 with alpha using supported FFmpeg encoder; validate actual alpha preservation.

**Acceptance criteria:**

- [ ] Transparent and semitransparent test pixels survive decode; manual Resolve import confirms compositing.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-091 --- PNG sequence export

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-087, REQ-093, REQ-129

**Requirement:** Export numbered lossless RGBA frames as fallback and optional intermediate.

**Acceptance criteria:**

- [x] Names sort chronologically. Validate every frame in a synthetic sequence for expected dimensions, order and count, including decoded transparency samples. Works with neither video tool installed.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (REQ-091)** — [PNG sequence tests](tests/VanstersMapStudio.Tests/PngSequenceTests.cs) exported a six-frame HD intro with empty tool paths and a guard against requesting video tools. Every decoded RGBA frame matched its timeline still, including transparent and partially transparent pixels. Tests checked filenames, frame count, manifest timing, padding through the millionth frame, cancellation, mixed-folder protection and replacement of older frames. Compiled WPF tests checked switching between still and sequence inputs. Locked restore passed. Release built without warnings and 643 tests passed twice. One video test skipped each time because ffprobe was unavailable.

**Manual checks** — No live desktop or Resolve check performed. The dialog ran offscreen. See [Export a PNG sequence](README.md#export-a-png-sequence).

### REQ-092 --- Static image export

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-078, REQ-079, REQ-081, REQ-084, REQ-087, REQ-093, REQ-129

**Requirement:** Export a selected intro frame or landmark minimap as a standalone PNG with optional opaque background. Default landmark minimaps to transparent RGBA. Choose the landmark occurrence and export size independently of preview placement.

**Acceptance criteria:**

- [x] Reopen the PNG without external tools. Verify exact dimensions, transparent exterior, semitransparent edges, readable labels and the selected route occurrence against the preview. Verify opaque output on request. Exclude preview guides and footage.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (REQ-092)** — [Static PNG tests](tests/VanstersMapStudio.Tests/StillExportTests.cs) exercised the compiled dialog bindings and the production Windows encoder after reopening a synthetic project. Decoded pixels matched the labelled minimap preview within one premultiplied channel level, including partial alpha and clear corners. The tests distinguished two visits to the same location, matched the linked landmark, checked custom sizing independent of placement, white compositing, a UHD timeline frame, stale visits, rights, attribution, cancellation and declined replacement. Minimap layout tests checked label ink bounds. Locked restore passed. Release built without warnings and 639 tests passed twice. One video test skipped each time because ffprobe was unavailable.

**Manual checks** — WPF checks ran offscreen. No live desktop or Resolve check performed. Resolve verification remains under REQ-113.

### REQ-093 --- Alpha handling

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-005

**Requirement:** Use premultiplied pixels internally and convert explicitly to straight alpha for RGBA PNG stills and sequences. Define zero-alpha behavior and handle rounding at low alpha. Apply the same boundary checks if alpha video is introduced.

**Acceptance criteria:**

- [x] Decode fixtures with fully transparent, partially transparent and opaque pixels. Composite over black and white and compare against references within REQ-125 tolerances. No visible light or dark fringes.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [PNG alpha tests](docs/accuracy.md#png-alpha-conversion) covered all valid channel values, zero-alpha cleanup and Windows PNG round trips. The five-strip fixture and antialiased route preserved alpha exactly and met the one-level RGB tolerance over black and white. All 117 Release tests passed.

### REQ-094 --- Color management

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-005, REQ-007

**Requirement:** Define sRGB rendering and explicit video color metadata/conversion for Rec.709 SDR; document Resolve interpretation.

**Acceptance criteria:**

- [x] Color test chart renders within documented tolerance after decode; no unintended HDR tags.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — The [Rec.709 SDR charts](docs/accuracy.md#rec709-sdr-video) at 1080p and UHD peaked at 3 levels of RGB error against a limit of 4. FFmpeg reported limited-range BT.709 without HDR metadata. All 119 Release tests passed. Resolve playback remains under REQ-113.

### REQ-095 --- Frame streaming

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-087

**Requirement:** Stream frames through a bounded queue to the selected sink. Handle backpressure and release buffers promptly for video and PNG sequences.

**Acceptance criteria:**

- [x] Memory remains bounded as duration increases; encoder backpressure handled.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Frame streaming tests](tests/VanstersMapStudio.Tests/FrameStreamTests.cs) verified ordered delivery and reuse of exactly two buffers for both 6 and 10,000 frames per sink. Tests covered stalled writes, cancellation, failure in either direction, path redaction, broken pipe cleanup, six transparent PNG round trips and a local FFmpeg encode. Locked restore succeeded. Release built cleanly and all 539 tests passed twice with no skips.

**Manual checks** — No live desktop check performed. User-facing export commands and final publication remain under separate requirements.

### REQ-096 --- Export progress

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-095

**Requirement:** Report frame count, stage, elapsed time and estimated remaining time.

**Acceptance criteria:**

- [x] Progress is monotonic; UI remains responsive.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Progress tests](tests/VanstersMapStudio.Tests/ExportProgressTests.cs) verified ordered counts, elapsed time, estimates beyond 24 hours, repeated frames, incomplete jobs, cancellation and failed still writes. The compiled WPF view processed input with the PNG writer blocked. The local FFmpeg test reported all six frames and finished after encoding. One initial assertion read the label before WPF processed bindings. After waiting for dispatcher binding work, Release built cleanly and all 543 tests passed twice without skips.

**Manual checks** — No live desktop check performed. The progress view was exercised offscreen. Hosting it in the user-facing export commands remains part of their integration.

### REQ-097 --- Cancellation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-095

**Requirement:** Cancel rendering, validation and pending writes. Stop an active encoder or probe, release queued frames and clean temporary output.

**Acceptance criteria:**

- [x] Cancel a blocked encoder, a PNG sequence and a single frame job. The UI returns to idle, no child processes or staged files remain and completed files are untouched.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Cancellation tests](tests/VanstersMapStudio.Tests/ExportCancellationTests.cs) canceled single and sequence writes, a staged pixel check and blocked encoder and probe processes. Tests confirmed child exit by process ID, scratch cleanup, preservation of existing output and explicit failure when a lock prevented deletion. [Compiled WPF tests](tests/VanstersMapStudio.Tests/ExportProgressTests.cs) exercised Cancel during a stalled write, disabled repeat requests and verified the return to idle after cleanup. Locked restore passed. Release built cleanly and all 550 tests passed twice without skips.

**Manual checks** — No live desktop check performed. Blocked tools were redirected PowerShell processes. The suite also ran local FFmpeg. Atomic publication, media-specific validation and hosting the progress view in export commands remain separate requirements.

### REQ-098 --- Atomic output

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-003

**Requirement:** Stage output and sidecars beside the destination, validate before committing and prompt before overwrite. For sequences stage a directory and recover or roll back partial publication.

**Acceptance criteria:**

- [x] Failed export never replaces valid existing output.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Atomic output tests](tests/VanstersMapStudio.Tests/AtomicOutputTests.cs) exercised approval, refusal, write and validation errors, cancellation, existing credits, locked media, competing jobs, external edits and rollback during file and directory replacement. When another file prevented restoration, the original sequence remained available in the recovery folder. The [local FFmpeg test](tests/VanstersMapStudio.Tests/EncoderTests.cs) checked the staged MP4 header and published six frames with both credit sidecars. Locked restore succeeded. Release built cleanly and all 569 tests passed twice with zero skips.

**Manual checks** — No live desktop or power-loss test performed. Automated tests supplied overwrite decisions. The WPF prompt defaults to No. See [recovery limits](docs/export-snapshot.md#atomic-output-req-098). Format validation and user-facing export commands remain separate requirements.

### REQ-099 --- Export validation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-098, REQ-087, REQ-088, REQ-093, REQ-094

**Requirement:** Validate PNG dimensions, decoded pixels, transparency where applicable and sequence count and order with Windows imaging APIs. For video require REQ-088 and use ffprobe to check dimensions, codec, FPS, frame count, duration and color tags. Decode samples to verify visual properties.

**Acceptance criteria:**

- [x] Invalid output reported as failure, not success.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-099)** — [Output validation tests](tests/VanstersMapStudio.Tests/OutputValidationTests.cs) exercised Windows PNG decoding, dimensions, RGB and alpha corruption, truncated data, sequence names, count and order, staged failure before overwrite, video metadata, fractional timing, visual mismatches, malformed tool responses, cancellation and child cleanup. A six-frame HD export used local FFmpeg for encoding and decoding with a stand-in ffprobe report. After correcting a timeout classification race exposed by the suite, Release built without warnings and 594 tests passed twice with one skip per run. Locked restore succeeded.

**Verification update** — The [real two-tool publication test](README.md#end-to-end-export-checks) passed with FFmpeg and ffprobe 9.1 after correcting missing color tags and replacing the removed vsync option. The validator rejected the untagged output. Published HD and UHD files passed strict metadata and decoded sample checks.

### REQ-100 --- Batch export

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-089, REQ-092, REQ-099

**Requirement:** Queue intro, selected minimap PNGs and stills from the same project snapshot.

**Acceptance criteria:**

- [ ] Each job has independent status; failed job does not corrupt completed assets.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-101 --- Export manifest

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-041, REQ-099, REQ-124, REQ-126

**Requirement:** Write safe project-relative output names or basenames, export settings, source hashes, app and renderer versions, resolved fonts, applicable encoder version and credits. Exclude private paths, executable locations and raw GPS by default.

**Acceptance criteria:**

- [x] Manifest enables reproduction and excludes private raw GPS by default.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Manifest tests](tests/VanstersMapStudio.Tests/ExportSnapshotTests.cs) published a selected still, a six-frame PNG sequence and a minimap. They verified frozen settings, source selection, hashes, credit references, substitution, repeated font reports, privacy and incomplete render cleanup. [Video tests](tests/VanstersMapStudio.Tests/EncoderTests.cs) verified the local FFmpeg version and rate control with stand-in probe metadata. [Publication tests](tests/VanstersMapStudio.Tests/AtomicOutputTests.cs) covered manifest approval, tampering and rollback. After adding a missing test import and explicitly naming AssetId, Release built cleanly and 599 tests passed twice. Locked restore passed. The real two-tool test skipped both times because ffprobe is unavailable, tracked under REQ-099.

**Manual checks** — No live desktop checks performed. [Reproduction](README.md#export-manifest) requires the matching project and source files.

### REQ-102 --- Hardware encoding

**Priority:** P2\
**Status:** Open\
**Dependencies:** REQ-089, REQ-099

**Requirement:** Later probe available NVENC, QSV or AMF encoders and provide CPU fallback; keep alpha export independent.

**Acceptance criteria:**

- [ ] Unsupported hardware falls back with notice; output passes same validation.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-103 --- GPU rendering

**Priority:** P2\
**Status:** Open\
**Dependencies:** REQ-005, REQ-109

**Requirement:** Benchmark a Windows GPU backend behind the renderer interface and retain the CPU reference.

**Acceptance criteria:**

- [ ] GPU backend meets visual tolerance and improves measured performance before default adoption.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

## Quality, usability and release

### REQ-104 --- Main workspace

**Priority:** P0\
**Status:** Open\
**Dependencies:** REQ-002, REQ-047, REQ-073

**Requirement:** Provide project explorer, map preview, properties inspector and timeline with resizable panes.

**Acceptance criteria:**

- [ ] User can complete import-to-export workflow without editing JSON.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-104)** — The [main workspace](README.md#use-the-main-workspace) provides a project explorer, embedded map and timeline, and a scrollable properties inspector with three resizable dividers. [Workspace tests](tests/VanstersMapStudio.Tests/WorkspaceTests.cs) covered GPX import, preview rendering, changing duration during playback, processing, returning from detailed editing, save/reopen and project replacement. [Startup tests](tests/VanstersMapStudio.Tests/StartupTests.cs) checked the compiled layout, splitter directions and empty timeline. Release built without warnings and all 411 tests passed with no skips.

**Visual checks** — Inspected the compiled WPF workspace offscreen with a synthetic route at 1160×718 and 860×498. The inspector scrolled at the smaller size and playback advanced from frame 228 to 245 while resizing.

**Remaining** — Verify the full import-to-export workflow in the workspace once the user-facing export commands are available.

### REQ-105 --- Keyboard accessibility

**Priority:** P0\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Support keyboard navigation, visible focus and accessible control names.

**Acceptance criteria:**

- [ ] Core workflow usable without mouse except optional map placement with coordinate alternative.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-105)** — [Keyboard navigation](README.md#keyboard-navigation) covers pane traversal, map and timeline navigation, coordinate or distance entry, repeated visits and export. [Keyboard tests](tests/VanstersMapStudio.Tests/KeyboardAccessibilityTests.cs) checked compiled WPF focus targets, the focus template, pane order, keyboard shortcuts and UI Automation names. [Landmark tests](tests/VanstersMapStudio.Tests/LandmarkTests.cs) routed Enter from the coordinate field, checked that arrow keys reach the field and visit list, and verified second-visit selection and restoration. Initial test failures identified an unnamed field and missing list Tab stop. Both were corrected. Locked restore passed. Release built without warnings and 652 tests passed twice. The real FFmpeg and ffprobe integration test skipped both times because ffprobe was unavailable.

**Manual checks remaining** — Offscreen tests did not verify physical keyboard traversal or visible focus on a live desktop. Use only the keyboard to create and save a project, import a synthetic recording, move between panes, choose the second visit at a crossing, save and reopen, edit a minimap, review rights and export. Check focus visibility and return after dialogs, including cancellation. Keep REQ-061 open for the physical repeated-visit check.

### REQ-106 --- High DPI

**Priority:** P1\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Support Windows per-monitor DPI scaling.

**Acceptance criteria:**

- [ ] Controls and preview remain usable at 100%, 150% and 200% scaling.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-107 --- Error handling

**Priority:** P0\
**Status:** Complete\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Surface actionable errors without crashing; preserve current project.

**Acceptance criteria:**

- [x] Invalid input and encoder failures leave project editable.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (REQ-107)** — [Error handling tests](tests/VanstersMapStudio.Tests/ErrorHandlingTests.cs) forced an encoder process to exit with code 9. The active project, unsaved edits, saved project bytes, existing video and all three companion files survived. A retry produced a PNG and the user could still edit and save. Tests also covered invalid new project headings before discard, bad frame and layer inputs, diagnostic privacy, unavailable log storage and cancellation or declined replacement without failure records. See [recovery guidance](README.md#recover-from-an-import-or-export-error). Locked restore passed. Release built without warnings and 658 tests passed twice. One integration test skipped each time because real ffprobe was unavailable.

**Manual checks** — No live desktop check performed. The failure path used a controlled child process. Real video inspection remains open under REQ-089 and REQ-099.

### REQ-108 --- Privacy

**Priority:** P0\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Operate offline by default; no telemetry or uploads; warn before sharing raw GPS.

**Acceptance criteria:**

- [ ] Network-disabled workflow succeeds with local assets; exported metadata excludes raw coordinates unless explicitly enabled.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (REQ-108)** — The [privacy test](tests/VanstersMapStudio.Tests/PrivacyTests.cs) imported a synthetic recording and reference GPX, saved and reopened the project, rendered a preview and exported a PNG. It observed no managed HTTP, socket connection, DNS or TLS starts. The project retained raw coordinates. The manifest and both credit files excluded the tested private values and the public credit and URL survived. Tests also checked the compiled sharing warning, PNG text rejection, FFmpeg metadata options and rejection of location tags in simulated ffprobe reports. Locked restore passed. Two Release builds had no warnings and 663 tests passed each time. One integration test skipped each time because ffprobe was unavailable.

**Manual checks pending** — The host remained connected. Repeat the [offline workflow](README.md#architecture-and-privacy) on a disconnected Windows desktop and check the sharing guidance. Managed event monitoring cannot verify native or external process network activity.

### REQ-109 --- Performance benchmark

**Priority:** P1\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Measure 4K 15-second 30 fps export, peak memory and preview responsiveness on documented hardware.

**Acceptance criteria:**

- [ ] Record baseline and regression thresholds; no unsupported speed guarantee.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-110 --- Unit tests

**Priority:** P0\
**Status:** Complete\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Cover GPX parsing, distance, projection, interpolation, gaps, persistence, timeline and licence validation.

**Acceptance criteria:**

- [x] Automated tests include malformed data and boundary conditions.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (REQ-110)** — [GPX parsing](tests/VanstersMapStudio.Tests/GpxImportTests.cs) covers malformed XML, invalid coordinates and independent sample and segment limits across tracks. [Route interpolation](tests/VanstersMapStudio.Tests/RouteInterpolationTests.cs) checks distance, projection and the first representable step past a gap on both equatorial grids. [Intro timing](tests/VanstersMapStudio.Tests/IntroTimingTests.cs) checks half-frame rounding at both frame-count limits. [Licence reviews](tests/VanstersMapStudio.Tests/CommercialUseTests.cs) reject malformed saved approvals. [Project schema tests](tests/VanstersMapStudio.Tests/ProjectSchemaTests.cs) cover migration, recovery and invalid identities.

Locked restore passed. Two Release builds completed without warnings. Each run passed 670 tests including all seven new cases. The external encoder integration skipped because ffprobe was unavailable. No manual checks were required for this unit-test item.

### REQ-111 --- Rendering regression tests

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-005, REQ-125

**Requirement:** Use synthetic route and known map fixture with golden images at selected frames.

**Acceptance criteria:**

- [x] Compare with documented pixel tolerance; changes require review.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (REQ-111)** — [Golden frame tests](tests/VanstersMapStudio.Tests/GoldenFrameTests.cs) compare frames 0, 225 and 449 at 960 × 720 and 3840 × 2160 against six visually reviewed synthetic PNGs. A boundary test accepts a two-level difference and rejects three at the last pixel. [Reference settings and change review](docs/accuracy.md#reviewed-intro-frames) document the pinned font and renderer. Repeat capture matched all six files byte for byte. Locked restore passed. Two Release builds had zero warnings and each run passed 673 tests. One external integration skipped each time because ffprobe was unavailable.

### REQ-112 --- End-to-end export test

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-089, REQ-091, REQ-092, REQ-099

**Requirement:** Render synthetic transparent landmark PNGs and a sequence without external tools. Separately encode a synthetic intro using real FFmpeg and inspect it with ffprobe.

**Acceptance criteria:**

- [x] PNG tests always run and verify decoded alpha. Validate MP4 timing, dimensions and decoded samples. Missing tools skip only the video integration test with a reason. Require a passing real video run before release.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-112)** — The [end-to-end group](README.md#end-to-end-export-checks) passed all three PNG tests without configured video tools. Two synthetic visits produced distinct transparent landmark panels. Each sequence frame retained partial alpha and matched its timeline still. The real MP4 test alone skipped in this group. With installed FFmpeg and a stand-in inspection report, the published six-frame intro decoded successfully at frames 0, 3 and 5. Locked restore passed. Initial concurrent logging and cancellation signal failures passed on focused rerun. Both final Release builds had zero warnings and 674 tests passed each time with one skip.

**Release check passed** — All four end-to-end checks passed with FFmpeg and ffprobe 9.1, including inspection of the published six-frame MP4 and decoded frames 0, 3 and 5. Both final Release builds had zero warnings and all 676 tests passed twice with zero skips.

### REQ-113 --- Resolve acceptance test

**Priority:** P0\
**Status:** Open\
**Dependencies:** REQ-089, REQ-092, REQ-099, REQ-082

**Requirement:** Import the intro MP4 and transparent landmark PNG into Windows DaVinci Resolve. Place the PNG bottom left over contrasting footage, adjust duration and inspect labels at intended scale.

**Acceptance criteria:**

- [ ] Record Resolve version and edition, timeline FPS, output sizes and placement. Check a 10–15 second UHD intro for timing and color. Inspect PNG edges and text over light and dark footage at the chosen size. No unexpected matte, color shift or timing mismatch.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Preparation (REQ-113)** — The [fixture test](tests/VanstersMapStudio.Tests/ResolveAcceptanceTests.cs) saved and reopened a synthetic 12-second UHD hike at 30 fps. It checked the 960 × 720 landmark PNG and reference frames 0, 180 and 359. The label and rounded panel edges were reviewed over black and white stills outside Resolve. Locked restore passed. Two final Release builds had no warnings. Each run passed 675 tests with one skip for missing ffprobe.

**Manual acceptance pending** — The installed Resolve executable reports 21.2.2.9. The regenerated UHD H.264 MP4 passed ffprobe inspection at 30 fps, 360 frames and 12 seconds with limited-range BT.709 yuv420p. FFmpeg decoded frames 0, 180 and 359 for comparison. No Resolve session was run. Complete the [acceptance record](docs/resolve-acceptance.md) with the actual edition, timeline, placement, playback and compositing results.

### REQ-114 --- User documentation

**Priority:** P0\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Document setup, local FFmpeg and ffprobe configuration, PNG-only use without video tools, settings limits, QGIS workflow, licences, projects, landmark selection and exports. Include Resolve instructions for placement and still duration.

**Acceptance criteria:**

- [ ] New user can follow steps from a clean Windows 11 setup to first video; this does not require an installer.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-114)** — The [first-video guide](docs/first-video.md) includes a synthetic GPX and example Lookout PNG. All 13 local links and targets resolved. The [fixture test](tests/VanstersMapStudio.Tests/ResolveAcceptanceTests.cs) now reads the same GPX, verifies six points in one segment and reopens the saved landmark. The retained run exported the guide's stills and MP4 using FFmpeg and ffprobe 9.1. Inspection confirmed 360 frames at 30 fps, 3840 × 2160 and 12 seconds. Locked restore and two warning-free Release builds passed. All 676 tests passed twice without skips.

**Manual check pending** — On a clean Windows 11 x64 machine, have a first-time user follow the guide without coaching. Record any missing prerequisites or unclear controls, confirm the PNG path works with blank tool settings, then check the saved intro and overlay against the example. Resolve playback remains separate under REQ-113.

### REQ-115 --- Packaging

**Priority:** P1\
**Status:** Open\
**Dependencies:** None beyond foundation and applicable cross-cutting constraints

**Requirement:** Provide a Windows x64 portable release build and first-run instructions without requiring an installer; review native dependencies and FFmpeg distribution rights.

**Acceptance criteria:**

- [ ] Clean Windows machine launches app; third-party notices included.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-116 --- CLI automation

**Priority:** P2\
**Status:** Open\
**Dependencies:** REQ-100

**Requirement:** Later provide headless project export with preset and output directory arguments.

**Acceptance criteria:**

- [ ] Exit codes distinguish success, validation failure and cancellation; output matches desktop render.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-117 --- Release checklist

**Priority:** P0\
**Status:** Open\
**Dependencies:** REQ-113, REQ-112, REQ-114, REQ-008, REQ-105, REQ-107, REQ-108, REQ-110, REQ-111

**Requirement:** Document dependency review, tests, sample export and known limitations.

**Acceptance criteria:**

- [ ] Record evidence for every other P0 item, including clean-machine startup, offline PNG checks, real video integration and manual Resolve acceptance. Document known limitations and remaining work before marking the release ready.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-117)** — The [release checklist](docs/release-checklist.md) is intended to index all other P0 requirements, and DependencyTests checks coverage and evidence file paths. The hosted run for `f208ede` exposed a P1 REQ-145 entry in that P0 index; remove or correctly classify it and rerun the checklist test. Reviewed the Release output and dependency inventory. Cleaned Release, restored locked dependencies and built twice without warnings. Both full runs passed 677 tests with zero skips using FFmpeg and ffprobe 9.1. All four end-to-end tests passed. With both tool paths unset, three PNG checks passed and only the video test skipped in that group. Regenerated the 12-second UHD intro and landmark overlay. Inspection confirmed 360 frames at 30 fps and the expected limited-range BT.709 tags.

**Follow-up** — The P1 REQ-145 entry has been removed from the P0 index, and the local checklist test passes.

**Decision** — Hold release for the outstanding checks in the checklist, including clean-machine and hosted CI evidence, a disconnected run, live keyboard and workspace checks and the deferred Resolve session.

## Project integrity, reproducibility and export safeguards

### REQ-118 --- Atomic project saves

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-013

**Requirement:** Stage the document beside its destination, validate it and commit only after referenced assets are safely available. Preserve the last good project and handle interrupted writes separately from autosave.

**Acceptance criteria:**

- [x] Simulated interruption, disk full and denied access leave the last saved project readable and edits dirty. Recovery identifies valid staged data without silently replacing files.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Atomic save tests](tests/VanstersMapStudio.Tests/AtomicSaveTests.cs) simulated interruption, disk full, denied access, truncated output and valid JSON with changed bytes. A Windows file lock also blocked replacement. Original files stayed readable and edits remained unsaved. [Manual-save recovery](README.md#recover-an-interrupted-save) created a separate copy and rejected malformed documents, unsupported versions and missing or changed assets. All 191 Release tests passed.

### REQ-119 --- Missing or changed assets

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-012, REQ-015, REQ-120

**Requirement:** Verify referenced assets against stored hashes on open and before use. Report missing, unreadable and changed files by layer. Allow safe inspection of unaffected content.

**Acceptance criteria:**

- [x] Missing GPX, changed raster and unreadable asset fixtures produce actionable diagnostics. Block affected exports until resolved or the optional layer is explicitly hidden. Never substitute data silently.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far** — [Open project](README.md#open-a-project) reports asset issues by type, provider and relative path. Release tests covered missing GPX, changed map data, locked files, size limits, unaffected reads, recovery and WPF warnings. Licence review requires a verified selection. Tests confirmed that only explicitly hidden optional layers can bypass verification. All 218 tests passed.

**Follow-up (REQ-129)** — The coordinator identified a missing, changed or locked reference GPX by layer before review and refused publication. Explicitly hiding the optional reference allowed native PNG output. Under REQ-107, the [reference tests](tests/VanstersMapStudio.Tests/ReferenceRouteTests.cs) and [offline map tests](tests/VanstersMapStudio.Tests/OfflineMapTests.cs) checked the export dialog model for a locked reference, a missing recording and a changed raster. Each blocked publication and identified the layer with recovery guidance and a diagnostic ID. Hiding the optional raster allowed export without its credits.

### REQ-120 --- Project path containment

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-011

**Requirement:** Resolve managed asset paths under the project root. Reject absolute paths, traversal and links or junctions escaping the root on read or write. Treat explicit user-selected imports and export destinations separately.

**Acceptance criteria:**

- [x] Traversal, rooted paths and escaping reparse points cannot read or overwrite external files. Valid moved projects and nested asset paths work.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Managed asset tests](tests/VanstersMapStudio.Tests/ProjectAssetsTests.cs) covered nested Unicode paths after a project move, exclusive creation, traversal, absolute and device paths, alternate streams, hard links and real Windows junctions including directory replacement. External files stayed intact. Locked Release build passed with all 170 tests.

### REQ-121 --- Configurable resource limits

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-020

**Requirement:** Expose maximum project and GPX bytes, sample count, raster file bytes, width, height, decoded pixel count, decoded memory and cache budget in Settings and its local file. Document conservative defaults, units and hard safety bounds. Allow higher budgets after a capacity check and warning.

**Acceptance criteria:**

- [x] Validate before expensive allocation and during streaming with checked arithmetic. Test boundary values, oversized compressed images, overflow and invalid settings. Limits persist across restart. Reject unsafe operations with actionable guidance while preserving current work.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — Settings expose all nine limits with version 1 compatibility, documented bounds, capacity checks and confirmation for increases. The build passed without warnings and all 55 tests passed. Tests cover restart, a growing stream, compressed PNG metadata, row pitch overflow, cache and sample counts, rejected increases and invalid files. REQ-012 and REQ-021 verified project and GPX reader limits. The REQ-117 review confirmed that OfflineMapTests reject raster width, pixel, decoded memory and cache overruns without publishing an asset.

REQ-036 checks encoded bytes, dimensions, pixel count, decoded size and the cache budget before allocating the map. The managed copy also enforces the file limit while streaming. Keep open for aggregate cache enforcement.

### REQ-122 --- Concurrent editing and save conflicts

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-118, REQ-012

**Requirement:** Detect another writer and external changes since open. Offer safe read-only access or cancellation and preserve unsaved edits on conflicts.

**Acceptance criteria:**

- [x] Two instances and an external modification cannot silently overwrite newer data. Closing or recovering from a crash permits a subsequent valid save.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Concurrent editing](README.md#concurrent-editing) uses a Windows reservation for the project path and checks the saved hash before replacement. All 220 Release tests passed, including two independent sessions, read-only access, declined replacement, retry after close and an external edit with unchanged length and timestamp. A separate Windows process held a test reservation and exited without disposing it. The second process detected contention and could immediately reacquire the reservation after exit.

### REQ-123 --- Route replacement and landmark associations

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-025, REQ-061, REQ-076, REQ-077

**Requirement:** Preview affected landmarks and minimaps before replacing a recording. Require confirmation for reassignment or removal. Preserve unresolved links visibly until explicitly resolved.

**Acceptance criteria:**

- [x] Cancel and undo restore the previous route and links. No automatic nearest-crossing reassignment occurs. Unresolved compositions cannot export.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-123)** — [Replace a recorded GPX](README.md#replace-a-recorded-gpx) keeps the active recording intact while each affected visit is unresolved. The review lists linked minimaps and requires an explicit assignment or removal before copying the new recording. [Replacement tests](tests/VanstersMapStudio.Tests/RecordingReplacementTests.cs) covered the compiled WPF dialog, repeated crossings, standalone and linked maps, cancellation, stale reviews, read-only access, incompatible place labels, one-step undo and redo, bounded recording history, save/reopen and rejection of stale minimap visits by the snapshot. Locked restore passed. Release built with no warnings and all 513 tests passed twice with no skips.

**Manual checks** — No live desktop check performed. Tests used synthetic GPX files and an offscreen dialog.

**Follow-up (REQ-092)** — Unresolved proposals cannot become active compositions. The static PNG workflow rejected a stale minimap choice after removal of its linked landmark and published no files.

### REQ-124 --- Font availability and reproducibility

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-049, REQ-005

**Requirement:** Record requested and resolved font identity, fallback order and applicable usage rights. Warn about substitution and remeasure labels consistently. Never copy restricted fonts automatically.

**Acceptance criteria:**

- [x] Missing font and unsupported glyph fixtures show visible diagnostics. Preview and export agree on layout and manifests record substitutions.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification (REQ-124)** — Seven [font tests](tests/VanstersMapStudio.Tests/FontResolutionTests.cs) covered ordered fallback, missing families, unsupported Unicode, mixed faces, remeasurement, cancellation and reopening without copying fonts. The compiled [project summary](README.md#check-map-fonts) displayed both warnings. WPF preview and decoded PNG pixels matched, with identical serialized [font reports](docs/font-resolution.md) for the frame. The locked Release build passed without warnings and all 328 tests passed with zero skips.

**Follow-up** — REQ-101 verified a published PNG manifest with the missing requested title family, its ordered fallback and actual Arial substitution. The manifest excluded the title and local licence description.

**Manual checks** — None recorded. Automated checks covered the compiled warnings, layout, rendered pixels and published record.

### REQ-125 --- Geographic and rendering tolerances

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-003

**Requirement:** Document independently sourced control points, expected values, units and numerical pass thresholds for geodesic distance, projection, inverse transforms, raster alignment, pixel differences, alpha and decoded color before accepting the relevant features.

**Acceptance criteria:**

- [x] Fixtures on both sides of documented thresholds pass or fail as expected. Record reference provenance, resolution and environment. Distinguish synthetic correctness from verified real-world alignment.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Accuracy checks](docs/accuracy.md) document the reference sources, expected values, units, resolutions, environment and pass limits. Seven offline tests check numerical boundaries, per-channel deviations and raster control arithmetic. Locked Release build passed with zero warnings and all 62 tests passed. Production measurements and real-world alignment remain separate feature checks.

### REQ-126 --- Export snapshot isolation

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-086, REQ-015, REQ-039, REQ-119, REQ-124

**Requirement:** Freeze project state, approved sources, asset identities, fonts and output settings per job. Pin resources or fail safely if content changes. Release them on completion, failure or cancellation.

**Acceptance criteria:**

- [x] Edits during export do not alter later frames or credits. A changed source cannot silently mix content across frames. A subsequent job sees the latest edits.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Export snapshots](docs/export-snapshot.md) capture a private composition, reviewed source identities, verified read handles and a DirectWrite collection. [Snapshot tests](tests/VanstersMapStudio.Tests/ExportSnapshotTests.cs) checked edits during review and rendering, recording replacement, subsequent jobs, credit sidecars, hidden sources, font lifetime, minimap PNGs, same-length tampering and cleanup on completion, rejection, failure and cancellation. [Offline map tests](tests/VanstersMapStudio.Tests/OfflineMapTests.cs) checked pinned PNG content after reopen. [Encoder tests](tests/VanstersMapStudio.Tests/EncoderTests.cs) streamed six HD frames to local FFmpeg while changing the live theme, title and duration. The last input frame matched the pre-edit pixels exactly. Locked restore succeeded. Release built without warnings and all 520 tests passed twice with no skips.

**Manual checks** — No live desktop check performed. Tests used synthetic data and temporary output files. REQ-129 covers routing every output through the shared coordinator.

### REQ-127 --- Relink and repair assets

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-119, REQ-123

**Requirement:** Let users locate missing assets, verify hashes and explicitly review substitutions, provenance and affected links before committing.

**Acceptance criteria:**

- [ ] Matching assets restore references. Changed content requires confirmation and renewed rights review where applicable. Cancellation preserves the original project.
- [ ] Relevant automated tests pass, or manual verification is documented where automation is impractical.

### REQ-128 --- Output sizing and resource preflight

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-085, REQ-121

**Requirement:** Require explicit output dimensions before generation. Show FPS, duration and exact frame count for timed outputs. Estimate raw working memory from stride, buffer count and render surfaces. Show available memory and disk space when known. Document warning thresholds, respect configured limits and distinguish raw frame cost from compressed file size.

**Acceptance criteria:**

- [x] At 3840×2160 BGRA, 30 fps and 15 seconds show 450 frames and about 31.6 MiB per raw frame. A 40 Mb/s target estimates 75 MB of video. Label quality-based size uncertain. Estimate sequence disk needs separately. Warn before large jobs, allow resize or cancel and block hard limit violations before allocation.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification** — [Check output size](README.md#check-output-size) compares MP4, PNG sequence, single intro PNG and minimap PNG costs. [Preflight tests](tests/VanstersMapStudio.Tests/OutputPreflightTests.cs) verified 450 UHD frames, 31.6 MiB per frame, 126.6 MiB working memory with one output buffer (158.2 MiB for timed output with two buffers under REQ-095), 75 MB at 40 Mb/s, 14,238.3 MiB of uncompressed sequence data, fractional playback duration, quality mode, capacity thresholds, cancellation and hard limits before asset access. Compiled WPF and minimap tests covered resizing drafts and preserving applied dimensions. Locked restore succeeded. After correcting a missing import and a test variable name, Release built without warnings and all 526 tests passed twice with no skips.

**Manual checks** — No live desktop check performed. Offscreen tests exercised the compiled dialog and local capacity queries. The shared coordinator and user-facing generation commands remain under their own requirements.

### REQ-129 --- Shared export safeguards

**Priority:** P0\
**Status:** Complete\
**Dependencies:** REQ-039, REQ-040, REQ-041, REQ-084, REQ-093, REQ-094, REQ-096, REQ-097, REQ-098, REQ-099, REQ-101, REQ-123, REQ-126, REQ-128

**Requirement:** Route every output through a common coordinator. Enforce visible-layer rights, readable credits, snapshot isolation, sizing, applicable color and alpha handling, bounded memory, progress, cancellation, staged writes, validation and manifests. Use native PNG checks independently of video tools.

**Acceptance criteria:**

- [x] For each format test unapproved layers, cancellation, invalid output and write failure. Preserve prior files and credits, clean staging and report errors. Test sequence and sidecar rollback. No output is reported successful before validation and publication.
- [x] Relevant automated tests pass, or manual verification is documented where automation is impractical.

**Verification so far (REQ-129)** — The [shared coordinator](src/VanstersMapStudio/ExportCoordinator.cs) runs preflight, review, isolated rendering, progress, cancellation, validation and publication for intro PNG, minimap PNG, PNG sequences and MP4. [Coordinator tests](tests/VanstersMapStudio.Tests/ExportCoordinatorTests.cs) exercised refused rights, cancellation, invalid data and write failure for each kind, preserving existing media, credits and manifests. They verified rollback with a locked manifest, export-only hiding, stale minimap selection, declined capacity warnings, missing, changed and locked reference files, unreadable credits and rejection of transparent video. [Transaction tests](tests/VanstersMapStudio.Tests/AtomicOutputTests.cs) verified recovery after a failed directory rename. Native PNG tests ran without video tools. Local FFmpeg encoded and decoded a credited six-frame video with stand-in probe metadata. Locked restore succeeded. Release built without warnings and 633 tests passed twice. The installed FFmpeg and ffprobe test skipped both times because ffprobe is unavailable.

**Manual checks** — No live desktop check performed. REQ-092 and REQ-091 exercised the production PNG encoder and dialog model for stills and sequences. REQ-089 verified missing tool and transparency handling and compared both video modes with real FFmpeg. The real ffprobe 9.1 publication test subsequently passed for both HD and UHD. The coordinator returns a committed result only after validation and publication.

## Manual testing follow-up — 2026-12-20

The outstanding P0 acceptance checks remain release blockers and take precedence over starting new P1 implementation. The P1 rows below are the ordered follow-up queue, not release-readiness gates. REQ-146 awaits keyboard verification; after that, REQ-140 is the next implementation item.

| Order | Priority | Work in sequence | Reason |
| --- | --- | --- | --- |
| 1–2 | P1 | 146 Segment order → 140 Bevel joins | Correct playback jumps before checking sharp turns. Request the screenshot when starting 140. |
| 3–4 | P1 | 130 Exit → 131 Close project | Add the Exit command through the existing close flow, then make project switching reliable. |
| 5–6 | P1 | 133 Toolbar and menus → 143 Toolbar Export | Establish the shared commands and expose export as soon as the toolbar exists. |
| 7–11 | P1 | 137 Properties visibility → 138 Contextual Properties and editor layout → 136 GPX assets → 141 Route and map colors → 144 Editor and preview labels | Decide where editing and preview happen before moving controls and changing label visibility. |
| 12–14 | P1 | 135 Notification bar → 134 Help and About → 142 Fonts and licensing | Provide a home for warnings and licence guidance before adding custom font choices. |
| 15 | P1 | 139 Application icon | Confirm the hiking artwork and check small-size legibility. |
| 16 | P2 | 132 Main screen visuals | Choose the visual content after the main screen and project navigation settle. |

### REQ-130 --- File menu exit

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-105

**Requirement:** Add File → Exit with X as the access key (WPF E_xit).

**Acceptance criteria:**

- [ ] Opening File and pressing X exits through the usual window-close flow. Cancel or a failed save keeps the project open.
- [x] Compiled WPF tests verify the X access-key header and that canceling the standard window close keeps the window open.

**Verification so far (REQ-130)** — The File → Exit command calls `Window.Close()`, reusing the existing unsaved-project prompt and its save-failure handling. `StartupTests.ExitMenuUsesCancelableWindowCloseFlowAndXAccessKey` verified the compiled menu entry, access-key header, cancelable close event and successful close.

**Manual check pending** — Open File and press X with no unsaved project, then with unsaved edits. Verify Cancel and a failed save leave the window open.

### REQ-131 --- Close project

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-104

**Requirement:** Add File → Close Project to return to the main screen without exiting.

**Acceptance criteria:**

- [ ] With a project open, honor save, discard and cancel. On successful close stop playback, release project resources and clear the workspace. A new or existing project can then be opened.

### REQ-132 --- Main screen visuals

**Priority:** P2\
**Status:** Open\
**Dependencies:** REQ-131

**Requirement:** Give the no-project screen more visual content. Artwork and layout are TBD.

**Acceptance criteria:**

- [ ] Agree on a design before implementation. Verify it on startup and after closing a project, with New and Open easy to find at supported display scales.

### REQ-133 --- Workspace toolbar and menus

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-104, REQ-105

**Requirement:** Move all left-side buttons to the toolbar. Mirror their functionality in View. Order the top-level menus File, Edit, View, Settings, Help.

**Acceptance criteria:**

- [ ] Inventory each existing left-side action and verify its toolbar and View commands share behavior, availability and keyboard access. Keep commands reachable at narrow widths.

### REQ-134 --- Help and About

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-133

**Requirement:** Add Help → Help and Help → About, each with a separate dialog.

**Acceptance criteria:**

- [ ] Help opens local guidance offline. About identifies Vansters Map Studio and shows the application version from the build. Both dialogs support keyboard dismissal.

### REQ-135 --- Project notification bar

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-133, REQ-108

**Requirement:** Move the “Keep .vmsproj and Assets private” reminder from the left pane to a reusable full-width bar directly below the toolbar. Support size, performance and licensing warnings too.

**Acceptance criteria:**

- [ ] Show the privacy reminder for a new project without a .vmsproj path. Keep it after a canceled or failed first save, remove it after success and omit it for previously saved projects with unsaved edits.
- [ ] A right-aligned × dismisses the reminder for that project lifetime only. Other warnings and subsequent new projects remain eligible.
- [ ] Use accessible black text on yellow-orange, with keyboard dismissal and readable contrast in high contrast mode. Start at one row, wrap up to three rows and scroll vertically beyond three.

### REQ-136 --- GPX assets in Properties

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-104

**Requirement:** Move GPX asset information from the left pane into Properties.

**Acceptance criteria:**

- [ ] Verify imported and reopened GPX details, including asset status and any recovery actions, remain accessible.

### REQ-137 --- Properties visibility and shortcut

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-104, REQ-105

**Requirement:** Add a top-right × to temporarily hide Properties. Reopen or focus it with View → Properties or F4, matching [Visual Studio Properties Window](https://learn.microsoft.com/en-us/visualstudio/ide/default-keyboard-shortcuts-in-visual-studio?view=visualstudio).

**Acceptance criteria:**

- [ ] Show command availability and shortcut consistently. Hiding and reopening preserves selection and edits. Verify keyboard focus and avoid conflicts with Alt+F4.

### REQ-138 --- Contextual Properties and editor layout

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-137

**Requirement:** Offer Properties on applicable map, route, timeline, title and other asset context menus. Evaluate integrating Open Map into the main editor and using a separate animation Preview dialog with Export.

**Acceptance criteria:**

- [ ] Record the layout decision before changing the editor. For each applicable item, right-click or keyboard context menu opens the correct inspector or focuses the item in the relevant editor, including when Properties was hidden.
- [ ] If integrated, retain existing editing tools and verify Preview plays the animation and invokes the shared export flow.

### REQ-139 --- Application icon

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-002

**Requirement:** Provide a Windows application icon. Preferred artwork is the existing circular yellow and black hiking position marker.

**Acceptance criteria:**

- [ ] Confirm artwork choice and usage rights. Check legibility in Explorer, window chrome and taskbar at small and large sizes.

### REQ-140 --- Bevel route joins by default

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-013, REQ-050, REQ-051

**Requirement:** Default new routes to Bevel joins to trim spikes at abrupt turns. Manual testing found the existing Bevel option resolves the jagged edges.

**Acceptance criteria:**

- [ ] Ask for the user’s screenshot when starting this item. Compare sharp turns in editor, preview and export. Preserve existing saved join choices and allow other joins.

### REQ-141 --- Route and map colors in Properties

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-049, REQ-137

**Requirement:** Expose route and map color controls in Properties.

**Acceptance criteria:**

- [ ] Verify independent changes update the editor, preview and export consistently, support undo and redo and survive save and reopen.

### REQ-142 --- Font choices and licensing guidance

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-124, REQ-134, REQ-135

**Requirement:** Move Maps Fonts and Usage licensing guidance from Properties to Help. Explain default and example fonts and let users select custom fonts they download and install locally.

**Acceptance criteria:**

- [ ] Verify a user-installed font in preview and export, including save, reopen and missing-font fallback. Preserve font identity and rights checks without automatic downloads or redistribution.
- [ ] Use the notification bar to remind users to check video usage rights for each publication destination. Keep required source credits and approval checks intact.

### REQ-143 --- Toolbar Export

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-133, REQ-129

**Requirement:** Add an Export button to the toolbar.

**Acceptance criteria:**

- [ ] Verify it uses the existing export dialog, command availability, validation, rights review and overwrite safeguards.

### REQ-144 --- Editor and preview labels

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-104

**Requirement:** Hide hike title and location labels on the editing map while retaining them in the composed preview and output.

**Acceptance criteria:**

- [ ] Verify the labels remain editable and that switching views neither deletes them nor changes saved visibility or export placement.

### REQ-145 --- Moving marker speed

**Priority:** P1\
**Status:** Complete\
**Dependencies:** REQ-073

**Requirement:** Add a discoverable speed control in the map editor so users can slow the current marker animation.

**Acceptance criteria:**

- [x] Verify slower and faster settings over the same route, with clear units or duration feedback. Preserve the setting on reopen and match timing across playback, scrubbing and export.

**Verification** — [Marker speed tests](tests/VanstersMapStudio.Tests/MarkerSpeedTests.cs) measured 25% and 75% progress after 4.5 seconds of travel on the same route with 18 and 6 seconds selected. Scrubbing and reopened export frames matched playback. Tests also covered undo, read-only access, invalid edits, pending drafts, custom phases and fractional frame rates. [Compiled WPF controls](tests/VanstersMapStudio.Tests/ViewportTests.cs) updated the frame range and playhead. Both Release builds passed without warnings and all 687 tests passed twice without skips. No live desktop check.

### REQ-146 --- Manual GPX segment ordering

**Priority:** P1\
**Status:** Open\
**Dependencies:** REQ-021, REQ-026, REQ-061, REQ-069, REQ-076

**Requirement:** Let users rearrange out-of-order GPX segments to correct playback jumps. Reported example is Hermit Lake from the Nastawgan Trails website.

**Acceptance criteria:**

- [ ] Use a synthetic out-of-order fixture. Show the order and segment endpoints, allow keyboard reordering, undo and restore of source order. Keep original GPX bytes and points within each segment intact.
- [x] Persist order across reopen. Verify preview and export follow it without drawing or counting artificial gap connections. Preserve landmark and timeline associations or surface conflicts before applying changes.

[Segment order tests](tests/VanstersMapStudio.Tests/SegmentOrderTests.cs) cover synthetic recordings, compiled WPF controls, undo and redo, source restoration, GPX integrity, invalid orders, cancellation, gap distances, separate strokes and landmark reveal frames in preview and export.

**Manual check pending.** Open Properties → Segment order with a multi-segment recording. Using only the keyboard, select a segment, move it with Alt+U and Alt+D and check that selection follows it. Apply, undo with Ctrl+Z, then try Restore source order on a reordered project.

## Remaining decisions and validation

- Verify Windows offscreen rendering, text quality, deployment and resource use with representative synthetic fixtures. Escalate shortcomings for review before considering any third-party library.
- Confirm the available FFmpeg build, encoder controls, external tool licences and Resolve version and edition. Compare quality and size using a representative 4K route with fine text. Verify PNG placement in the first edit.
- Confirm final brand colors, fonts, artwork, timeline FPS, output dimensions and minimap footprint. Obtain recorded GPX, raster coverage and any official route permissions.

## Definition of done for first release

Implement and verify every P0 requirement. Enforce REQ-129 on all export paths. Record clean build and test results, a real video integration run, manual Resolve acceptance and remaining P1/P2 work. Never export an unapproved layer. Do not claim real geographic accuracy until the recorded route and basemap alignment have been verified.
