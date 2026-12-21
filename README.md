# Vansters Map Studio

Vansters Map Studio is a Windows desktop app for turning recorded GPS tracks into animated route introductions and landmark minimaps for DaVinci Resolve.

**[Make your first route video](docs/first-video.md)** with the included synthetic GPX. Follow the steps from setup to a 12-second UHD intro and a transparent landmark overlay, or use PNGs without video tools.

The development build supports creating, saving and reopening adventure projects, importing recorded GPX tracks, styling routes, previewing animated intros and configuring local application settings. Use **File → Export…** to save an MP4 intro, a PNG sequence, a single frame or a minimap. You can build and run the shell without GPS data, map assets, FFmpeg or Resolve.

## Build and run

Use Windows 11 x64 and the **.NET SDK 10.0.402**. [global.json](global.json) pins this exact version and disables SDK roll-forward. The first build may need network access to restore the test packages.

From PowerShell in the repository root, run

```powershell
dotnet --version
dotnet build
dotnet test
dotnet run --project src/VanstersMapStudio
```

The startup test loads the compiled WPF window on an x64 process and checks its title and content. The last command opens the application. Choose **File → Exit** or close the window to exit.

If the SDK cannot be found, run `dotnet --list-sdks` and check for the version pinned in `global.json`. To work in an IDE, open [VanstersMapStudio.slnx](VanstersMapStudio.slnx).

## Windows build verification

The [Windows workflow](.github/workflows/windows.yml) runs on pushes to `main`, pull requests targeting `main` and manual dispatch. It checks out the source on a Windows x64 runner and installs the SDK from [global.json](global.json).

To repeat the checks locally, run these commands in order from the repository root. Stop if a command fails.

```powershell
dotnet restore --locked-mode
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
```

