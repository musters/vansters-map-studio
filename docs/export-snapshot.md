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
