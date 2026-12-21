# Geographic and rendering accuracy

REQ-125 defines acceptance limits for subsequent implementations. The limits are project decisions. The linked sources provide reference values or conventions. The [offline fixtures](../tests/VanstersMapStudio.Tests/Fixtures/Accuracy.cs) and [comparison tests](../tests/VanstersMapStudio.Tests/AccuracyTests.cs) run without a map, renderer, encoder or network connection.

## Acceptance rules

Use absolute error and inclusive limits. Check each axis and channel separately. Reject nonfinite numbers, missing samples, wrong dimensions, incorrect CRS or mismatched channel layouts before comparing. Report the worst error and its location. Never average away a failing sample.

| Measurement | Maximum absolute error | Reason |
| --- | ---: | --- |
| WGS84 ellipsoid distance | 0.01 m per reference pair | Above the published millimetre rounding, small enough to catch a spherical approximation |
| Projected easting and northing | 0.02 m per axis | Allows centimetre-rounded inputs and outputs |
| Inverse longitude and latitude | 0.0000002° per axis | About 2.2 cm of latitude |
| Raster or viewport position | 0.25 physical pixel per axis | Detects a half-pixel origin shift |
| CPU golden image | 2 levels per 8-bit premultiplied channel | Small allowance for rasterization rounding |
| Lossless PNG alpha | 0 levels | PNG must preserve every alpha byte |
| PNG composited RGB | 1 level per 8-bit channel | Allows integer conversion rounding |
| Decoded SDR video | 4 levels per 8-bit RGB channel in patch interiors | Allows limited-range conversion and compression while detecting range errors |

Use exact equality for duplicate-point distance, dimensions, frame indices and frame counts. Review changes to limits and reference data separately from changes to algorithms. Record any proposed exception with measurements and justification.

## Geographic controls

