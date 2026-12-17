using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

public sealed record RouteProcessingSettings(bool CollapseRepeatedPositions)
{
    public static RouteProcessingSettings Original { get; } = new(false);

    internal bool OmitPosition(ReadOnlySpan<Wgs84Point> segment, int index) =>
        CollapseRepeatedPositions && index > 0 && segment[index] == segment[index - 1];

    // Enumerate a single segment from the immutable original. A display option
    // never removes samples from the recording or changes the project geometry.
    internal IEnumerable<Wgs84Point> Display(ImmutableArray<Wgs84Point> original, CancellationToken token = default)
    {
        for (int i = 0; i < original.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (OmitPosition(original.AsSpan(), i))
                continue;
            yield return original[i];
        }
    }
}
