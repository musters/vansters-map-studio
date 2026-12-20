# Font resolution for REQ-124

The old DrawText call let Windows choose substitutes without exposing a result.
Preview and PNG need the same evidence as the pixels they produce. Return a
per-frame font report through IFrameRenderer and let the shell check project
text through the same layout routine without allocating a bitmap. Keep the
requested family and fallback order in the portable theme. Recompute local
matches on each machine so opening a project never rewrites the request.

Use the existing DirectWrite backend. Assign installed faces before measuring,
disable additional system fallback and draw the measured layout. Avoid WPF
measurement, font file access and a second rendering engine. Keep project text
and local licence descriptions out of serialized reports. Record the licence
description fingerprint when available and require review for each face.
Font availability does not grant permission to redistribute a font.

REQ-101 records changes to the per-frame font report in the export manifest. The
[export snapshot](export-snapshot.md) keeps a DirectWrite font collection
alive across measurement and rendering, then releases it when the job ends.

## Selection and measurement

Each theme font has a requested family, physical pixel size and up to 12
ordered fallback families. An empty fallback list permits only the requested
family. Family names are limited to 128 UTF-16 units and cannot be paths.
The renderer accepts up to 4,096 UTF-16 units per label. It rejects embedded
nulls and fails the frame if none of the requested families is installed.

Use normal weight, style and stretch, the en-US locale, 96 DPI and no automatic
wrapping. For each Unicode text element, select the first installed face with
[character coverage](https://learn.microsoft.com/en-us/windows/win32/api/dwrite/nf-dwrite-idwritefont-hascharacter)
for its visible characters. Keep combining marks and surrogate pairs together.
If no face covers the element, retain it in the first available face and report
the unsupported code points. An [empty fallback mapping](https://learn.microsoft.com/en-us/windows/win32/api/dwrite_2/nf-dwrite_2-idwritetextlayout2-setfontfallback)
keeps additional Windows substitutes out of the layout. Coverage checks cannot
guarantee a particular ligature or emoji sequence. Measure advance width including
trailing whitespace and line height after assigning all ranges. These are layout
metrics. The frame report also checks visible ink and halos for clipping.

## Font manifest

Each rendered label records its request, resolved faces in first-use order,
UTF-16 ranges with zero-based face indices, substitution flags, unsupported
code points and measured dimensions. The same information is available for
standalone measurement. The renderer reads [DirectWrite metadata](https://learn.microsoft.com/en-us/windows/win32/api/dwrite/ne-dwrite-dwrite_informational_string_id)
for face versions and embedded licence descriptions. The report includes the
SHA-256 of the UTF-8 licence description when present. This identifies the terms
shown locally. A missing description leaves rights unknown. No review or
commercial approval is inferred. No label strings, font paths or font bytes
are included.

## Map labels under REQ-056

Keep the project’s map text, visibility and geographic positions separate from
its adventure metadata and reusable theme. Prepare an immutable layout when
text or styling changes. This keeps font measurement off the UI thread and
lets preview and output use the same physical pixel offsets and UTM anchors.
The renderer can draw the halo with the same shaped layout as the foreground.
Use [DirectWrite overhangs](https://learn.microsoft.com/en-us/windows/win32/api/dwrite/ns-dwrite-dwrite_overhang_metrics)
and a pixel of rounding allowance to flag potential clipping, including the halo,
in the frame report. Keep warnings in the editing UI so they cannot appear in
rendered frames.

## Safe areas under REQ-059

Store title and action percentages with the project so composition and preview
can evaluate the same boundaries at any frame size. Use the title margin to
position headings and keep geographic anchors fixed. Check the ink bounds
already measured by DirectWrite, including the halo and rounding allowance.
Keep these bounds in memory for diagnostics. Place the guide lines in a
separate WPF overlay so switching them on never changes the frame buffer,
scene or PNG. Guide visibility belongs to the open viewport.
