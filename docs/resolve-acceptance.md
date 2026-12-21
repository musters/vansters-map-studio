# Windows DaVinci Resolve acceptance

REQ-113 requires a visual playback and compositing check in Resolve. A passing fixture test confirms preparation only.

## Prepare local media

Build Release and set the [two local tool paths](../README.md#end-to-end-export-checks) in the test shell. From the repository root run the following.

```powershell
$env:VMS_RESOLVE_FIXTURES = Join-Path (Get-Location) 'artifacts/REQ-113'
try {
    dotnet test -c Release --no-build --filter FullyQualifiedName~ResolveAcceptanceTests --logger "console;verbosity=detailed"
} finally {
    Remove-Item Env:VMS_RESOLVE_FIXTURES
}
```

Use the new folder printed by the test. Keep `North Ridge.vmsproj` with its `Assets` folder. The [fixture](../tests/VanstersMapStudio.Tests/ResolveAcceptanceTests.cs) imports a six-point synthetic hike, adds Lookout, saves, reopens and exports through the normal publication checks. It retains a 960 × 720 straight-alpha landmark PNG and three UHD reference stills. With both tools configured it also publishes `North Ridge.mp4`. If either path is absent, video remains pending. Once both tools are available, regenerate the set or open the saved project and export the intro with its saved preset. Keep the manifests and credits with the results.

## Run the acceptance check

1. Record the version and edition from Resolve's About dialog. Use a fresh local test project with a 3840 × 2160, 30 fps Rec.709 SDR timeline. Record the actual color settings. Import the MP4 and `Lookout.png` as separate media. Use the [SDR guidance](accuracy.md#rec709-sdr-video) for levels and viewing transforms.
2. Play the MP4 at normal speed without retiming. Check that the clip spans 360 frames (12 seconds). Step through frames 0, 180 and 359 relative to the clip start. Compare with the corresponding reference stills in the same viewing space. Expect a gray overview, partial red progress, then a complete red route and a labelled star. Check marker motion, title, black levels, gray neutrality and red saturation. Record any timing drift or unexpected shift.
3. After the intro, place two seconds of light footage followed by two seconds of dark footage. Put Lookout on the track above, starting with the light footage. Set its duration to two seconds, then extend it to four seconds (120 frames). Verify both ends and the transition underneath.
4. Use straight alpha and preserve the PNG's native 960 × 720 dimensions after any timeline scaling. Position its top-left corner at (192, 1332) measured from the UHD frame's top left. This leaves 192 pixels on the left and 108 below. Verify the position in the rendered frame. The panel interior is intentionally dark. Check that footage shows through the rounded corners with no rectangular matte or fringe.
5. At intended viewing size read “Lookout” and inspect the star and route. Inspect edges at 100% pixel zoom against both backgrounds. Record the result and local evidence for each check. Keep failures and untested checks open.

## Acceptance record

| Evidence | Current observation |
| --- | --- |
| Windows installation | Resolve.exe file version 21.2.2.9. Running version and edition pending confirmation. |
| Prepared media | Synthetic project, 960 × 720 Lookout PNG and 3840 × 2160 reference frames 0, 180 and 359 generated. |
| Preliminary review | Rounded corners and readable label over black and white stills outside Resolve. |
| MP4 inspection | FFmpeg and ffprobe 9.1 passed. North Ridge.mp4 contains 360 H.264 frames at 3840 × 2160, 30 fps, 12.000 s, limited-range BT.709 yuv420p. Decoded samples 0, 180 and 359 passed. |
| Resolve project, timeline FPS, color settings, clip size and duration | Pending |
| Playback, reference comparison and color | Pending |
| Actual PNG placement, scale, duration and footage | Pending |
| Light and dark edge checks and label readability | Pending |
| Reviewer, date, local evidence and decision | Pending. REQ-113 remains open. |