Use longitude then latitude in decimal degrees. Distance is surface distance on WGS84 without elevation. The equatorial pair spans 0.01° along the equator, so its length is 6,378,137 × π / 18,000 metres. The [GeographicLib WGS84 examples](https://geographiclib.sourceforge.io/html/python/examples.html) give the semi-major axis and the long inverse-distance case in latitude-first order.

| From (lon, lat) | To (lon, lat) | Metres |
| --- | --- | ---: |
| −81, 0 | −80.99, 0 | 1,113.194907932736 |
| 174.81, −41.32 | −5.50, 40.96 | 19,959,679.267 |

[Wgs84Geodesic](../src/VanstersMapStudio.Core/Geography/Wgs84Geodesic.cs) uses [Vincenty's inverse equations](https://www.ngs.noaa.gov/PUBS_LIB/inverse.pdf) with a bounded iteration for short legs and bisection for long arcs. For opposite reduced latitudes near antipodes, it solves for the azimuth on a half turn of the auxiliary sphere. No spherical distance fallback is used.

[REQ-027 tests](../tests/VanstersMapStudio.Tests/RouteDistanceTests.cs) checked both directions. The equatorial error was below 0.000001 m. The largest absolute difference from the published values was 0.00035613 m on the second pair, in both directions. These measurements describe the reference fixtures only.

Use the second pair to stress geodesic inversion only. It is outside the supported extent for a single local UTM map.

For projection, test both directions independently with the printed coordinates. Feed the reference metres directly into the inverse transform. A forward/inverse round trip alone can hide matching errors.

| Fixed UTM zone | Longitude | Latitude | Easting (m) | Northing (m) | Reference |
| --- | ---: | ---: | ---: | ---: | --- |
| 10 north | −120.108 | 34.36116666 | 765975.641 | 3805993.134 | [pyproj WGS84 example](https://pyproj4.github.io/pyproj/stable/api/proj.html) |
| 17 north | −81 | 0 | 500000 | 0 | Central meridian and equator by [UTM definition](https://proj.org/en/stable/operations/projections/utm.html) |
| 59 south | 174 | −44 | 740526.32 | 5123750.87 | [PROJ southern example](https://proj.org/en/stable/operations/projections/utm.html) |

The southern example specifies zone 59 even at the zone boundary. Keep it fixed. PROJ's example uses its default GRS80 ellipsoid and centimetre rounding. Use it as a secondary check of southern false northing within the stated budget. The first row is the explicit WGS84 control.

### Local WGS84 transform

[Wgs84Utm](../src/VanstersMapStudio.Core/Geography/Wgs84Utm.cs) implements [EPSG method 9807](https://epsg.io/9807-method) using the fourth-order series. The API takes WGS84 (EPSG:4326) in explicit **longitude, latitude** order. Adapt external data with latitude-first axes at its input boundary. The output is **easting, northing** in metres. Select one zone and hemisphere for the entire transform. Use EPSG:32601–32660 north or EPSG:32701–32760 south. Coordinates from different grids cannot be combined directly.

The supported domain is the [standard six-degree strip](https://proj.org/en/stable/operations/projections/tmerc.html) within 3° of the central meridian, from the equator through 84°N or 80°S. Both edges are included for explicitly selected zones. No automatic wrapping, zone changes or widened Norway/Svalbard exceptions are applied. Inverse conversion allows up to 0.0000002° of rounding at an edge and clamps this residual to the edge. The hemisphere determines the false northing even at latitude zero.

[Transform tests](../tests/VanstersMapStudio.Tests/UtmTests.cs) use the reference values above independently in each direction. Additional round trips check 60 zones × 6 latitudes × 5 longitude offsets. These checks do not establish accuracy of recorded GPS data or raster alignment.

### Project grid and layer alignment

[ProjectProjection](../src/VanstersMapStudio.Core/Geography/ProjectProjection.cs) selects a single standard UTM strip containing the entire initial extent. If all points sit on one shared edge, the eastern strip wins. The endpoints −180° and +180° use zones 1 and 60 respectively. Equator-only data defaults to north. Empty projects can defer grid selection until there is a location.

The serializable grid contains both fields, for example `{"Zone":17,"Hemisphere":"North"}`. Reuse that grid for every segment and landmark. Never reselect it to accommodate a new layer. Full project file persistence follows in REQ-013 and REQ-012.

- Split routes crossing a zone boundary, the equator or the antimeridian into separate local projects. Polar extents beyond 80°S or 84°N are unsupported.
- Use a north-up raster in the project EPSG coordinate system. Reproject mismatched rasters externally before importing. The extent check uses all four outer corners.
- [FrameTransform](../src/VanstersMapStudio.Core/Rendering/FrameTransform.cs) subtracts the camera center in double precision, divides by metres per physical pixel and flips northing for downward screen Y. The renderer uses this transform for raster edges, stroke vertices and text anchors. Text glyphs have their own font metrics relative to the anchor.

## Synthetic raster and viewport

Use a north-up 960 × 720 raster in zone 10 north. The [GDAL geotransform convention](https://gdal.org/en/stable/tutorials/geotransforms_tut.html) places the upper-left outer corner at (0, 0). The transform is (765014.641, 2, 0, 3806714.134, 0, −2). The matching world file uses the first pixel **center** as its origin. At native scale use these projected points.

| Easting (m) | Northing (m) | Expected x, y in pixels |
| ---: | ---: | --- |
| 765015.641 | 3806713.134 | 0.5, 0.5 |
| 765975.641 | 3805993.134 | 480.5, 360.5 |
| 766933.641 | 3805275.134 | 959.5, 719.5 |

The middle point is the independent WGS84 control above. At 2× zoom around the upper-left outer corner, its position becomes (961, 721) on a 1920 × 1440 surface. Also verify that zoom around the point itself preserves its screen position.

## Image and video controls

- **CPU rendering.** Compare the same immutable scene at 960 × 720 and 3840 × 2160 against separate, reviewed same-size references. Compare 8-bit premultiplied RGBA after channel reordering, with no scaling. Use the provisional opaque progress red (230, 70, 64, 255) from REQ-050 for a solid interior sample. See the [reviewed intro frames](#reviewed-intro-frames) for the pinned reference environment.
- **Alpha.** Use a 960 × 720 transparent panel with five equal vertical strips of straight red at alpha 0, 1, 128, 254 and 255. Check decoded [PNG](https://www.w3.org/TR/png-3/) alpha exactly. Using [source-over](https://www.w3.org/TR/compositing-1/#porterduffcompositingoperators_srcover) in the same 8-bit sample space, red at alpha 128 gives (128, 0, 0) over black and (255, 127, 127) over white. Check both backgrounds. Ignore hidden straight RGB at zero alpha.
- **SDR.** Use eight equal vertical bars at 1920 × 1080 and 3840 × 2160. In sRGB order use black, gray 128, white, red, green, blue, route red (230, 70, 64) and route gray (133, 133, 133). Primaries use 255 in one channel and zero elsewhere. Encode an opaque 15-second, 30 fps H.264 yuv420p reference with [BT.709](https://www.itu.int/rec/R-REC-BT.709-6-201506-I/en) SDR conversion and tags. Verify metadata separately. Decode back to full-range sRGB and check every channel in the central 16 × 16 pixels of each bar on frames 0, 225 and 449. Examine edge quality separately because chroma subsampling mixes adjacent colors.

### Intro frame repeatability

The [intro snapshot](../src/VanstersMapStudio.Core/Rendering/IntroSnapshot.cs) captures the schedule, prepared route and style, projected bounds, measured labels, safe margins, icon and frame size. Evaluation uses a zero-based integer frame index. Elapsed time and earlier seeks have no effect.

Run `dotnet test --filter FullyQualifiedName~IntroSnapshotTests` to repeat the check. With the same Direct2D renderer, fonts and assets, render a different frame between visits to each sampled index. Compare camera and foreground values exactly. Compare every premultiplied BGRA8 channel at the same pixel coordinates with an inclusive limit of two levels. This check covers all four phases at 30000/1001 fps. It does not establish equivalence across font or renderer versions.

### PNG alpha conversion

The renderer produces premultiplied BGRA8. For each still or sequence frame, call `PngPixels.ConvertToStraightBgra` once on a private export buffer. Discard the buffer on cancellation or failure because conversion happens in place. Keep shared preview pixels premultiplied.

Alpha stays unchanged. Fully transparent pixels become transparent black and opaque pixels retain all color bytes. For intermediate alpha, divide each premultiplied channel times 255 by alpha and round to nearest with ties upward. Reject channels greater than alpha. This preserves the stored coverage even when very low alpha has already discarded some original color precision. Pass the result to Windows Imaging Component as straight BGRA8 for RGBA PNG encoding.

Run `dotnet test --filter FullyQualifiedName~PngAlphaTests` to check every valid nonzero alpha and channel pair against decimal rounding. The Windows PNG round trips check the five strips above and a 256 × 128 antialiased route. The route references are separate Direct2D renders on solid black and white. All decoded pixels met the exact alpha and one-level composite limits.

### Rec.709 SDR video

Treat scene colors and raster samples as full-range sRGB. Direct2D receives normalized sRGB components and renders premultiplied BGRA8. Supply an opaque frame to the H.264 encoder. Transparent overlays use the PNG path above.

The encoder uses FFmpeg's `lutrgb` to linearize each sRGB channel and apply the BT.709 transfer function. The two spaces share primaries. The `scale` filter then uses the BT.709 matrix and converts full-range RGB to limited-range Y′CbCr. Output is 8-bit H.264 `yuv420p` with TV range and BT.709 primaries, transfer and matrix.

In DaVinci Resolve, interpret the MP4 as Rec.709 SDR with Video data levels. In a color-managed project, match the clip input to the encoded BT.709 transfer and let the project handle the timeline and display transform. Avoid a second sRGB conversion. For a level check, compare black, middle gray and white against the chart after conversion to the same viewing space. Actual Resolve playback remains a separate REQ-113 check.

With `VMS_TEST_FFMPEG` set as described in the README, run `dotnet test --filter FullyQualifiedName~SdrChart --logger "console;verbosity=detailed"`. The tests render the eight bars once per size and stream the same opaque frame 450 times. They inspect FFmpeg's reported input stream tags on reopening the MP4, then read decoded Y, Cb and Cr planes. Independent limited-range expansion, inverse BT.709 matrix and transfer, and sRGB encoding recover RGB values for comparison.

On Windows x64 with FFmpeg N-92722-gf22fcd4483 and libx264, both 1080p and UHD measured a maximum error of 3 levels per channel in the patches on all three sampled frames. The limit is 4. The two columns on each side of each internal boundary across the central 16 rows also peaked at 3. These aligned bars do not measure fine text or moving lines. Both streams reported limited-range BT.709 with no reported HDR mastering or content light metadata.

## Reproduction and evidence

The comparison fixtures were checked on Windows 11 Home x64 build 26300, SDK 10.0.402 and .NET runtime 10.0.13. From the repository root run `dotnet test --filter FullyQualifiedName~AccuracyTests`. These tests inject known deviations and verify the reference arithmetic. They do not measure production rendering or geographic accuracy.

For actual feature acceptance, record the commit, OS, architecture, SDK/runtime, fixture source or hash, resolution, DPI, frame, renderer, fonts, encoder and decoder versions, settings, maximum errors and pass/fail result where applicable. Keep personal paths and GPS data out of shared evidence.

Real Hermit Lake alignment remains unverified. Check a permitted raster against the recorded route and independently identified landmarks, documenting source resolution, GPS uncertainty and observed offsets before making accuracy claims.

## Reviewed intro frames

[GoldenFrameTests](../tests/VanstersMapStudio.Tests/GoldenFrameTests.cs) evaluates the default 450-frame hiking intro with the [synthetic fixture](../tests/VanstersMapStudio.Tests/Fixtures/RenderingScene.cs). The eight vertices are converted from UTM zone 10 north to WGS84 and projected through the production route pipeline. A 4 × 2 charcoal and blue raster supplies a known map boundary. No private GPX or external tiles are involved.

The [six references](../tests/VanstersMapStudio.Tests/Fixtures/Golden) show the opening overview at frame 0, travel at 225 and the finish at 449. Each has independent 960 × 720 and 3840 × 2160 renders. Inspect the raster edges, gray remaining route, red traveled portion, yellow hiking marker and the North Ridge and Test Lake labels. The opening starts with no progress. The marker reaches the last vertex at the finish.

The reference host ran Windows x64 build 26300, Direct2D 10.0.26100.1, .NET 10.0.13 and SDK 10.0.402. Rendering used the CPU WIC target at 96 DPI with grayscale DirectWrite text. Both labels rendered as Segoe UI Regular version 5.72 on that host. No font files are distributed. The golden test checks the resolved family and face, then uses the pixel comparison below as the compatibility gate: another installed font version is acceptable only if its output remains within the documented per-channel tolerance.

The test decodes embedded opaque PNGs without color profile conversion. Both buffers use BGRA order, so the corresponding RGBA channels compare directly. Opaque straight and premultiplied values coincide. Every channel must be within two levels, with rendered alpha exactly 255. No resizing or averaging is allowed. A failure identifies the frame, pixel, channel and values.

### Reviewing changes

Run the following from the repository root after a Release build. The optional candidate capture still checks the embedded references and writes separate folders per resolution under the test output directory.

```powershell
$env:VMS_GOLDEN_CANDIDATES = '1'
try {
    dotnet test --configuration Release --no-build --filter FullyQualifiedName~GoldenFrameTests
} finally {
    Remove-Item Env:VMS_GOLDEN_CANDIDATES
}
```

Inspect `tests/VanstersMapStudio.Tests/bin/Release/net10.0-windows/Candidates/`. Compare each affected image with its reference at native size. Investigate host, font and fixture differences first. Require explicit review of the visual change and document the reason before replacing any reference. Rebuild to embed reviewed images, then rerun the full suite. Never refresh baselines automatically.
