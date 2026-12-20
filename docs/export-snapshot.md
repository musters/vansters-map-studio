# Export snapshot isolation (REQ-126)

Capture the active composition on the project thread before the first await. A
private project copy shares immutable arrays and values, including recorded
samples, and has its own theme and source registry. This lets the existing intro
and minimap evaluators consume the same inputs as preview without retaining a
live editor or copying large routes. Only managed sources used by that composition
need verification. Keep the recorded GPX for distance and timing even when its
stroke is hidden.

The shell already composes the platform image decoders, managed storage, review
prompt and renderer. Keep the job lifetime there so the production projects
continue to depend on Core alone. Verify content on a worker, hold read handles
through the job, and decode from those same handles. The project thread reviews
the verified selection. The returned subset controls both drawing and credits.
A declined review never starts the consumer.

Use one DirectWrite system collection for measurement and drawing within a job.
Keep the factory and collection alive together and serialize access against
disposal. Frame surfaces and drawing targets stay local to each render. The
next job checks for font updates. No font files are copied.

For timed video and PNG sequences, use a bounded channel of frame indices and
two exact-size buffers owned by the job. A shared pool can round up large
allocations or retain pixels across jobs. Two buffers let rendering overlap one
write while keeping the preflight estimate independent of duration. Each
ordered request releases the previous buffer under the existing FrameSource
contract. The PNG adapter awaits each write before requesting another frame.
A failed sink must interrupt a producer waiting for a slot. A failed producer
must interrupt a blocked encoder. Join both before closing the snapshot.

Single images still use a caller-owned buffer. On every exit, invalidate access
to the prepared composition and release native and file resources. The later
export coordinator owns staging, output validation and publication.

## Export progress (REQ-096)

Each snapshot job can expose one current reading. Count successful renders in
schedule order, including a single selected still. Use a monotonic clock for
job elapsed time and measure rendering separately so time spent reviewing
sources does not inflate the estimate. The estimate covers remaining frames.
Keep showing Finishing until the consumer returns and resources are released.
A finished snapshot does not imply publication of a file.

The WPF progress view samples that reading five times a second at background
priority. This bounds UI work even for fast producers and keeps elapsed time
moving while a sink stalls. No per-frame dispatcher queue or frame history is
needed. The export commands will host this view when they are available.

## Cancellation (REQ-097)

The progress view and the caller share one job lifetime. Request cancellation
asynchronously so process termination and pipe shutdown cannot block the
dispatcher. Disable Cancel while stopping. Wait for the snapshot consumer,
render producer, child processes and cancellation callbacks before reporting
a terminal state.

Use WithTemporaryOutputAsync inside the snapshot consumer for scratch files.
Only its fresh child directory belongs to the job. Await writers and validators
inside the callback and pass the supplied token through every operation.
The callback must move any accepted output out before returning. Cleanup
removes the scratch directory on every exit and reports failures. It never
takes a published file path as a cleanup target. Atomic publication and
media-specific validation are separate requirements.

## Atomic output (REQ-098)

Use a dedicated transaction directory beside the destination. The ordinary
scratch helper always deletes its contents, which would destroy the recovery
copy if a rollback failed. The transaction owns separate new and previous
directories and uses the final basenames. Stage the two existing credit
sidecars with the media. Require a validator for the staged output before
publication. Format-specific checks belong to REQ-099.

Reserve the destination across processes. Ask for explicit approval of every
existing target together, including a sequence directory as a whole. Check
for changes during approval. Replace individual files with Windows file
replacement and backup. Publish the media last. A sequence needs two directory
renames. Windows provides no single atomic swap for this group, so reverse
completed steps on failure. Keep recovery copies and report their location
when rollback cannot finish. A crash can likewise leave the transaction
directory for manual recovery. Never recursively replace an arbitrary folder.

Honor cancellation up to the commit boundary. Once renames begin, finish the
transaction or undo it. Cleanup trouble after commitment is a warning about
the retained folder, not a failed export. Keep the WPF confirmation on the
owner dispatcher and all filesystem work on the snapshot worker.

## Staged media validation (REQ-099)

The snapshot supplies the mandatory validator before the overwrite prompt.
Render references again from the pinned job so comparison needs no frame
history. Keep Windows PNG decoding in the desktop project with the existing
WIC and PNG checks. Compare straight BGRA, including alpha, at every pixel.
Use one-based frame000001.png names in schedule order. Validate by index
independently of directory enumeration order.

