# Make your first route video

Turn the included [North Ridge track](North-Ridge.gpx) into a 12-second hiking intro and a transparent Lookout overlay. The track is synthetic. You can finish the example without a map download or a personal recording.

## 1. Start the app

On Windows 11 x64, extract the project source into a writable local folder. Install the **.NET 10 SDK for Windows x64**, version **10.0.402** as pinned in [global.json](../global.json). Open PowerShell in the folder containing `VanstersMapStudio.slnx`. Run each command after the previous one succeeds.

```powershell
dotnet --version
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run --project src/VanstersMapStudio -c Release --no-build
```

The first command should print `10.0.402`. The first restore may need internet access. Once built, the app works with local files. For later sessions, repeat the last command from the same folder.

**For PNG only**, skip the video tools and go straight to step 2. Editing, playback, landmark PNGs and PNG sequences work with both tool fields blank.

**For MP4**, extract a trusted Windows FFmpeg build containing libx264 and ffprobe. Open **Settings** and browse to the two files inside the extracted `bin` folder. For example, a versioned installation might use these paths.

| Field | Example |
| --- | --- |
| FFmpeg | `C:\Tools\ffmpeg-9.1\bin\ffmpeg.exe` |
| ffprobe | `C:\Tools\ffmpeg-9.1\bin\ffprobe.exe` |

Choose **Check video tools**. Confirm both versions and libx264 support, then select **Save**. If a check fails, correct the indicated path or choose a compatible build. Saving alone does not run the checks. The paths stay on this computer.

## 2. Create a project and load the trail

1. Select **New adventure project**. Enter `Synthetic hike` for the name, choose **Hiking**, enter `North Ridge` for the title and `Test Lake` for the region. Leave the date blank and choose **Create project**.
2. Press **Ctrl+S**. Create a private local folder outside cloud sync and save `North Ridge.vmsproj` there. Saving first gives the app a place to store managed copies.
3. Choose **File → Import recorded GPX**. Select `docs\North-Ridge.gpx` from the source folder. Expect six points in one segment. The example has no timestamps, so a timing notice is normal. Animation uses distance.
4. Press **Ctrl+S**. Keep the project and its `Assets` folder together. Use **Ctrl+O** to reopen the project. Both the document and original recordings can reveal private locations.

For your own trips, use a [recorded GPX track](../README.md#import-a-recorded-gpx). Use [Import an official reference route](../README.md#import-an-official-reference-route) for third-party trail data. Check the [resource limits](../README.md#resource-limits) if an import fails. Start with the defaults. A small compressed map may still take hundreds of MiB to decode. Reduce the image dimensions or crop the coverage before raising a limit.

## 3. Place Lookout and preview the trip

1. Choose **Open map → Landmarks**. Enter longitude `-75` and latitude `46.002` using your local decimal separator. Choose **Find coordinates**.
2. Check the highlighted point and **Visits in route order**. This example has one match. On a loop, select the visit by distance or time so the star appears on the intended pass. Enter `Lookout` as the name and choose **Add landmark**.
3. Close the map. In Properties, enter **12** for intro duration in seconds. Choose **UHD** (3840 × 2160), **30 fps** and **Quality** with CRF **23**. Leave the minimap at 960 × 720. Select **Apply duration and presets** and press **Ctrl+S**.
4. Check for 360 frames, numbered 0 through 359. Start at frame 0 and choose **Play**. The gray trail turns red behind the hiker. Lookout appears as the hiker reaches it. Scrub to frame 359 to check the finish.

## 4. Export the intro

**MP4 for video editing.** Leave the background opaque at 100% under **Open map → Layers**. Choose **File → Export…** and select **Intro MP4 video**. Verify 12 seconds, 30 fps and UHD. Choose **Export MP4…** and save `North Ridge.mp4` in a local output folder. Wait for validation and the saved path. The entire intro exports even if you paused at the end.

**PNG sequence without video tools.** Choose **File → Export… → Intro PNG sequence**. Enter a new folder name such as `Opening`, choose **Export PNG…** and select the parent folder. Expect 360 numbered images. Import them as a sequence at 30 fps. [Check space first](../README.md#check-output-size). Replacing a sequence replaces its whole folder. For a transparent canvas, clear **Background** before exporting. Re-enable it before an MP4 export.

Keep the manifest and both credits files alongside each output. Review visible locations, filenames and public credits before sharing. If export fails, follow [Recover from an import or export error](../README.md#recover-from-an-import-or-export-error).

## 5. Export the Lookout overlay

Choose **File → Export…** and select the **Lookout** landmark. Set the width to **960** and height to **720**. Leave **Fill transparent areas with opaque white** unchecked. Choose **Export PNG…** and save `Lookout.png`.

![Lookout on the red and gray route with a gold star and transparent rounded corners](Lookout.png)

The dark panel is intentional. The rounded corners should show the footage beneath them.

## 6. Put the graphics in DaVinci Resolve

1. Create a 3840 × 2160 timeline at **30 fps**. Import the MP4 or the numbered sequence. Place it on the first video track and confirm it lasts 12 seconds. Use Rec.709 SDR and Video levels for the MP4.
2. Add footage after the intro. Place `Lookout.png` on a track above the footage. Use straight alpha. Adjust the scale so the panel occupies 960 × 720 timeline pixels, then move it to the bottom left. Leave 192 pixels at the left and 108 at the bottom.
3. Drag the still's right edge to set its duration. For four seconds at 30 fps, keep it on screen for 120 frames. Play over light and dark footage. Check the label at normal viewing size and inspect the corners for a white or black fringe.

See the [Resolve acceptance guide](resolve-acceptance.md) for the detailed playback checks.

## Optional map and publication rights

For a basemap, note the project's EPSG code below the timeline. In QGIS load data you have permission to use, set the project to that CRS, keep rotation at zero and export a north-up PNG with a matching world file. Leave room around the route. Follow the [QGIS steps](../README.md#prepare-the-map-in-qgis) and [import the offline map](../README.md#import-an-offline-map). Verify alignment at several known points.

Record provider, version, licence, required credit, permitted use and acquisition date. Permission to copy a map into a project may differ from permission to publish a commercial video. [Review the rights](../README.md#commercial-video-review) for each visible source and [check fonts](../README.md#check-map-fonts). If unsure, hide the layer or cancel. Include required attribution wherever the licence requires it.