The tests use the Release binaries produced by the build. The [rendering regression tests](docs/accuracy.md#reviewed-intro-frames) compare six reviewed frames and require Segoe UI Regular version 5.72. If restore reports a lock mismatch, compare project references and lock files with the [dependency inventory](DEPENDENCIES.md) before updating them.

## Keyboard navigation

Press **Tab** or **Shift+Tab** to move between controls. A two-tone outline marks keyboard focus. Use **Space** to toggle a checkbox or press a focused button. **Alt+Down** opens a combo box. Press **Esc** to dismiss the list before closing its window.

| Task | Keys |
| --- | --- |
| New, open or save a project | Ctrl+N, Ctrl+O, Ctrl+S |
| Import a recording after saving | Alt+F, then I |
| Move between Project explorer, Open map, Timeline and Properties | F6 forward, Shift+F6 backward. Unavailable controls are skipped. |
| Jump to a section in Properties | In Project explorer, focus its button and press Space. |
| Resize a pane | Tab to its divider and use the arrow keys. |
| Scrub the timeline | Focus the slider and use Left, Right, Home or End. |
| Open the map and return focus to its canvas | Alt+M from the workspace, then F6 in the map window |
| Edit layers or open landmarks | Alt+Y or Alt+K in the map window |
| Apply a marker or create a minimap | Alt+R for the marker. Alt+M in the open Landmarks panel for a minimap. |
| Open export | Ctrl+Shift+E. Choose an output with the arrow keys. |
| Request cancellation while exporting | Esc. Wait for cleanup and the final status. |

For a keyboard-only landmark, open **Landmarks**, press **Alt+O**, type longitude, press **Tab**, type latitude and press **Enter**. Alternatively, press **Alt+D**, enter metres from the start and press **Enter**. Press **Alt+V** and use the arrow keys to choose the correct visit. Press **Alt+N** to name it, then **Tab** and **Space** to add it. Close the map with **Esc** and save with **Ctrl+S**.

For a minimap, enter marker X and Y percentages and use the **Overlay placement** tab for numeric scale and offsets. These preview offsets stay out of exported images. In the rights review, read the terms with the scrolling keys before tabbing to the confirmation and action buttons.

## Create an adventure project

Select **New adventure project** on the welcome screen or choose **File → New adventure project**. Enter a project name, map title and region. Choose Hiking, Canoeing or Road trip. Leave the date blank or enter a calendar date in `YYYY-MM-DD` format.

Select **Create project** to open the workspace with zero route segments and a fresh provisional theme. Canoeing and Road trip use canoe and vehicle markers respectively. **Cancel** leaves the current project unchanged.

### Use the main workspace

Drag the vertical dividers to resize the side panes. Drag the horizontal divider below the map to give the timeline more or less room. Resizing the preview leaves the output dimensions unchanged.

| Pane | What you can do |
| --- | --- |
| Project explorer | Save the project, import a recorded GPX, [reference route](#import-an-official-reference-route) or [offline map](#import-an-offline-map), review managed asset paths or jump to a section in Properties. |
| Map preview | Inspect the current frame. Choose **Open map** for navigation, [landmarks](#create-a-landmark), styling, labels and layers. Closing the editor returns to the selected frame with applied changes. |
| Properties | Review the project summary, edit timing and presets, check fonts and inspect the route. Scroll for processing controls and asset warnings. |
| Timeline | Drag to seek, play or pause, stop or step one frame at a time. For exact frame entry, choose **Open map → Intro preview**. |

The map and timeline become available when a usable route is loaded. Clips shorter than four frames allow a static map only. Applying timing changes pauses the preview and keeps the current frame within the new range. The status bar shows save and import results. Hover over a shortened message to read it in full.

### Set the intro duration

In the project summary, enter **Intro duration (seconds)** and choose **Apply duration and presets**. Enter a positive number with up to three decimal places using your local decimal separator. Press **Ctrl+S** to save the applied settings. Unapplied text does not change the project. New projects and older files without a duration start at 15 seconds. Read-only projects show the saved timing.

At the initial 30 fps, a 15-second intro has 450 frames indexed 0–449. A 10-second intro has 300 frames indexed 0–299.

The [timing model](src/VanstersMapStudio.Core/IntroTiming.cs) multiplies the requested seconds by the frame rate numerator, divides by its denominator and rounds to the nearest whole frame. An exact half rounds up. The count must fit a positive 32-bit integer. Frame indices start at zero and end one below the count. Playback duration equals the frame count divided by the rate. For example, 10.05 seconds at 30 fps gives 302 frames and about 10.066667 seconds of playback. The project keeps the requested seconds so changing rates can use the original duration.

### Edit intro phases

Choose **10 s** or **15 s** in the project summary to set the duration and return to automatic timing. Choose **Apply duration and presets** to see the applied phase starts and their frame indices. Press **Ctrl+S** to keep them. Older projects use automatic timing.

| Phase | 15-second intro | 10-second intro | Camera |
| --- | --- | --- | --- |
| Establish | 0–2 s | 0–1.333 s | Hold a wide view centered on the route |
| Camera approach | 2–4 s | 1.333–2.667 s | Zoom smoothly to the fitted route |
| Route travel | 4–13 s | 2.667–8.667 s | Keep the full route in view |
| Final hold | 13–15 s | 8.667–10 s | Maintain the fitted view |

Automatic timing scales the 15-second boundaries in proportion to the requested duration and rounds to milliseconds. To set fixed times, expand **Intro phases** and select **Set custom start times in seconds**. Enter the three starts in increasing order between zero and the end of the intro. Each start also ends the previous phase. Typing a new duration keeps custom starts fixed and changes the final hold. Clear the checkbox to restore automatic timing.

The [phase schedule](src/VanstersMapStudio.Core/IntroSchedule.cs) rounds each start to the nearest frame, with exact halves rounding up. A boundary frame belongs to the new phase. Automatic timing reserves at least one frame for each phase. Custom edits that leave an empty phase fail without changing the applied settings. Clips shorter than four frames retain their output settings but cannot preview four phases.

The wide view shows twice the fitted span. The camera eases in and out during the approach.

### Scrub the intro timeline

Choose **Open map → Intro preview**. The slider marks the current frame. The phase name is followed by the current and last frame numbers. Seeking pauses playback.

- Drag or click the slider. With the slider focused, use the arrow keys to move one frame or **Home** and **End** to jump to the endpoints.
- Choose **First** or **Last** to jump directly to either endpoint.
- Enter a whole number in **Frame** and press **Enter** or choose **Go**. An invalid entry shows the allowed range and leaves the preview unchanged.

The time shows when the frame starts, rounded to milliseconds using the project frame rate. At 30 fps, a 15-second intro runs from frame 0 at 0.000 s to frame 449 at 14.967 s. The last frame ends at 15.000 s. Seeking works in read-only projects and leaves the project unchanged.

You can jump directly to any frame or step backward. Each frame uses its index to set the camera, marker, progress stroke and label positions. With the same project settings, assets and viewport size, returning to a frame reproduces the same view. See [how repeatability is checked](docs/accuracy.md#intro-frame-repeatability).

### Change marker speed

In **Open map**, set **Marker speed · Route time (s)** near the timeline. Press **Alt+U** to focus the field. Enter the seconds the marker should take to cover the route, then press **Enter** or choose **Apply speed**. The preview pauses at the start of travel. Press **Play** to check the result. Close the map and press **Ctrl+S** to save.

More seconds slow the marker. With the default camera timing, 9 seconds of travel gives a 15-second intro. Use 18 seconds for half the average speed and a 24-second intro, or 6 seconds for a 12-second intro. The summary shows travel and total times rounded to the project frame rate.

Changing travel time sets custom phase starts. It preserves the opening phases, final hold length, frame rate and easing. Scrubbing, landmark reveals and export follow the updated timeline. Each phase needs at least one frame. Apply any pending duration and preset edits in Properties before changing speed. To return to automatic timing, clear **Set custom start times in seconds** in **Intro phases** and apply the settings.

### Play the intro

In **Intro preview**, the playback buttons take the place of the manual progress slider. The percentage still shows distance travelled.

| Control | Effect |
| --- | --- |
| Play | Start from the current frame. From the last frame, replay from frame 0. |
| Pause | Hold the current frame. Choose **Play** to resume. |
| Stop | Pause and return to frame 0. |
| −1 or +1 | Pause and move one frame backward or forward, stopping at either end. |

Playback ends on the last frame. It follows the project frame rate, including fractional rates. If drawing takes longer than a frame, the preview can skip ahead to catch up. The encoder requests every frame in order.

### Choose travel easing

In the project summary, expand **Intro phases** and choose **Travel easing**. This works with automatic or custom phase times. Choose **Apply duration and presets**, then press **Ctrl+S** to save.

| Travel easing | Marker movement |
| --- | --- |
| Linear | Covers equal recorded distances per frame. This is the default for new and older projects. |
| Ease in | Starts slowly and speeds up |
| Ease out | Starts quickly and slows down |
| Ease in and out | Starts slowly, speeds up in the middle and slows down at the end |

In **Intro preview**, the marker and red stroke stay at the start through the first travel frame and reach 100% on the first final hold frame. Gaps add no distance. At a segment boundary the marker stays at the end of the preceding segment until progress advances.

For example, with automatic timing at 15 seconds and 30 fps, frame 228 is 40% of the way through travel. **Ease in and out** places the marker at 35.2% of the recorded distance. The final hold starts at frame 390.

The frame slider controls progress while previewing. Clear **Intro preview**, pan, zoom or choose **Fit route** to restore your manual **Progress** setting.

### Configure export presets

Use the project summary to choose the following settings. You can edit them without FFmpeg or a recording. New projects and older files without presets start with HD, 30 fps, quality factor 23 and a 960×720 minimap. These are provisional starting values.

| Setting | Choices |
| --- | --- |
| Intro preset | HD at 1920×1080 or UHD at 3840×2160 |
| Frames per second | Choose 24, 25, 30, 50, 60 or a listed fraction. You can also type a positive whole number or a fraction such as `30000/1001`. Match the Resolve timeline rate. |
| Quality | Enter a whole constant rate factor (CRF) from 0 to 51. Lower numbers favor quality. File size depends on the scene. |
| Bitrate | Enter a positive whole target in decimal Mb/s. Try 8 or 16 for HD and 20, 40 or 60 for UHD. Low rates can blur labels and fine strokes. |
| Minimap width and height | Set the starting dimensions for new minimaps in whole pixels. Odd sizes such as 1052×789 are allowed. Existing minimaps keep their sizes. |

Choose **Apply duration and presets** to validate all fields together. Check the applied dimensions, rate, frame range and playback duration, then press **Ctrl+S**. Only the selected H.264 mode and its value are saved. An invalid edit leaves the previous settings intact. At 30000/1001 fps, 15 requested seconds round to 450 frames lasting 15.015 seconds. The [same timing calculation](#set-the-intro-duration) supplies the project summary and the encoder input.

The intro preset sets the exact pixel dimensions of each offscreen frame. You can choose UHD on a smaller monitor. Resizing the map or changing Windows display scaling affects only the preview. The renderer calculates the camera and label positions at the selected output size.

Applying presets does not write media.

### Export a PNG

1. Open a project with a route. For an intro still, move the timeline to the desired frame. Choose **File → Export…** to pause playback and open the dialog.
2. Choose **Intro frame** and check the zero-based frame number. Select UHD (3840 × 2160) or leave it unchecked for HD (1920 × 1080).
3. For a minimap, choose a saved minimap to keep its camera and layout, or a landmark to use the default panel. Check the segment and distance to distinguish repeated visits. Enter the desired width and height in pixels. These changes apply only to this export. Placement, guides and footage stay out of the image.
4. Leave **Fill transparent areas with opaque white** unchecked to preserve alpha. Select it for a solid white background behind the artwork.
5. Choose **Export PNG…**, pick a local filename and review any source permissions or size warnings. The [shared export coordinator](docs/export-snapshot.md#shared-safeguards-req-129) validates the image before asking about replacement. Wait for the saved path. For `Lake.png`, keep `Lake.png.credits.txt`, `Lake.png.credits.json` and `Lake.png.manifest.json` with the image.

### Export a PNG sequence

1. Set the intro duration, size and frame rate and choose **Apply duration and presets**. For a transparent canvas, clear **Background** under **Open map → Layers**. Visible map artwork can still cover the canvas.
2. Choose **File → Export…** and select **Intro PNG sequence** under **Output**. Check the displayed frame count, rate, dimensions and filenames. This exports the whole intro from frame zero. The playhead and single-image settings have no effect.
3. Enter a dedicated **Sequence folder name** such as `Opening`. Choose **Export PNG…** and select its **parent** folder. For example, selecting `D:\Edits` creates `D:\Edits\Opening` and puts the manifest and both credit files alongside that folder.
4. Wait for validation to finish. **Approving replacement replaces the whole sequence folder**, including extra frames from an older export. Keep unrelated images elsewhere. The app rejects folders with subfolders or files other than numbered PNGs.
5. Import the numbered frames as an image sequence at the displayed frame rate. The manifest records the rate and the first filename. Each PNG contains lossless 8-bit RGBA pixels. Neither FFmpeg nor ffprobe is needed.

### Export an MP4 intro

1. In **Settings**, select trusted local copies of FFmpeg with the libx264 CPU encoder and ffprobe. Choose **Check video tools**, review both results and save. These paths stay on this computer.
2. In **Open map → Layers**, enable **Background** at 100% opacity and use an opaque color. For transparency, [export a PNG sequence](#export-a-png-sequence).
3. In the project summary, choose HD or UHD, the timeline frame rate and either **Quality** or **Bitrate**. Choose **Apply duration and presets**. Lower CRF values favor quality. Low bitrates or high CRF values can blur labels and fine lines.
4. Choose **File → Export… → Intro MP4 video**. Check the applied frame count, playback duration, dimensions, rate and encoding mode. The entire intro is rendered from frame zero. Choose **Export MP4…** and select a local filename.
5. Review visible sources and any size warnings. Wait for the saved path before using the file. The silent H.264 video uses yuv420p and limited-range Rec.709 SDR. The app checks the staged file with ffprobe and decodes sample frames with FFmpeg before offering replacement.
6. Keep the manifest and two credit files with the MP4. Check fine strokes and labels at full size in the editor. Increase the target bitrate or reduce CRF if detail is lost.

If the MP4 button is disabled, follow the message in the dialog. If a tool fails, recheck its path and capabilities in Settings. PNG export remains available without either executable.

### Export safeguards

The coordinator checks size and available space for the destination, verifies visible sources and applies the approved layer selection to rendering and credits. If an optional reference is missing or changed, restore it or explicitly hide it before retrying. Hiding a layer during rights review affects only that export. A required credit must fit inside the safe area without overlapping other text. Video requires an opaque background. PNG output supports transparency.

The [export progress view](docs/export-snapshot.md#export-progress-req-096) tracks frames rendered and total elapsed time. Its estimate covers the remaining frames and can change as rendering speeds up or slows down. **Finishing** means all frames have rendered and the job is still running. Choose **Cancel** to stop the job. While **Canceling…** is shown, the job is closing pending writes, stopping video tools and removing its temporary files. If a file lock prevents cleanup, the job reports a failure. Existing exports stay untouched. Progress appears in the export dialog.

The [output safeguards](docs/export-snapshot.md#atomic-output-req-098) stage media and credits beside the destination. The replacement prompt lists existing items and defaults to **No**. Use a dedicated folder for a numbered PNG sequence. Approving replacement replaces that entire folder. Once replacement starts, the job completes or rolls back the set before returning. If interrupted or unable to restore a previous item, keep the `.vms-*.pending` folder and inspect its `previous` directory before retrying.

Before replacement, [media validation](docs/export-snapshot.md#staged-media-validation-req-099) compares each decoded PNG with the expected frame, including transparency. Sequence names start at `frame000001.png` and use extra leading zeros when the count exceeds six digits. PNG checks use Windows imaging and need no video tools. MP4 checks require both configured tools. They inspect the video format and timing and compare decoded samples with the scheduled rendering. Failed checks stop publication before any overwrite prompt.

### Check output size

1. Choose **Apply duration and presets**, then **Check output size** in the project summary. Select the MP4 intro, PNG sequence, single intro frame or new minimap preset. For a specific minimap, open its editor and choose **Check size**. That check uses the draft PNG dimensions even when the preview is scaled down.
2. Choose a local folder to check free space on the intended volume. The initial folder is the project folder when available. **Refresh** updates physical memory and disk space. Unknown means the estimate could not be obtained. The check writes no files.
3. Compare HD and UHD or edit the minimap dimensions. **Use size in draft** copies just the dimensions back to the editor. Apply the draft to keep them. **Cancel** discards the comparison.

At 3840×2160 and 30 fps, a 15-second intro contains 450 frames. Each packed BGRA row is 15,360 bytes and each frame is about **31.6 MiB**. Timed video and PNG sequences use two reusable buffers and up to three full-size render surfaces for the target, layer opacity and label opacity. The working estimate is **158.2 MiB** regardless of duration. A single UHD still uses one output buffer, for an estimated **126.6 MiB**. Source images, route data, codec and operating system overhead are additional.

| Output | Disk estimate for this example |
| --- | --- |
| MP4 at 40 Mb/s | About **75 MB** of video payload, excluding container overhead. Multiply the target Mb/s by actual playback seconds and divide by eight. |
| Quality-based MP4 | Uncertain. File size depends on the scene and quality factor. |
| PNG sequence | **14,238.3 MiB** before compression for all 450 frames. PNG compression and file overhead vary. |
| Single intro PNG | **31.6 MiB** before compression. |

MB uses 1,000,000 bytes. MiB uses 1,048,576 bytes. The check uses the rounded frame count and playback duration, including for fractional rates.

Warnings appear at 256 MiB of frame working memory, half of available physical memory, 1,800 timed frames, 1 GiB of estimated output or 80% of free disk space. Quality mode also warns below 1 GiB free. These are planning thresholds. The rendering job requires confirmation to proceed with a warning. Invalid dimensions, a frame too large for one buffer or a violation of the configured raster width, height, decoded pixel count or per-image memory limit block generation before frame allocation.

## Save a project

Choose **File → Save** or press **Ctrl+S**. For the first save, select a dedicated project folder and enter an unused filename ending in `.vmsproj`. Subsequent saves use that file. The status bar displays the result. If a save fails, the project stays open and the app asks before discarding it. Saving application settings is separate.

Save before moving a project. Close the app, move the entire folder including `Assets`, then use **Ctrl+O** to open the moved `.vmsproj`. Saved minimap cameras travel with the project. Temporary map navigation resets to the full route. The [portability test](tests/VanstersMapStudio.Tests/ProjectRoundTripTests.cs) checks that a moved project produces the same intro and minimap pixels and credits.

The version 2 JSON document stores a persistent project ID, adventure details, intro duration, export presets, the optional UTM grid, route segments in playback order, optional source indices and route processing settings, theme defaults and overrides, sources, asset records and commercial-use approvals. Asset paths are relative to the document folder. The writer checks managed files against their recorded sizes and SHA-256 hashes. It checks the project size limit and rejects a repeat save if the destination contents differ from the last successful open or save.

## Import a recorded GPX

1. Save a new project or open a writable project with no route.
2. Choose **File → Import recorded GPX** and select your own GPX 1.0 or 1.1 track export, such as a Strava recording. This command registers the source as your own recording. Use it only for personal recordings. Route-only files, waypoints and third-party reference routes are outside this workflow.
3. Check the point and segment counts in the summary. Press **Ctrl+S** to save the route. To change a recording, use [Replace recorded GPX](#replace-a-recorded-gpx).

The importer preserves track order, segment boundaries, longitude, latitude, optional elevation in metres and optional timestamps. It converts times to UTC and treats timestamps without a zone as UTC. GPX file and sample limits come from Settings. The reader rejects DTDs and external entities. **Cancel GPX import** stops an import before the managed copy is committed. If import fails, check the status bar for guidance and the local diagnostic ID.

The original file stays untouched. Import creates a copy in `Assets/Tracks` before you save the project, so discarding the edits can leave an unreferenced copy there. Keep this folder with the project. Version 2 projects with a recording store its asset ID alongside the route coordinates. Opening verifies the managed GPX before reading track details. If it is missing or changed, you can still inspect the saved geometry. Restore the original copy and reopen to recover the details.

### Replace a recorded GPX

1. In a writable project with a loaded recording, choose **File → Replace recorded GPX**. Select your own replacement track. Check the new point count, segments and distance.
2. Review **Affected visits**. Every landmark and standalone minimap starts **Unresolved**. Linked minimaps appear under their landmark and follow its decision.
3. Select an item. Leave **Distance** blank and choose **Find visits** to search within 50 metres of its old position. Alternatively, enter metres from the new start. Check the segment, distance, sample numbers and time, especially at crossings. Select the intended visit and choose **Reassign**. The app never picks a visit automatically.
4. Choose **Mark for removal** to remove the item and any listed linked minimaps. **Reset to unresolved** clears that decision. Review all choices before choosing **Replace recording**. Unresolved proposals cannot be applied or exported.
5. Check the new route in the workspace, then press **Ctrl+S**. The replacement keeps the existing processing settings. Reassigned landmarks keep their styles and linked minimaps keep their individual settings.

**Cancel** closes the review without copying the new GPX or changing any links. **Edit → Undo project edit** restores the previous recording and all its links in one step. Both managed GPX files remain in the project after a confirmed replacement. Undo does not delete files or undo source registration.

### Import an official reference route

1. In a saved, writable project with your recording, choose **Project explorer → Import reference**. Select a GPX 1.0 or 1.1 track or route that you have permission to copy.
2. Enter the provider, dataset version, licence, attribution, permitted use and acquisition date. The public source URL is optional. Confirm permission to copy and choose **Import**. The project keeps one separate reference in `Assets/Tracks`, hidden by default.
3. Choose **Review reference**. Confirm local display permission and choose **Show reference**, or cancel to keep it hidden. An unknown licence or permitted use blocks confirmation. Local preview approval does not grant commercial export rights.
4. Use **Hide reference** or **Show reference** in Project explorer. To hide the recorded stroke independently, use **Open map → Layers → Recorded route**. Press **Ctrl+S** to save.

The cyan line follows the GPX in the recording’s UTM grid and preserves gaps between segments. Each drawable part needs two distinct positions. The recording still controls distance, timing, framing and the marker. It never snaps to the reference.

Changes to the saved source terms invalidate the preview approval. If a visible reference copy is missing or fails its integrity check, restore the original managed copy or hide the reference to continue previewing the recording.

### Route validation

Import stops if a track point has a missing, malformed or nonfinite coordinate, a latitude outside −90° to 90°, or a longitude outside −180° to 180°. The error identifies the track, segment, point and affected coordinate. Numbering starts at 1. A recording with no track points cannot be imported.

For recordings with points, the summary shows the count and first location of empty segments and possible GPS jumps. These warnings preserve every sample and segment. The app checks adjacent points within each segment and flags either of these conditions.

- The estimated separation exceeds 1 km.
- The estimated separation exceeds 100 m and the timestamps imply a speed above 60 m/s (216 km/h). This check requires two timestamps with positive elapsed time.

The checks use the same WGS84 surface distances as the project summary. Sparse sampling can trigger a warning even on a valid route. Compare the indicated points with your recording before using the route. The app repeats these checks when you reopen a project with its verified GPX.

### Recording timestamps

The project summary checks whether GPS times can support time-based progress. A recording needs at least two samples, a timestamp on every sample and strictly increasing UTC times across the entire recording, including track and segment boundaries. A stationary point is valid when time advances. Two timestamps with different offsets can represent the same instant.

Missing, repeated or backward times leave distance measurement and interpolation available. The summary identifies the first affected track, segment and point for each problem, or reports that the recording has no timestamps. The app preserves sample order and never guesses missing times. A malformed timestamp still fails GPX import. Time-based playback controls are planned under REQ-070.

### Change GPX segment order

If playback jumps to the wrong part of a trail, open **Properties → Segment order** in a writable project with a verified multi-segment GPX. The list runs from start to finish. Source numbers count segments across the entire GPX, including empty segments. Each row shows its track and endpoints as latitude and longitude.

1. Select a segment with the arrow keys. Press **Alt+U** to move it up or **Alt+D** to move it down. Compare its end with the next start.
2. Choose **Apply** to update preview and export. **Cancel** discards the draft. **Ctrl+Z** undoes the whole change.
3. Check the route and timestamp warnings, then press **Ctrl+S**. To return to the file order, choose **Restore source order** and **Apply**. Restore and save before opening in an older build that rejects the optional segment order field.

The project keeps the original GPX and all samples within each segment intact. Gaps stay separate. Landmarks and minimaps follow the same recorded visits. Their distance from the start and the frame when a landmark appears can change. The intro duration and phase settings stay the same. Timestamp warnings identify the original track and segment within that track.

### Segment gaps

Each GPX track segment starts a separate path. The [route geometry](src/VanstersMapStudio.Core/RouteGeometry.cs) supplies the renderer with independent strokes and pairs only adjacent samples within the same segment for distance calculations. Empty segments and isolated points contribute no line or travel distance. Collapsing repeated positions affects display only.

The [segment gap tests](tests/VanstersMapStudio.Tests/SegmentGapTests.cs) verify this behavior in offscreen Direct2D frames. The route map uses the same renderer.

### Route bounds

The [camera fit calculation](src/VanstersMapStudio.Core/Rendering/RouteBounds.cs) includes visible route points and any selected landmark anchors. It uses the saved UTM grid when available. Otherwise it selects a local grid for the full selection without changing the project. An empty selection has no bounds.

The camera preserves the frame aspect ratio and reserves 5% of the shorter frame dimension on each side by default. Callers can specify padding in physical pixels. For a single location, the shorter side inside the padding spans 100 metres. Bounds cover point locations. Allow extra padding for stroke widths, symbols and labels. Choose **Fit route** in the map window to restore this framing.

### Import an offline map

Use one static, north-up PNG per saved project. The map must overlap the recorded route bounds and use the same WGS84 UTM zone and hemisphere. Find the project's EPSG code under the timeline after the route loads. The app works locally and never fetches a source URL or downloads tiles.

1. In a writable project with a route, choose **Project explorer → Import map**. Select a PNG that you have permission to copy.
2. Enter the **map’s EPSG code** as digits. If it differs from the project code, reproject the map before importing it. Changing the number alone will misplace the image.
3. Choose **World file** for a matching `.pgw`, `.pngw` or `.wld`. Alternatively, enter the west, north, east and south **outer edges** of the PNG in projected metres. Use **Clear** to return to manual entry.
4. Enter the provider, dataset version, licence, attribution, permitted use and acquisition date. Include a public source URL where applicable. Only mark original artwork when you created the whole map. Confirm permission to copy, then choose **Import**.
5. Inspect known features at multiple zoom levels using **Open map**. Save with **Ctrl+S**. The project keeps the UTM grid, placement, dimensions, source terms and a verified copy under `Assets/Maps`. You can move the project folder without the original PNG or world file. Commercial video review remains separate.

Choose **Hide map** to preview the route alone or **Show map** to restore the terrain layer. Save to retain visibility. If the managed copy is missing or changed, a visible map blocks the preview. Restore the original managed bytes and reopen the project. Hiding allows inspection but saving still requires intact project assets.

The [world file convention](https://gdal.org/en/stable/drivers/raster/wld.html) uses six lines with decimal points. Enter positive horizontal pixel size, zero, zero, negative vertical pixel size and the easting and northing of the top-left pixel **center**. The importer applies the half-pixel offset. World files are limited to 4 KiB. Rotation, shear, flipped axes and geographic degrees are unsupported. For the [960×720 control raster](docs/accuracy.md#synthetic-raster-and-viewport) in EPSG:32610 the world file is

```text
2
0
0
-2
765015.641
3806713.134
```

The **Settings** limits for encoded bytes, width, height, pixel count, decoded bytes and cache apply. The stored preview needs four bytes per pixel, plus temporary memory for decoding and rendering. Reduce the export extent or dimensions if the map exceeds the limits.

#### Prepare the map in QGIS

1. Load the permitted local data in QGIS and verify its actual source CRS. In **Project → Properties → CRS**, choose the EPSG code shown in Vansters Map Studio. QGIS [reprojects the layers for display](https://docs.qgis.org/latest/en/docs/user_manual/working_with_projections/working_with_projections.html) when the project uses that CRS.
2. Set canvas rotation to zero. Frame the route with extra coverage for the wide opening view. Keep the map inside the project zone and hemisphere. Hide the route and any decorations you do not want baked into the PNG.
3. Use **Project → Import/Export → Export Map to Image**. Choose the pixel dimensions, enable georeferencing and save as PNG. Keep the matching world file with the PNG until import. See the [QGIS map export guide](https://docs.qgis.org/latest/en/docs/user_manual/map_views/map_view.html).

### Explore the route map

After importing or reopening a recorded route, choose **Open map** above the map preview. The window displays the route against the project background. It needs a usable recording with travel inside a segment. If the route spans unsupported UTM zones, the window explains the problem. No online tiles or video tools are required.

The [route-only map](src/VanstersMapStudio.Core/Rendering/RouteOnlyMap.cs) works offline without a basemap. Use **Layers** to change the background color or hide the fill for a transparent preview. Place names can appear anywhere in the project grid. A landmark belongs to a specific visit along the recorded route.

| Action | Mouse | Keyboard |
| --- | --- | --- |
| Pan | Drag the map | F6 to focus the map, then arrow keys |
| Zoom | Scroll at the location to keep fixed | + or − at the centre |
| Restore the full route | **Fit route** | Home |
| Previous or next map view | **←** or **→** beside Landmarks | Alt+Left or Alt+Right |
| Return to the workspace | Close the window | Esc |

The status line shows the UTM grid's EPSG code and metres per rendered pixel. The preview follows display scaling and caps its longer side at 4,096 pixels to bound memory use. A fitted map refits on resize. After manual navigation, resizing keeps the camera centre and scale. Navigation works in read-only projects and does not change the saved project. Reopening the map starts with the full route.

### Create a landmark

1. Choose **Open map → Landmarks** (Alt+K). Click the recorded line, enter WGS84 longitude and latitude in decimal degrees and choose **Find coordinates**, or enter metres from the start and choose **Find distance**. Searching leaves intro preview.
2. Check **Visits in route order**. Each result shows the segment, sample interval, cumulative metres and UTC time when available. A single match is selected automatically. For multiple matches, press Alt+V and use the arrow keys to choose a visit. Press F6 to return to the map without closing Landmarks. The gold star and red progress line show where that visit falls on the trip.
3. Press Alt+N, enter a name, then press Tab and Space to **Add landmark**. Close the map and press **Ctrl+S** to save the project.

Clicks search within 10 rendered pixels. Coordinate searches use a 10 m radius. Zoom in or use distance to narrow crowded results. A gap adds no travel distance. Its two ends can appear at the same distance, each on its own segment. The space between them is never selectable as a route leg.

Reopening the map highlights the most recently added landmark. Choose another under **Saved landmarks** or move **Progress** to return to the activity marker. Landmark symbols and text follow the Markers and Labels layer settings. Read-only projects support inspection.

### Edit a landmark

1. Choose **Open map → Landmarks** (Alt+K), select a saved landmark and choose **Edit landmark** (Alt+E).
2. Change the label and optional description. The description appears on the map below the label, so use only text you want viewers to see.
3. Choose a star, diamond, triangle or square. Keep **Use theme color** selected to follow the project theme, or clear it and enter a custom icon color in `#RRGGBB` format.
4. Enter whole-pixel offsets relative to the automatic text position. Positive X moves the text right and positive Y moves it down. Both lines move together. The icon stays at the original recorded visit.
5. Choose **Apply** to update the preview or **Cancel** to discard the draft. Close the map and press **Ctrl+S** to save.

Older landmarks default to a theme-colored star with no offset or description. Watch for clipping and title-safe warnings.

### Delete a landmark

In **Open map → Landmarks**, choose a saved landmark and select **Delete…**. Check the name, segment and distance, especially on a return visit. The confirmation lists every linked minimap with its dimensions. **Cancel** is the default and leaves the project unchanged.

Choose **Delete landmark** if there are no links, or **Delete all listed items** to remove the landmark and its linked minimaps together. Minimap links use the landmark’s ID. Other landmarks and standalone route visits at the same position stay intact. Existing files and exports are untouched.

To restore the landmark and all its linked minimaps in one step, close the map and choose **Edit → Undo project edit** before reopening the project. Press **Ctrl+S** to save your changes.

### Preview landmark reveals

Play or scrub the workspace timeline, or turn on **Intro preview** in **Open map**. Each saved landmark’s symbol, name and description appear together on the first frame that reaches its recorded distance. By default they stay visible through the final hold. Seek back before that visit to hide them again. A landmark at the start appears from frame zero.

On a loop, a landmark saved for the return visit stays hidden on the first pass. Landmarks at opposite ends of a recording gap share a reveal frame and keep their separate positions. The activity marker can briefly cover a symbol as it passes.

Intro preview includes all saved landmarks, regardless of selection. Search results appear only in manual inspection. Switch off **Intro preview** to return to your manual progress or highlighted visit.

### Animate a landmark

In **Open map → Landmarks**, select a saved landmark and choose **Edit landmark**. Under **Intro animation**, enter whole milliseconds and choose **Apply**. Play or scrub **Intro preview** to check the result. Manual inspection always shows the full symbol and text.

| Setting | Effect | At zero |
| --- | --- | --- |
| Fade | The symbol, label, description and halo fade in together. | Full opacity immediately |
| Scale | The symbol grows from its centre while the text stays in place. | Full size immediately |
| Hold | After both effects finish, keep the landmark at full visibility for this long, then fade it out using **Fade**. With zero fade it disappears immediately after the hold. | Keep the landmark through the end |

For example, set **Fade** to 200, **Scale** to 400 and **Hold** to 1000. At 30 fps the symbol fades in over six frames while growing over twelve frames. It then holds for 30 frames and fades out over six. Each positive duration rounds to the nearest frame, with half frames rounded up and a minimum of one frame. The reveal frame counts as the first step. The route keeps moving and the intro ends on schedule, even if an effect is still running.

New and older landmarks start with all three values at zero. Each landmark has its own settings. Save the project to keep them.

### Create a minimap

1. Choose **Open map → Landmarks**. Select a saved landmark, or enter metres from the start and choose **Find distance**. You can also click the route or search by coordinates. If several visits match, choose one in **Visits in route order**.
2. Choose **New minimap**. Check the segment and distance, then enter a name and dimensions. Each minimap starts with the project’s minimap preset.
3. Choose **Preview** after changing the name or size. **Apply** adds the minimap to **Project minimaps**. **Close** discards the draft.
4. Close the map and press **Ctrl+S**. To make changes later, select an entry under **Project minimaps** and choose **Open minimap**. Read-only projects allow preview.

Each minimap keeps its own name, size, camera and panel layout. Several can use the same visit. A linked landmark supplies its current symbol, label, description and offset. A route visit uses the minimap name as its label and creates no landmark. Both use the shared route, map layers and project theme.

The static preview shows the chosen visit at full visibility. Previews larger than 1440 pixels on the longest side are reduced for display. The saved dimensions stay unchanged. Use [Export a PNG](#export-a-png) for the full-size image.

### Set the minimap camera

New minimaps and older projects start with the whole route in view. In **New minimap** or **Open minimap**, select **Local zoom around the visit** to centre the camera on the saved visit. The starting zoom is 4×. Enter a factor from 1 to 4096 relative to the whole-route view.

Use **Marker X** and **Marker Y** to move the view without changing the recorded visit. Enter percentages from 0 to 100, measured from the left and top. For example, X 25 and Y 50 put the marker a quarter of the way across and halfway down. Both default to 50. The camera moves edge positions inward to keep the symbol in frame. If the symbol cannot fit, increase the minimap dimensions.

Choose **Preview** to check framing and label warnings, then **Apply**. Clear **Local zoom around the visit** to restore the overview. Camera edits leave the intro, other minimaps and route progress unchanged.

### Set the minimap layout

The starting preset is 960×720 pixels. Change **Width** and **Height** for an individual minimap. The preview checkerboard shows transparent areas.

- **Opacity** starts at 100%. Set it to 0 to hide the background and terrain together. The route, marker, text and credits keep their own opacity.
- **Radius** starts at 24 pixels. The corners outside the rounded panel are transparent. Enter 0 for square corners or any whole number up to half the shorter side.
- **Padding** starts at 16 pixels. It reserves space at the edges for the camera, marker and automatic labels. Rounded corners and title-safe margins can move content farther inward.
- **Label density** starts at **Full** for the name and description. Choose **Name** for just the name or **None** to hide the visit text. The marker and credits keep their existing settings.

Choose **Preview** after edits. Automatic labels can wrap or move to the left of the marker to fit. If the label is too large, reduce the density or padding, or enlarge the minimap. A linked landmark’s manual offsets take precedence. Check the preview for warnings before choosing **Apply**.

Minimaps saved before layout controls were added open with square corners, no extra padding, full opacity and full labels.

### Preview minimap placement

In the minimap editor, choose **Preview** after changing the minimap, then open **Overlay placement**. The gray frame uses the project’s intro resolution. The gold line marks the action-safe area and the dashed cyan line marks the title-safe area.

- Leave **Scale** blank to start at about 10% of the frame area. Enter 100 for native size or 50 for half the width and height. The preview keeps the aspect ratio and reduces oversized overlays to fit the action-safe area.
- **From left** and **From bottom** each use 0–100% of the space left for movement inside the gold line. Both start at 0 for bottom left. Enter 50 in both fields to centre the overlay.
- Compare the PNG dimensions with the displayed size and percentage of the full frame. At native size on 3840×2160, a 960×720 minimap covers 8.3% and a 1052×789 minimap covers 10.0%.

Placement updates immediately and resets when you close the editor. **Apply** saves the minimap settings only. Placement, the gray background and guides stay out of the PNG.

### Check minimap progress

With the default theme, the full route is gray and the travelled portion is red. Progress ends at the saved visit’s exact distance, even between samples. On a return trip, choosing the later visit includes the intervening travel. The minimap keeps the selected symbol and label visible regardless of the intro playhead or landmark animation.

Recording gaps add no distance. If you choose the start of the next segment, its symbol appears there while the red line ends on the previous segment. The gap stays empty. Use **Layers** to change the shared route colors or visibility.

### Check safe areas

Choose **Open map** and switch on **Guides** (Alt+G). The dashed cyan rectangle marks the title-safe area. The solid gold rectangle marks the action-safe area for checking the route and marker. The lines stay fixed as you navigate. They appear only in the current preview and never in the rendered image. Read-only projects also allow this switch.

In **Labels and margins**, enter the percentage to reserve at each edge. The starting values are **10% for title** and **5% for action**, including for older projects without saved margins. On a 1920×1080 frame, a 10% margin reserves 192 px on each side and 108 px at the top and bottom. Use values from 0 to less than 50, with action no higher than title. Choose **Apply**, close the map and press **Ctrl+S** to save the margins.

The title and region follow the upper-left title margin. Place names stay at their geographic locations. The action margin is a visual reference and leaves the camera and route unchanged. Even with guides hidden, the map warns when text or its halo crosses the title-safe boundary or may be clipped by the frame. Adjust the text, font size, view or margins as needed.

### Edit map labels

In a writable project, choose **Open map → Labels and margins**. The map starts with the project title and region in the upper left. Edit either heading or clear its **Show** checkbox. These changes affect the map only. The adventure details in the summary stay unchanged.

1. Enter an installed font family and a size from 12 to 256 px for the title. The region and place names share a second font setting. Text stays the same size in rendered pixels as you zoom.
2. Set **Halo** to 1–4 px for a contrasting outline or 0 to disable it. The default is 2 px.
3. Choose **New place** and enter a name, longitude and latitude in WGS84 decimal degrees. Use the computer’s decimal separator and negative longitudes west of Greenwich. Each name is centred on its location and moves with the map. Use coordinates within the route’s UTM zone and hemisphere. Select a row and choose **Remove selected** to delete it.
4. Choose **Apply** to preview the changes, then close the map and press **Ctrl+S** to save. **Cancel** discards the draft. Read-only projects display saved labels with editing disabled.

Check the messages below the map for [font substitutions](#check-map-fonts), unsupported characters and labels that may cross the frame edge. Shorten the text, reduce the size or adjust the view. **Fit route** frames the recording, so a place outside that area may require zooming out. The editor accepts up to 64 places, with 256 UTF-16 units per name and 4,096 per heading. Place names and coordinates are stored in the project. Review them before sharing it.

### Style the recorded route

Select **Open map** in a writable project. The full route starts in gray with an 8 px stroke, flat ends and miter joins in the default theme. The width stays constant in rendered pixels as you zoom.

- **Width (px)** sets the full route width. **Progress width (px)** sets the travelled stroke width. Both accept positive numbers, including fractional pixels.
- **Cap** controls both ends of each segment. Flat stops at the endpoint, Square extends past it and Round adds a semicircle.
- **Join** controls corners. Miter makes a pointed corner, Bevel cuts it off and Round curves it.

Choose **Apply stroke** to update the map without changing your view. Close the map and press **Ctrl+S** to save the project. Closing without applying ignores pending control edits. Read-only maps show the saved values with editing disabled. Older project files without cap or join settings use Flat and Miter. The drawing backend uses [Direct2D stroke styles](https://learn.microsoft.com/en-us/windows/win32/api/d2d1/ns-d2d1-d2d1_stroke_style_properties).

### Preview route progress

In **Open map**, with **Intro preview** off, drag **Progress** to preview the distance travelled. At 0% the route is gray. At 50% the first half of the recorded distance is red, even if that point falls between GPS samples. At 100% the red stroke follows the entire route. Gaps between segments stay empty and contribute no distance.

With the slider focused, use the arrow keys to adjust progress or press **Home** for 0% and **End** for 100%. The moving tip stops at the selected position even with round or square caps. The progress stroke has its own theme width, so a wider gray route can remain visible along its edges.

You can preview progress in read-only projects. Moving the slider leaves the project unchanged. Reopening the map resets progress to 0%.

### Configure the activity marker

In **Open map**, choose **Hiking**, **Canoe** or **Vehicle** under **Icon**, enter a positive diameter in **Size (px)** and choose **Apply marker**. The default theme uses a gold 48 px badge. Its diameter stays constant as you zoom. Changing the icon leaves the project's activity type unchanged.

Move **Progress** to see the marker travel from the start to the finish. Its centre follows the red stroke tip and jumps across recording gaps. The icon stays upright by default, including in older projects.

To rotate the icon along the route, select **Follow direction** and choose **Apply marker**. The icon turns gradually over up to 10 metres on either side of a corner, limited to half of each adjoining leg. Repeated GPS positions do not change its heading. After a gap, the icon uses the direction of the new segment.

Close the map and press **Ctrl+S** to save applied changes. Read-only maps show the saved marker and allow progress preview.

### Import a custom activity icon

Save the project first. In **Open map**, choose **Import icon…** and select a static PNG or simple SVG. Enter the creator, licence or ownership, credit and permitted use. Select **I created this artwork** only for your own work. Third-party icons still require a separate commercial-use review.

Import immediately previews the new icon. **Size (px)** controls its longest side. The image keeps its aspect ratio and transparency. For **Follow direction**, start with artwork facing right. Choose **Apply marker** to apply size or direction edits. **Use built-in** switches back to the selected built-in icon. Close the map and press **Ctrl+S** to save.

- Files must be nonempty, at most 4 MiB and no larger than 1,024 × 1,024 pixels. Lower raster limits in Settings still apply. Fully transparent icons are rejected.
- SVGs need the SVG namespace and positive integer width and height. An optional viewBox must match `0 0 width height`. Use up to 256 rectangles, circles or polygons with solid `#RGB` or `#RRGGBB` fills. The reader allows 65,536 XML characters and 1,024 polygon points in total. It rejects scripts, external content, paths, groups, transforms and styles. For more complex artwork, export a transparent PNG first.

The project retains original files and source records when switching icons. Keep **Assets** with the project. If an icon fails verification, the preview warns you and displays the built-in marker. Restore changed or missing managed files before saving.

### Edit map layers

In **Open map**, choose **Layers** (Alt+Y). Use the checkbox to show or hide a layer and the slider to set its opacity from 0% to 100%. Hiding a layer keeps its opacity setting. The checkerboard shows transparent areas in the preview. Setting opacity to zero leaves the layer selected for source review.

| Layer | Color and style |
| --- | --- |
| Labels | Set the text color. Use **Labels and margins** for text, fonts and halo. |
| Markers | Set the built-in badge color. Custom artwork keeps its original colors. Opacity affects either kind of marker. |
| Recorded route | Set separate colors for the full route and progress. The two strokes fade together. The marker can remain visible when the route is hidden. |
| Reference route | After **Project explorer → Review reference**, adjust the reference line independently of the recorded route. Its blue color and width are fixed. |
| Terrain | After importing an offline map, fade the whole PNG. Water and roads drawn into the image fade with it. |
| Background | Set the fill color or clear the checkbox for transparency. |

Showing terrain or a reference route checks the managed copy again. If the check fails, the layer stays hidden. Restore the original managed file or check the resource limits, then select the checkbox again. Required source credits remain visible at 0% opacity. Clear the checkbox to exclude that layer from the composition.

Enter a six-digit color such as `#F7D36B`. Valid changes appear immediately and preserve the original color’s alpha. Incomplete or invalid entries leave the last valid color in place. Close the map and press **Ctrl+S** to save the project. Read-only projects let you inspect the settings.

### Layer order

The viewport and export renderer use the same [drawing order](src/VanstersMapStudio.Core/Rendering/LayerOrder.cs). From back to front, the default is background → terrain → water → roads → reference route → recorded route → markers → labels → attribution.

Each scene can reorder the middle layers in code. Background stays first and attribution stays last at full opacity. Within a layer, items draw in insertion order, with frame-specific items after static ones. This lets progress cover the recorded route while labels remain visible above it. Offline maps use the terrain layer. Separate water and roads await their import workflows. Reference routes default to hidden and draw beneath the recording after review.

### Check source attribution

Enter the exact required credit when importing an offline map, reference GPX or custom icon. Enter `None` only if no credit is required. The application uses this field as supplied. Check any additional licence requirements yourself. Displaying credit does not grant commercial rights.

In **Open map**, check the lower left of the title-safe area. Visible sources share a block of white text with a black outline. Identical credits appear once. Hiding a source removes its credit. Reducing opacity to zero keeps the credit, as does turning off **Labels**. The built-in marker and the automatic provenance note for a personal recording require no on-screen credit.

Credits wrap as the view narrows. If the preview warns that a label overlaps them, enlarge the view or adjust the label. If the text cannot fit inside the safe area, the renderer stops the frame instead of clipping it. Enlarge the view or reduce the title margin. For unsupported characters, choose a label font with the required glyphs.

In the **Minimap** tab, choose **Preview** and check the lower left inside the padding. Visible offline maps and reference routes keep their credits even at zero panel opacity or with **Label density** set to **None**. The minimap uses a visit symbol, so the intro’s custom activity icon and its credit are omitted.

Minimap PNG validation rejects missing or changed notices, credits outside the safe area and visit text overlapping a credit. Check the source record, adjust the landmark offset or reduce label density if needed. The renderer supports transparent PNGs.

### Surface distance

The project summary shows the total WGS84 surface distance in metres for a verified GPX recording. Import and reopen calculate the running total at each original sample. Consecutive duplicate positions add exactly zero. The first sample after a gap keeps the previous total. Elevation, timestamps and display processing do not affect this measurement. A large jump within a segment still counts even when the app flags it for review.

The [accuracy notes](docs/accuracy.md#geographic-controls) describe the method and reference checks. The displayed precision does not indicate the accuracy of the GPS recording.

### Marker position by distance

The [route position calculation](src/VanstersMapStudio.Core/RouteDistances.cs) uses cumulative WGS84 metres to select a pair of adjacent samples. It places the marker at the corresponding fraction along the straight line between their projected map positions. Distances before the start or beyond the end select the first or last position with travel. Use [Play](#play-the-intro) to preview the motion.

At an exact segment boundary, the marker stays at the end of the earlier segment. As soon as the distance increases, it moves onto the next segment with travel. It never crosses the gap along an invented line. Empty segments, isolated samples and consecutive duplicate positions add no movement. If no segment contains two distinct positions, the summary explains why the recording has no travel distance.

### Route processing

The project summary shows the number of display points alongside the recorded sample count. By default, every sample contributes a point. In a writable project with a verified recording, choose **Collapse repeated positions** to display consecutive identical coordinates once within each segment. The button is available only when there are repeats. A later return to the same location still counts as a separate point.

Choose **Reset processing** to show all recorded positions in the current segment order. Both actions leave timestamps, elevations, validation results, theme edits and the GPX files intact. Press **Ctrl+S** to keep your choice. The project stores the display setting separately from the original geometry. Older builds that reject unfamiliar project fields may require you to reset processing and save before opening the file.

## Undo and redo

In the main window, choose **Edit → Undo project edit** (Ctrl+Z) or **Redo project edit** (Ctrl+Y). Close **Open map** first to undo an edit made there. While typing, the text box can handle these shortcuts itself. Use the Edit menu to target the project.

The project keeps up to 100 steps for landmark and minimap creation and editing, landmark deletion, theme and layer settings, activity icon selection, labels and margins, route processing, segment order, recording replacements and intro output settings. Intro settings include camera phases, duration, frame rate, presets and easing. One **Apply** in **Labels and margins** reverses together. One opacity drag also counts as one step.

To limit memory use, older undo steps can expire when previous recordings together exceed the GPS sample limit in Settings. The immediately preceding recording stays available for undo.

Saving keeps the history. Returning to the saved step clears the unsaved marker if there are no other changes. A new edit after undo clears redo. Opening or creating a project starts a new history. Imports, managed files, source registrations and commercial approvals stay in place. Undoing a custom icon selection leaves the imported file available. Project commands are disabled during file operations and in read-only sessions.

**Open map** has a separate history for pan, zoom and Fit. Use the arrows beside **Landmarks** or Alt+Left and Alt+Right. Each drag is one move. A fitted view adjusts to the current window size. Navigation is available in read-only sessions, leaves the project unchanged and resets when the map window closes.

## Unsaved changes

An asterisk in the title bar marks a new project or unsaved edits. Changes to recordings, route processing, map labels, safe margins, the theme, registered sources, managed assets and commercial-use approvals count as project edits.

When you close the window, create a new project or open another file, the app asks whether to save any unsaved changes.

- **Yes** saves before continuing. For a new project, choose an unused filename. If you cancel the file picker, the save fails or newer edits arrive during the save, the current project stays open.
- **No** continues without saving the current edits.
- **Cancel** keeps the current project and its edits open.

## Concurrent editing

When another Vansters Map Studio window on this Windows computer has the same project path open for editing, choose **Yes** to inspect a read-only snapshot or **No** to keep your current project. Save is disabled for the snapshot. Reopen the file after the writer closes or switches projects to edit the latest version. Windows releases the reservation if the writer exits unexpectedly.

If another program changes the file, a conflicting save leaves the disk copy and your in-memory edits intact. Keep the window open while you preserve the external version separately. To retry your edits, restore the exact original file. To use the external version instead, reopen it and confirm discarding your edits. Avoid simultaneous editing through different paths or from different computers. The reservation is local to this computer and cannot coordinate other programs.

## Open a project

Choose **Open project** on the welcome screen, select **File → Open project**, or press **Ctrl+O**. Select a `.vmsproj` file. Choose **Cancel** during loading to keep your current project. If the current project has unsaved work, the app asks before replacing it once the selected file passes validation.

Opening checks the format, project size, route sample count, coordinates, saved grid and managed asset references. If a check fails, the app displays guidance and keeps your existing project and save destination. After a successful writable open, **Ctrl+S** saves to the file you opened, including after moving the project folder.

When you open a project, the app checks managed files against their saved hashes. **Assets need attention** lists missing, changed, unreadable or oversized files by type, provider and project-relative path. You can inspect unaffected content. The app never substitutes a different file.

Restore the original file at the listed path, close any program locking it, check read permissions or review the configured size limit as indicated. Reopen the project to refresh the warnings. The app checks files again before reading them and requires all managed files to pass verification before saving.

### Project format compatibility

Version 1 projects predate project IDs. The [schema reader](src/VanstersMapStudio.Infrastructure/ProjectSchema.cs) assigns an ID in memory when migrating a version 1 document. Opening leaves the original file unchanged. The next explicit save writes version 2 with the assigned ID.

Recovery upgrades a version 1 pending save into a separate version 2 file. A version 2 pending save keeps its ID and exact bytes in the recovered copy. Neither operation changes the pending file. If a file requires a newer version of Vansters Map Studio, use a compatible build to work with it. Changing the version number by hand can lose data.

### Recover an interrupted save

Save writes a uniquely named `.pending` file beside the destination. It flushes the file to disk, validates the JSON and compares the staged bytes with the submitted data. Verified asset files stay open until the final rename. If a save fails, the app keeps the edits in memory and prompts before discarding them.

If the app stops during a manual save, choose **File → Recover interrupted save** and select the matching `<project>.vmsproj.<id>.pending` file in the project folder. The app checks the selected document and its managed assets. If they pass, it creates a separate `Recovered-<id>.vmsproj` in that folder. It leaves the pending file, original project and active session unchanged. A partial document or missing or changed asset prevents recovery. Use **File → Open project** to inspect the recovered copy.

Recovery only covers files left by an explicit save. There is no background autosave in this build.

## Application settings

Open **Settings** in the menu bar or press **Alt+S**. Select **Save** to apply changes, or **Cancel** to discard the draft. These preferences belong to the current Windows user and stay separate from map projects.

- **FFmpeg and ffprobe** accept optional absolute local executable paths. Browse to trusted local executables and select **Check video tools** to run them before saving. The dialog reports both versions and checks whether FFmpeg lists the libx264 CPU encoder. Each tool has a ten-second timeout. If a check fails, review the message for that tool and select a compatible build. Editing either path clears the results. Save checks path syntax and never launches either program. Both fields can stay blank.

### Resource limits

Each field accepts whole numbers starting at 1. One MiB is 1,048,576 bytes. The file size, pixel count and decoded memory limits apply independently. A small compressed image may still exceed the decoded memory budget.

| Limit | Default | Hard maximum |
| --- | ---: | ---: |
| Project file (MiB) | 16 | 256 |
| GPX file (MiB) | 64 | 1,024 |
| GPS samples | 500,000 | 10,000,000 |
| Raster file (MiB) | 512 | 16,384 |
| Raster width (px) | 16,384 | 65,536 |
| Raster height (px) | 16,384 | 65,536 |
| Decoded pixels | 100,000,000 | 1,000,000,000 |
| Decoded image (MiB) | 512 | 65,536 |
| Cache (MiB) | 256 | 65,536 |

Raising any limit prompts for confirmation after a capacity check. The estimated working set includes one decoded image, the cache, four times the maximum project file size and 128 bytes per GPS sample. It must fit within half the memory capacity reported by .NET. This estimate leaves headroom for Windows and other work. It cannot guarantee that an allocation will succeed.

Settings version 1 loads with defaults for the new fields. Saving writes version 2. Project loading and GPX import enforce file and sample limits. Raster imports also check dimensions, decoded pixels, memory and cache capacity.

The first save creates `%LOCALAPPDATA%\VanstersMapStudio\settings.json`. The application stages changes in the same directory and updates live preferences only after the file is successfully replaced. If another instance has saved changes, restart before editing again.

Invalid settings trigger a warning and safe defaults. Saving then preserves the malformed file in a separate `.bak` file. For an unsupported version or unreadable file, saving is disabled. Check the file and permissions, then restart. Settings and backups can contain private executable paths.

## Managed asset paths

The [project asset store](src/VanstersMapStudio.Infrastructure/ProjectAssets.cs) accepts project-relative references such as `Assets/Maps/lake.png`. It can read an existing file or create a new file and its parent folders. It never replaces an existing file. Closing the store and reopening it at a moved project folder preserves the same relative references.

Use ordinary folders and files for managed assets. The store rejects traversal, absolute paths, device names, alternate streams, reparse points (including internal junctions and symbolic links) and files with multiple hard links. Select a project folder that is itself an ordinary directory. Explicitly chosen import files and export destinations are separate from these managed references. See [Import an offline map](#import-an-offline-map) for supported files.

The [managed asset store](src/VanstersMapStudio.Infrastructure/ManagedAssetStore.cs) streams GPX bytes into `Assets/Tracks`, approved map bytes into `Assets/Maps` and validated icons into `Assets/Icons`. Generated names keep private source paths out of the asset records. Each record includes a stable ID, source registry ID, asset kind, relative path, byte count and SHA-256 digest. Copies use the GPX or raster file limit from Settings. Incomplete copies are marked for deletion until the write succeeds.

The importer must supply the expected digest of an approved map. A mismatch cancels the copy. Importing a file grants no commercial video approval. Verified reads check the stored length and digest and return the same open stream positioned at the beginning.

## Map sources

Each adventure project has its own [source registry](src/VanstersMapStudio.Core/MapSourceRegistry.cs). A source records the provider, dataset version, licence, attribution, acquisition date, permitted use and an optional public web address. The registry stores the address without visiting it. User recordings and original artwork are local sources. Third-party data keeps its third-party status even when supplied offline.

Layers can share a source ID. The registry checks visible layer references in composition order and identifies a missing link by layer name. Offline map import links the managed PNG to its source. Source editing is planned separately.

### Commercial video review

The [review component](src/VanstersMapStudio.Core/CommercialUseReviews.cs) checks visible third-party layers against the exact source record and SHA-256 digest supplied for the current content. A change to either requires a matching review. Local recordings and original artwork skip this third-party check.

The review dialog offers explicit confirmation, **Hide for this export** and **Cancel**. Missing sources, invalid hashes and the explicit value `Unknown` in the licence or permitted use field block confirmation. The user interprets the terms. Hiding excludes that layer only from the returned export selection. Cancelling discards pending approvals.

PNG export checks the reviewed selection. Save a writable project to keep approval records. A read-only window keeps new approvals local to the export dialog.

### Export snapshots

The [export snapshot](docs/export-snapshot.md) captures one intro or saved minimap, including its route, styling, labels, output settings and source selection. Edits made during a job take effect in the next job. The renderer uses one DirectWrite font collection throughout the job and reports resolved fonts for each frame.

Managed files are checked against their saved hashes and held open for reading while in use. A changed file stops preparation. Restore the verified copy before retrying. Hiding an optional source during review excludes it from that job’s rendering and credits without changing the project.

### Export manifest

The [export job](docs/export-snapshot.md#export-manifest-req-101) publishes a UTF-8 JSON manifest beside the media and credits. For example, `Lake.mp4.manifest.json` belongs to `Lake.mp4`. A sequence uses the folder name. The replacement prompt includes an existing manifest.

To reproduce an output, keep the matching project, source files and both credit files. Check the project and asset IDs, SHA-256 hashes, app and renderer versions, output dimensions and settings. For video, also check the FFmpeg version and rate control. Frame indices start at zero. Each entry in `FontChanges` applies from that frame until the next change. Review substitutions and font usage rights on the destination machine.

The manifest references the credit files by basename and digest. It excludes raw GPS, private folders, executable paths, label text and local licence descriptions. Review the output name and the separate credit notices before sharing.

### Export credit files

The [attribution manifest](src/VanstersMapStudio.Export/AttributionManifest.cs) prepares two UTF-8 files for the reviewed selection. For example, `Lake.mp4` gets `Lake.mp4.credits.txt` and `Lake.mp4.credits.json`. For a frame sequence, both files sit beside the sequence folder and use its name. The export job publishes both files with the media and manifest.

Both files list each source once, in order of first use. They include provider, dataset version, attribution, licence, permitted use, acquisition date and any public URL. JSON also includes the source ID. Hiding a layer during review removes its source unless another included layer uses it. An empty selection gives an explicit empty source list.

Review these fields before sharing, including any URL query parameters. The writer copies the supplied notices and links without visiting them. It omits project and layer names, local asset paths and recorded coordinates.

## Project themes

`ProjectTheme.CreateDefault()` creates an independent **Vansters (provisional)** theme. These editable starting colors are pending brand review.

| Role | sRGB |
| --- | --- |
| Background | `#202625` |
| Water | `#304B55` |
| Contours | `#48524A` |
| Full route | `#858585` |
| Travelled route | `#E64640` |
| Landmark stars and activity marker | `#F7D36B` |
| Text | `#F5F5F5` |

Stars and the activity marker have separate color overrides. Provisional sizes are 48 px for Segoe UI titles and the hiking marker, 32 px for Segoe UI labels and stars, and 8 px for both route strokes.

The [theme model](src/VanstersMapStudio.Core/MapTheme.cs) stores a named version 1 theme with straight sRGB colors, title and label fonts, route and progress widths, an activity icon, and activity and landmark star sizes. Sizes use physical output pixels. A project stores its base theme and overrides separately. An omitted or null override inherits the base value. A transparent color is an explicit override.

The [project theme](src/VanstersMapStudio.Core/ProjectTheme.cs) provides a shared immutable snapshot for the intro and minimaps. Tests cover JSON round trips and change notifications. Reopening restores both the theme and its overrides. Intro and minimap previews use the current project theme.

### Check map fonts

Open or create a project. The summary checks the title and region on this computer, even before importing a route. Expand **Map fonts and usage rights** to see the search order, the installed faces used, their versions and any embedded licence descriptions. Review the terms for each face before publishing. The app never downloads, copies or bundles fonts.

If the requested family is missing or a character needs a substitute, the summary warns you. A code such as `U+1F600` identifies a character that could not be displayed with the configured fonts. Check the text and install the appropriate licensed font, then restart the app and reopen the project. Substitutions can change text width. Opening a project on another computer leaves the original request intact.

The theme tries the requested family first. The default fallback order is Segoe UI, Arial, Segoe UI Symbol and Segoe UI Emoji, skipping repeats. Earlier projects inherit this list. Saving records it in the theme, so older builds that reject unfamiliar fields may be unable to reopen the file. Use [Labels and margins](#edit-map-labels) to change the requested families and sizes.

The [font checks](docs/font-resolution.md) use the same layout for preview and PNG tests. The renderer returns font metadata with the frame. The PNG manifest records font changes.

## Transparent PNG verification

The Export library converts rendered frames to [straight alpha](docs/accuracy.md#png-alpha-conversion). Tests encode and reopen RGBA PNGs using Windows imaging APIs and check route edges over black and white. [PNG sequence tests](tests/VanstersMapStudio.Tests/PngSequenceTests.cs) compare every decoded frame with its corresponding timeline still.

## Encoder verification

The Export library streams opaque BGRA frames to a local FFmpeg process for CPU H.264 encoding. Tests use a stand-in process for failure and cancellation checks. To include the real MP4 round trip, set the path to a trusted FFmpeg build with libx264 in the test shell.

```powershell
$env:VMS_TEST_FFMPEG = 'C:\Tools\ffmpeg\bin\ffmpeg.exe'
$env:VMS_TEST_FFPROBE = 'C:\Tools\ffmpeg\bin\ffprobe.exe'
dotnet test --configuration Release --no-build
```

The integration tests check frame order and encode 15-second [Rec.709 SDR charts](docs/accuracy.md#rec709-sdr-video) at 1080p and 4K. Use an FFmpeg build with libx264 and the lutrgb, scale, setparams, select and setpts filters. FFmpeg tests skip when its variable is unset. The full publication test, `PublishWithInstalledFfmpegAndFfprobe`, requires both variables. The [MP4 dialog tests](tests/VanstersMapStudio.Tests/VideoExportTests.cs) compare quality and target bitrate using real FFmpeg. When only FFmpeg is configured in the test environment, they use a stand-in metadata report. The application always requires real ffprobe for MP4. Neither variable changes application settings.

### End-to-end export checks

Run `dotnet test --configuration Release --no-build --filter Category=EndToEndExport --logger "console;verbosity=normal"` after a Release build. The three PNG tests run with no video tools. They cover two landmark visits, transparent and partially transparent pixels, preview agreement and every frame of a six-frame transparent sequence.

For release verification, set both tool paths as shown above and require **four passes and zero skips** in this group. The real publication test checks the finished 1920 × 1080 MP4 with ffprobe against six frames at 30 fps (0.200 seconds). FFmpeg decodes frames 0, 3 and 5 for comparison with fresh renders. A skipped video test or a run using a stand-in report leaves release verification outstanding.

## Planned first release

The [release checklist](docs/release-checklist.md) records verification results, outstanding manual checks and known limitations.

1. Import a recorded GPX track and preserve its original samples and segment gaps.
2. Display the route on a plain background or a licensed, georeferenced local map.
3. Add landmarks by selecting a route position, coordinates or distance. On a return trip, choose which visit to the same location should reveal the landmark.
4. Preview a 10–15 second intro. A marker follows the route, the travelled line turns from gray to red, and labelled stars appear along the way.
5. Save the project and its managed assets together, then export the graphics for Resolve.

| Output | Use in Resolve |
| --- | --- |
| H.264 MP4 at 1080p or 4K UHD | Play the full route introduction. |
| Transparent PNG | Place a landmark minimap over footage and set its duration in the editor. |
| Numbered RGBA PNG sequence | Import lossless frames as an image sequence. |

Use the [Resolve acceptance guide](docs/resolve-acceptance.md) to prepare a synthetic 12-second UHD intro and check the transparent landmark overlay against light and dark footage.

Video export uses user-installed FFmpeg for encoding and ffprobe for inspection. Editing and PNG export work without either tool. Transparent video is deferred.

## Architecture and privacy

The C# and WPF shell uses MVVM with no NuGet package references. The window in `Views` binds to `MainWindowViewModel` in `ViewModels`. Shared property notification support lives in the `Mvvm` folder in the shell. Add domain data in `Models` and application services in `Services` as features need them. Only the test project references xUnit and test tooling.

At startup, the application creates one [composition root](src/VanstersMapStudio/CompositionRoot.cs). Each window receives a separate view model. Storage, preview and export capability interfaces are shared within that application instance. The default composition enables project storage, the route viewport, PNG stills and sequences, and MP4 export with configured video tools.

The shell references four libraries. Core targets plain .NET 10 and has no project references. It converts between WGS84 and [a fixed local UTM grid](docs/accuracy.md#local-wgs84-transform) without a map provider. Routes, landmark anchors and rasters share [one project grid and screen transform](docs/accuracy.md#project-grid-and-layer-alignment). Infrastructure, Rendering and Export each reference only Core.

Preview and offscreen output share the [intro frame evaluator](src/VanstersMapStudio.Core/Rendering/IntroSnapshot.cs). The [playback controls](src/VanstersMapStudio/ViewModels/MapViewportViewModel.Playback.cs) use elapsed time to select an integer frame index for preview. The CPU renderer uses Direct2D, Windows Imaging Component (WIC) and DirectWrite. See the [native rendering trial](docs/rendering-trial.md) for sample frames and measurements.

The app works offline with local files. It sends no telemetry or uploads and does not fetch public source URLs. Use private local folders outside cloud sync for projects, backups and exports. Other software can sync files you put in shared folders.

**Before sharing**, keep GPX files, `.vmsproj` files and the `Assets` folder private. They can contain raw coordinates, timestamps and original recordings. Export metadata omits route samples. The map, labels, filenames and credits can still identify a place. Review them together. Source notices and the full public URL, including query parameters, go into credits for included sources. Keep private details and access tokens out of those fields and preserve required attribution.

To check offline operation on a disconnected Windows machine, create a local project, save it, import a synthetic recording and reference GPX, then review and show the reference layer. Save, reopen, preview and export a PNG. Check the image and its manifest and both credit files for private details. Confirm the public credit survives and the recording coordinates and times are absent from metadata.

Keep personal recordings and licensed maps outside the repository or in the ignored `local/` directory at its root. Use synthetic data for shared test fixtures.

## Recover from an import or export error

Keep the project open while correcting the problem. For a failed recorded GPX import, check the workspace status bar. For an offline map, reference GPX, icon or export, read the message in the corresponding window. You can correct the draft or select a different output and retry.

| Message or symptom | What to do |
| --- | --- |
| Invalid new project title or region | Correct the field before replacing your current project. Each map heading accepts up to 4,096 characters. |
| Recorded GPX unavailable or changed | Restore the original managed copy. Check read permissions and close programs locking the file. |
| Offline map, reference GPX or activity icon failed verification | Restore the imported file. To export without that layer, explicitly hide the map or reference, or switch to a built-in marker. |
| FFmpeg stopped or returned an error | Check the tools in Settings, including libx264 support. Check destination permissions and disk space. You can also choose **Intro PNG sequence**. |
| Recovery folder reported | Keep the folder and inspect its `previous` directory before retrying. |

A failed export leaves project editing available. After correcting the problem, wait for the saved path before using the output. Canceling an export or declining replacement does not create a failure entry.

## Local diagnostics

On startup, normal shutdown and import or export failure, the shell writes JSON Lines records to `%LOCALAPPDATA%\VanstersMapStudio\Logs\studio.jsonl`. Open this folder in File Explorer to inspect diagnostics. The newest archive is `studio.1.jsonl`. Rotation keeps the active file and up to four archives, each targeting 1 MiB.

Find the `VMS-IMPORT-` or `VMS-EXPORT-` ID from the error message in the log to match a failure to its entry. If the message says **Local log unavailable**, keep the on-screen guidance. The entry could not be saved.

Each record contains a UTC timestamp, severity, event name, unique diagnostic ID and guidance. The logger accepts only predefined events. It excludes personal paths, raw GPS data and exception text. Logs stay on this device. Writes are best effort when storage is unavailable or the application exits.

## Repository guide

| Path | Purpose |
| --- | --- |
| [src/VanstersMapStudio](src/VanstersMapStudio/) | WPF application and [version number](src/VanstersMapStudio/VanstersMapStudio.csproj) |
| [Core](src/VanstersMapStudio.Core/) | Domain rules, geography and shared contracts |
| [Infrastructure](src/VanstersMapStudio.Infrastructure/) | Storage, imports and local settings |
| [Rendering](src/VanstersMapStudio.Rendering/) | Windows offscreen rendering without WPF |
| [Export](src/VanstersMapStudio.Export/) | Encoding and output validation |
| [tests/VanstersMapStudio.Tests](tests/VanstersMapStudio.Tests/) | Automated tests |
| [BACKLOG.md](BACKLOG.md) | Product requirements, dependency order and acceptance criteria |
| [Accuracy checks](docs/accuracy.md) | Geographic control points, rendering tolerances and verification scope |
| [DEPENDENCIES.md](DEPENDENCIES.md) | Locked package versions, licences and dependency review |
| [AGENTS.md](AGENTS.md) | Engineering and verification instructions |

## License

The project is distributed under the [MIT License](LICENSE). Check the usage rights and attribution requirements for any map data or artwork you supply.