Keep tool processes in Export. Require the configured version and capability
checks before reading a local MP4. Inspect counted frames and stream metadata
with ffprobe, then decode the first, middle and last frames with FFmpeg.
Read raw 4:2:0 planes one frame at a time. Compare to the scheduled rendering
after converting limited-range BT.709 to sRGB. Limit diagnostic and metadata
handling and never surface raw tool output.

Require a single H.264 yuv420p stream, matching dimensions, both rational
rates, declared and counted frames, limited range and BT.709 tags. Allow
1 ms of rounding in stream and container duration. Limit JSON to 128 KiB
and inspection plus decoding to ten minutes. Treat error-level diagnostics
as failures even if the process returns zero.

For each sampled picture, allow up to four levels of mean absolute error
per RGB channel. Also limit the absolute mean signed error per channel in
each 32 × 32 tile to 12 levels. The second check catches localized changes
while allowing edge errors from chroma subsampling to cancel. These are
operational thresholds for lossy map images. The separate chart test still
checks individual patch-interior samples against the four-level tolerance
in [accuracy controls](accuracy.md#rec709-sdr-video).

## Export manifest (REQ-101)

Publish a versioned JSON record beside the media and two credit files. Keep
assembly versions and the frozen composition projection in the desktop project
where both renderer and export contracts are available. Stage the reviewed
credits first and bind their basenames and SHA-256 digests to the manifest.
This avoids duplicating user-entered notices and URLs in the technical record.
Use the verified asset IDs and hashes. Never serialize a project, paths, tool
settings, coordinate data, label strings or local font licence descriptions.

Collect font evidence from the actual ordered renders inside the write
callback. Serialize one report at a time and record its zero-based starting
frame only when it changes. The last report applies through the end of the
output. This bounds retained history even if every frame differs. Stop
collection before validation rerenders any frames. Require a complete set
and the active encoder version for video. Include the manifest in the same
approval, fingerprint and rollback checks as the other files.

## Shared safeguards (REQ-129)

Use ExportCoordinator as the application entry point for every format.
Capture machine settings once per job. Use the destination parent for
capacity checks and use the same normalized destination for publication.
Keep the snapshot consumer and its staging API internal. A PNG adapter only
receives a new stream, the frame dimensions and borrowed straight pixels.
The coordinator controls sequence filenames, order and disposal. Video uses
the configured encoder and validator as a pair. No video tool runs on a PNG
path. Keep the shell commands limited to implemented formats.

## Opaque MP4 (REQ-089)

Keep a single export dialog and progress lifecycle for every format. Use
the applied intro preset so timing, rate control and frame dimensions match
the size check. MP4 needs both local tools and an opaque background. Check
the configured executables before starting the frame stream and verify the
staged MP4 again before publication. Keep the existing libx264 CPU path,
limited-range Rec.709 conversion and per-frame opacity check. PNG operations
must never launch a video tool.

## PNG sequence (REQ-091)

Use the same PNG dialog and encoder for the full applied intro. Select a
parent and a single child name so the parent can never be replaced as the
sequence. Let the existing transaction stage the folder and its three
siblings. Keep the applied layer alpha, rate, duration and size independent
of single-frame controls. Use the frame count to pad every number to the
same width (at least six digits), including the manifest and validator.
This keeps filename order chronological past frame 999999.

## Static PNG (REQ-092)

The File menu opens a modal still-image editor. Seed its frame from the
workspace timeline and identify visits by saved IDs, including repeated
locations. A saved minimap keeps its camera and layout. A landmark alone
uses the default minimap layout. Apply size overrides to the detached job
before checking limits. No editor preview, guide or footage surface is used.

Use the built-in WPF PNG encoder on the snapshot worker. It receives straight
BGRA and the coordinator owns its destination stream. Preserve alpha unless
the user requests a white matte. Composite on premultiplied pixels before
straight conversion, so low-alpha edges keep their coverage. Reproduce that
choice during validation and record it in the manifest. Require successful
validation and publication before reporting a saved file.

The project thread handles capture and review. The snapshot worker handles
rendering, staging and validation. Overwrite confirmation must marshal to
the owner dispatcher. Validate required intro ink on rendered frames and
reject nonopaque video frames before encoding. Minimap checks remain in
the PNG renderer. Propagate failures, cancellation and recovery details.
Only return a committed publication after the snapshot and transaction have
both finished. A declined review or overwrite returns an uncommitted result.
