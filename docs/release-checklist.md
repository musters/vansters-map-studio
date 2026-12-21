# First release checklist

**Decision — hold.** Local results cover development build 0.1.0 on Windows x64. The [backlog](../BACKLOG.md) owns status and detailed acceptance evidence. A passing suite alone cannot clear the manual checks. Record the final commit, version, environment, reviewer, date and evidence for each outstanding check before changing this decision.

## Checks before release

- [ ] **REQ-001, REQ-009, REQ-114** — Run the [Windows workflow](../.github/workflows/windows.yml) on the candidate commit and retain its run URL. On clean Windows 11 x64, follow the [first-video guide](first-video.md) from source through launch and first export. Record the SDK, OS and any assistance a new user needed.
- [ ] **REQ-104** — Use the workspace without editing JSON. Save a project with terrain, reference GPX, repeated visits, a landmark, a linked minimap and custom timing. Move the whole folder, reopen and compare identities, hashes, rights, projection, camera, layers, theme and preset. Export again and compare media and credits.
- [ ] **REQ-037, REQ-108** — On a network-disabled machine, start with both video paths blank. Import the local sample, preview, save and reopen. Export a transparent landmark PNG and numbered sequence without a map. Check decoded edges and order. Check for GPS leakage and unwanted network activity. Configure local tools while still offline and export the route-only MP4. Record the disconnected state and results.
- [ ] **REQ-117** — Repeat the layer demonstration on a live desktop with an authorized local raster, recording terms and alignment controls. Confirm terrain and reviewed reference opacity changes preserve required credits.
- [ ] **REQ-061, REQ-105** — Complete the [keyboard workflow](../README.md#keyboard-navigation) on a live desktop. Select the second visit on a loop, save and reopen, check the reveal and minimap progress, and confirm visible focus through export and cancellation.
- [ ] **REQ-089, REQ-113** — Complete the [Resolve acceptance record](resolve-acceptance.md). Record edition, timeline, actual playback, color, placement, duration, edges and readability. Include the REQ-092 still. Playback was deferred.
- [ ] **REQ-117** — Reconcile all P0 sections and review the final distribution against the dependency inventory. Attach the evidence and obtain a release decision. Do not include private projects, diagnostics, test outputs or external tools.

## Local verification

Run the [locked Release build](../README.md#windows-build-verification) from the repository root. For a clean build run `dotnet clean -c Release` first. Configure both [video test variables](../README.md#encoder-verification) in the test shell. Require all four [end-to-end checks](../README.md#end-to-end-export-checks) with zero skips. Repeat the PNG group without either variable and verify that only the video case skips in that group.

| Check | Evidence |
| --- | --- |
| Dependency review | [Inventory](../DEPENDENCIES.md) and lock checks. Local Release output contains the app host, five first-party assemblies and their symbols, runtime configuration and dependency manifest. No packaged renderer, GIS library, test dependency, external tool or font. Review the actual distribution again before shipping. |
| Clean build and suite | See REQ-117 in the [backlog](../BACKLOG.md) for the latest run. Local success does not establish hosted CI or clean-machine startup. |
| PNG only | The [sample track](North-Ridge.gpx) yields six points in one segment. Inspect the [960 × 720 landmark](Lookout.png), transparent corners, label and route. Sequence tests compare decoded frames with timeline stills. |
| Video | Use the [fixture command](resolve-acceptance.md#prepare-local-media) with both tools. Inspect North Ridge.mp4 and its three companion files. Expect H.264, 3840 × 2160, 30 fps, 360 frames, 12 seconds and limited-range BT.709 yuv420p. Check frames 0, 180 and 359 against the references. |
| Failure handling | Reject stale rights, corrupt inputs and failed validation. Cancel a running job. Existing exports and companions must remain intact. |

The local sample from base commit `47131d3` produced MP4 SHA-256 `AF679750B9A9B6570EF94FE2439A33CDC77C16613353C2EFC60FA73B60B5247E`. FFmpeg and ffprobe 9.1 confirmed the values above. Both the MP4 and Lookout PNG had a manifest and text and JSON credits. The hash identifies this run only.

## Limitations and later work

Synthetic controls verify calculations and rendering. Real route and map alignment still require independent local checks. Confirm real footage rights, font terms, final artwork, colors, timeline rate and panel scale. Compare fine labels and red strokes at different UHD bitrates before choosing delivery defaults. The golden tests require the [reference font and rendering environment](accuracy.md#reviewed-intro-frames).

Open follow-ups are listed by backlog suffix. They do not gate P0.

- **P1** — Project and file management 014, 018, 019, 127. Geography and maps 023, 030–033, 035, 042–045, 057, 058. Labels and animation 066, 070–072, 075, 080. Batching 083, 100. Desktop and delivery 106, 109, 115.
- **P2** — Transparent video 090, hardware encoding 102, GPU rendering 103 and CLI automation 116.
- **[Manual testing priorities](../BACKLOG.md#manual-testing-follow-up--2026-12-20)** — 130–131 and 133–146 lead the P1 queue, with segment ordering awaiting a live keyboard check and bevel joins next. Main screen visuals (132) are P2. No installer or third-party component is assumed.

## P0 evidence index

Each row links to representative checks for the listed IDs. Consult the individual backlog entries for full criteria, earlier results and pending acceptance. REQ-117 itself is tracked above.

| Requirements | Coverage | Evidence |
| --- | --- | --- |
| REQ-001 | Compiled x64 WPF launch surface | [Startup](../tests/VanstersMapStudio.Tests/StartupTests.cs) |
| REQ-002, REQ-003, REQ-004 | Project boundaries, composition and observable state | [Dependency](../tests/VanstersMapStudio.Tests/DependencyTests.cs), [CompositionRoot](../tests/VanstersMapStudio.Tests/CompositionRootTests.cs), [ViewModel](../tests/VanstersMapStudio.Tests/ViewModelTests.cs) |
| REQ-005, REQ-087 | CPU drawing and offscreen rendering | [FrameRenderer](../tests/VanstersMapStudio.Tests/FrameRendererTests.cs), [IntroSnapshot](../tests/VanstersMapStudio.Tests/IntroSnapshotTests.cs) |
| REQ-006, REQ-046, REQ-125 | Grid selection, reference coordinates and tolerances | [ProjectProjection](../tests/VanstersMapStudio.Tests/ProjectProjectionTests.cs), [Utm](../tests/VanstersMapStudio.Tests/UtmTests.cs), [Accuracy](../tests/VanstersMapStudio.Tests/AccuracyTests.cs) |
| REQ-007, REQ-088 | Encoder process and local tool discovery | [Encoder](../tests/VanstersMapStudio.Tests/EncoderTests.cs), [VideoTool](../tests/VanstersMapStudio.Tests/VideoToolTests.cs) |
| REQ-008 | Production references and locked test package inventory | [Dependency](../tests/VanstersMapStudio.Tests/DependencyTests.cs) |
| REQ-009 | Local build prerequisites only. Hosted run pending | [Dependency](../tests/VanstersMapStudio.Tests/DependencyTests.cs) |
| REQ-010, REQ-107 | Private diagnostics and editable failure recovery | [LocalDiagnosticLog](../tests/VanstersMapStudio.Tests/LocalDiagnosticLogTests.cs), [ErrorHandling](../tests/VanstersMapStudio.Tests/ErrorHandlingTests.cs) |
| REQ-011, REQ-017 | Project creation and dirty state | [AdventureProject](../tests/VanstersMapStudio.Tests/AdventureProjectTests.cs), [ViewModel](../tests/VanstersMapStudio.Tests/ViewModelTests.cs) |
| REQ-012, REQ-013 | Reopen, portable assets, identity and saved approvals | [Round trip](../tests/VanstersMapStudio.Tests/ProjectRoundTripTests.cs), [OpenProject](../tests/VanstersMapStudio.Tests/OpenProjectTests.cs), [ProjectStorage](../tests/VanstersMapStudio.Tests/ProjectStorageTests.cs) |
| REQ-015, REQ-120 | Managed copies and containment | [ManagedAssetStore](../tests/VanstersMapStudio.Tests/ManagedAssetStoreTests.cs), [ProjectAssets](../tests/VanstersMapStudio.Tests/ProjectAssetsTests.cs) |
| REQ-016, REQ-118, REQ-122 | Migration, recovery, safe writes and conflicts | [ProjectSchema](../tests/VanstersMapStudio.Tests/ProjectSchemaTests.cs), [AtomicSave](../tests/VanstersMapStudio.Tests/AtomicSaveTests.cs), [OpenProject](../tests/VanstersMapStudio.Tests/OpenProjectTests.cs) |
| REQ-020, REQ-121 | Settings persistence and file, memory and raster limits | [Settings](../tests/VanstersMapStudio.Tests/SettingsTests.cs), [ResourceLimit](../tests/VanstersMapStudio.Tests/ResourceLimitTests.cs), [OfflineMap](../tests/VanstersMapStudio.Tests/OfflineMapTests.cs) |
| REQ-021, REQ-024, REQ-025, REQ-029 | Tracks, invalid data, original samples and timestamps | [GpxImport](../tests/VanstersMapStudio.Tests/GpxImportTests.cs) |
| REQ-022, REQ-036 | Reference GPX and georeferenced local PNG | [ReferenceRoute](../tests/VanstersMapStudio.Tests/ReferenceRouteTests.cs), [OfflineMap](../tests/VanstersMapStudio.Tests/OfflineMapTests.cs) |
| REQ-026, REQ-027, REQ-028 | Gap boundaries, reference distances and positions | [SegmentGap](../tests/VanstersMapStudio.Tests/SegmentGapTests.cs), [RouteDistance](../tests/VanstersMapStudio.Tests/RouteDistanceTests.cs), [RouteInterpolation](../tests/VanstersMapStudio.Tests/RouteInterpolationTests.cs) |
| REQ-034, REQ-047 | Bounds, camera and viewport navigation | [RouteBounds](../tests/VanstersMapStudio.Tests/RouteBoundsTests.cs), [Viewport](../tests/VanstersMapStudio.Tests/ViewportTests.cs) |
| REQ-037 | Route-only rendering and export preparation | [RouteOnlyMap](../tests/VanstersMapStudio.Tests/RouteOnlyMapTests.cs), [ResolveAcceptance](../tests/VanstersMapStudio.Tests/ResolveAcceptanceTests.cs) |
| REQ-038, REQ-039 | Provenance, changed terms, hidden layers and approval | [MapSourceRegistry](../tests/VanstersMapStudio.Tests/MapSourceRegistryTests.cs), [CommercialUse](../tests/VanstersMapStudio.Tests/CommercialUseTests.cs), [ExportCoordinator](../tests/VanstersMapStudio.Tests/ExportCoordinatorTests.cs) |
| REQ-040, REQ-041 | Visible credits, safe placement and sidecars | [Attribution](../tests/VanstersMapStudio.Tests/AttributionTests.cs), [AttributionManifest](../tests/VanstersMapStudio.Tests/AttributionManifestTests.cs), [MinimapAttribution](../tests/VanstersMapStudio.Tests/MinimapAttributionTests.cs) |
| REQ-048, REQ-060 | Composition order, visibility, opacity and persistence | [LayerOrder](../tests/VanstersMapStudio.Tests/LayerOrderTests.cs), [LayerControl](../tests/VanstersMapStudio.Tests/LayerControlTests.cs), [Imported layers](../tests/VanstersMapStudio.Tests/ProjectRoundTripTests.cs) |
| REQ-049, REQ-050 | Default theme and overrides | [Theme](../tests/VanstersMapStudio.Tests/ThemeTests.cs) |
| REQ-051, REQ-052, REQ-053 | Route, progress and activity symbols | [RouteStroke](../tests/VanstersMapStudio.Tests/RouteStrokeTests.cs), [ProgressStroke](../tests/VanstersMapStudio.Tests/ProgressStrokeTests.cs), [ActivityMarker](../tests/VanstersMapStudio.Tests/ActivityMarkerTests.cs) |
| REQ-056, REQ-059, REQ-124 | Text layout, margins and font fallback | [MapLabel](../tests/VanstersMapStudio.Tests/MapLabelTests.cs), [SafeArea](../tests/VanstersMapStudio.Tests/SafeAreaTests.cs), [FontResolution](../tests/VanstersMapStudio.Tests/FontResolutionTests.cs) |
| REQ-061, REQ-062, REQ-063 | Repeated visits and landmark editing | [Landmark](../tests/VanstersMapStudio.Tests/LandmarkTests.cs), [LandmarkEditing](../tests/VanstersMapStudio.Tests/LandmarkEditingTests.cs) |
| REQ-064, REQ-065 | Reveal timing and animation | [LandmarkEditing](../tests/VanstersMapStudio.Tests/LandmarkEditingTests.cs), [TravelEasing](../tests/VanstersMapStudio.Tests/TravelEasingTests.cs) |
| REQ-067, REQ-068, REQ-069, REQ-145 | Duration, phases, progress and marker speed | [MarkerSpeed](../tests/VanstersMapStudio.Tests/MarkerSpeedTests.cs), [IntroTiming](../tests/VanstersMapStudio.Tests/IntroTimingTests.cs), [IntroPhase](../tests/VanstersMapStudio.Tests/IntroPhaseTests.cs), [TravelEasing](../tests/VanstersMapStudio.Tests/TravelEasingTests.cs) |
| REQ-073, REQ-074, REQ-086 | Seeking, playback and repeatable frames | [Viewport](../tests/VanstersMapStudio.Tests/ViewportTests.cs), [Playback](../tests/VanstersMapStudio.Tests/PlaybackTests.cs), [IntroSnapshot](../tests/VanstersMapStudio.Tests/IntroSnapshotTests.cs) |
| REQ-076 | Undo and redo | [EditHistory](../tests/VanstersMapStudio.Tests/EditHistoryTests.cs) |
| REQ-077, REQ-078, REQ-079, REQ-081 | Saved visits, progress, cameras and panel geometry | [Minimap](../tests/VanstersMapStudio.Tests/MinimapTests.cs), [MinimapLayout](../tests/VanstersMapStudio.Tests/MinimapLayoutTests.cs) |
| REQ-082, REQ-084 | Overlay coordinates and visible notices | [OverlayPlacement](../tests/VanstersMapStudio.Tests/OverlayPlacementTests.cs), [MinimapAttribution](../tests/VanstersMapStudio.Tests/MinimapAttributionTests.cs) |
| REQ-085, REQ-128 | Applied rate, frame rounding, dimensions and sizing | [ExportPreset](../tests/VanstersMapStudio.Tests/ExportPresetTests.cs), [OutputPreflight](../tests/VanstersMapStudio.Tests/OutputPreflightTests.cs) |
| REQ-089, REQ-094 | Real MP4 quality and bitrate modes and decoded SDR charts | [VideoExport](../tests/VanstersMapStudio.Tests/VideoExportTests.cs), [EncoderColor](../tests/VanstersMapStudio.Tests/EncoderColorTests.cs) |
| REQ-091, REQ-092, REQ-093 | Frame order, transparent stills and decoded alpha | [PngSequence](../tests/VanstersMapStudio.Tests/PngSequenceTests.cs), [StillExport](../tests/VanstersMapStudio.Tests/StillExportTests.cs), [PngAlpha](../tests/VanstersMapStudio.Tests/PngAlphaTests.cs) |
| REQ-095, REQ-096, REQ-097 | Bounded streaming, progress and cancellation | [FrameStream](../tests/VanstersMapStudio.Tests/FrameStreamTests.cs), [ExportProgress](../tests/VanstersMapStudio.Tests/ExportProgressTests.cs), [ExportCancellation](../tests/VanstersMapStudio.Tests/ExportCancellationTests.cs) |
| REQ-098, REQ-099 | Rollback and rejection of corrupt output | [AtomicOutput](../tests/VanstersMapStudio.Tests/AtomicOutputTests.cs), [OutputValidation](../tests/VanstersMapStudio.Tests/OutputValidationTests.cs) |
| REQ-101, REQ-126 | Frozen scene, source selection and manifest | [ExportSnapshot](../tests/VanstersMapStudio.Tests/ExportSnapshotTests.cs) |
| REQ-104, REQ-105 | Workspace and compiled keyboard bindings | [Workspace](../tests/VanstersMapStudio.Tests/WorkspaceTests.cs), [KeyboardAccessibility](../tests/VanstersMapStudio.Tests/KeyboardAccessibilityTests.cs) |
| REQ-108 | Managed network events and metadata exclusions | [Privacy](../tests/VanstersMapStudio.Tests/PrivacyTests.cs) |
| REQ-110, REQ-111 | Boundary cases and reviewed reference frames | [RouteInterpolation](../tests/VanstersMapStudio.Tests/RouteInterpolationTests.cs), [GoldenFrame](../tests/VanstersMapStudio.Tests/GoldenFrameTests.cs) |
| REQ-112 | Real two-tool publication and native PNG workflows | [Encoder](../tests/VanstersMapStudio.Tests/EncoderTests.cs), [StillExport](../tests/VanstersMapStudio.Tests/StillExportTests.cs), [PngSequence](../tests/VanstersMapStudio.Tests/PngSequenceTests.cs) |
| REQ-113, REQ-114 | Guide sample, saved project, overlay and UHD reference frames | [ResolveAcceptance](../tests/VanstersMapStudio.Tests/ResolveAcceptanceTests.cs) |
| REQ-119, REQ-123 | Changed files and replacement associations | [AssetVerification](../tests/VanstersMapStudio.Tests/AssetVerificationTests.cs), [RecordingReplacement](../tests/VanstersMapStudio.Tests/RecordingReplacementTests.cs) |
| REQ-129 | Rights, cancellation, write failures and preservation across formats | [ExportCoordinator](../tests/VanstersMapStudio.Tests/ExportCoordinatorTests.cs), [AtomicOutput](../tests/VanstersMapStudio.Tests/AtomicOutputTests.cs) |
