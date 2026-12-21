# Offscreen renderer trial · REQ-005

## Decision

Use Direct2D software rendering into Windows Imaging Component (WIC) bitmaps with DirectWrite text as the first CPU backend. It met the [trial thresholds](accuracy.md) on the test machine. The trial required no GPU context, WPF window or new package. This is a rendering component. The desktop preview, timeline, import and export workflows have separate requirements.

![Synthetic raster, label and two route strokes at 960 by 720](rendering-trial-960.png)

[Inspect the 3840 × 2160 trial frame](rendering-trial-3840.png). Both PNGs show synthetic test data. They were encoded separately from the raw output for inspection. They are neither licensed basemaps nor evidence of production PNG export.

## Contract and ownership

- [IFrameRenderer](../src/VanstersMapStudio.Core/Rendering/FrameRendering.cs) receives a fixed scene, camera center in projected metres, metres per pixel, physical output dimensions and evaluated foreground items for a zero-based frame. Draw order follows the two immutable lists. The renderer does not advance progress or read a clock.
- The caller supplies exactly one writable buffer. Rows are top-down, tightly packed premultiplied BGRA8. Colors on vector primitives are straight RGBA. One 4K output buffer consumes 33,177,600 bytes. Budget separately for the WIC surface, source images and other frames. Validate input and output limits before allocating.
- The [CPU renderer](../src/VanstersMapStudio.Rendering/Direct2DFrameRenderer.cs) is stateless. Schedule synchronous calls on workers with separate buffers. A call checks cancellation before native setup, between items, during long point conversions and before copying the result. A native call already in progress runs to completion. Discard the destination after any failure.
- Every invocation creates its own WIC surface and Direct2D factory and acquires a DirectWrite factory reference. It balances successful COM initialization calls, pairs BeginDraw with EndDraw, checks deferred errors and releases owned native references in reverse order. Unsafe calls are confined to [WindowsGraphics](../src/VanstersMapStudio.Rendering/WindowsGraphics.cs) and its [font and layout bindings](font-resolution.md). Native bitmap uploads pin validated input bytes only during the copy. Check method signatures and inherited slot order against the Windows SDK before modifying those bindings.
- The WPF composition root registers the backend independently from preview availability. A different implementation can use the same Core scene without changing the project format.

## Evidence

The [fixture](../tests/VanstersMapStudio.Tests/Fixtures/RenderingScene.cs) uses a 4 × 2 synthetic raster with linear interpolation, an eight-point path, a four-point foreground stroke and one Segoe UI label on frame 225. The two cameras use 1 and ⅓ metre per pixel respectively. Vector widths and font sizes scale by 1 and 3. Each render uses 96 DPI and grayscale text antialiasing.

From the repository root, run the focused checks with

```powershell
dotnet test -c Release --filter FullyQualifiedName~FrameRendererTests --logger "console;verbosity=detailed"
```

The [tests](../tests/VanstersMapStudio.Tests/FrameRendererTests.cs) compare every repeated channel with a maximum difference of 2, verify interior color samples, and isolate text by subtracting a render with the label removed. They also check concurrent calls, camera precision, cancellation, invalid output sizes, an invalid raster during drawing and successful reuse after failure.

| Resolution | Solid / edge text pixels | Maximum repeated channel error | Median | 95th percentile |
| --- | ---: | ---: | ---: | ---: |
| 960 × 720 | 1,109 / 1,079 | 0 | 6.34 ms | 6.86 ms |
| 3840 × 2160 | 13,543 / 3,446 | 0 | 14.51 ms | 15.27 ms |

Measured separately in a temporary x64 Release console process referencing Rendering and the fixture. No PresentationCore, PresentationFramework or WindowsBase was loaded. For each size, render a reference, warm up ten times and time 100 calls with Stopwatch using one reused destination. Compare bytes outside the timing interval. The table reports the 50th and 95th ordered samples. A second process run produced identical output hashes.

For the final run, private memory sampled before and after each series went from 16.21 to 20.43 MiB and 86.61 to 87.88 MiB respectively. Process handle counts went from 261 to 262 and 268 to 268. Peak process working set was 146.53 MiB. The short run cannot establish long-term leak freedom or full export speed. Full-size source rasters, font substitution, long routes, encoder backpressure and long-session memory remain to be measured. See the [reviewed intro frames](accuracy.md#reviewed-intro-frames) for REQ-111 regression coverage.

The trial ran on Windows 11 Home x64 build 26300, Ryzen AI 7 350, 16 logical processors, 31.1 GiB physical memory, SDK 10.0.402, .NET 10.0.13. Direct2D 10.0.26100.1, DirectWrite and WindowsCodecs 10.0.26100.10248.

| SHA-256 input | Digest |
| --- | --- |
| System segoeui.ttf | `704EADA12961A27FD271F7D3B09E2066520E758390C1776744EFF430FEE30F6E` |
| Raw 960 × 720 BGRA | `CA659E093B816E95B4C3EFFAE0C89C62E29942BD73F8245CFCA8B2359EBD5E9C` |
| Raw 3840 × 2160 BGRA | `860D692DD066455B3F486522A9A618B97E4DDDF8472C3C96DD00F8E34B2A8D9E` |

The hashes identify this run. Different versions of system fonts or rasterizers may alter edge pixels.

## Windows references

The implementation follows Microsoft's [WIC bitmap render target API](https://learn.microsoft.com/en-us/windows/win32/direct2d/id2d1factory-createwicbitmaprendertarget), [pixel formats and alpha modes](https://learn.microsoft.com/en-us/windows/win32/direct2d/supported-pixel-formats-and-alpha-modes), [DirectWrite factory API](https://learn.microsoft.com/en-us/windows/win32/api/dwrite/nf-dwrite-dwritecreatefactory) and [COM initialization rules](https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-coinitializeex).
