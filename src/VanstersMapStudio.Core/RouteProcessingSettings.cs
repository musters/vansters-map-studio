using System.Collections.Generic;
using System.Collections.Immutable;
using VanstersMapStudio.Core.Geography;

namespace VanstersMapStudio.Core;

public sealed record RouteProcessingSettings(bool CollapseRepeatedPositions)
{
    public static RouteProcessingSettings Original { get; } = new(false);

    // Enumerate a single segment from the immutable original. A display option
    // never removes samples from the recording or changes the project geometry.
    internal IEnumerable<Wgs84Point> Display(ImmutableArray<Wgs84Point> original)
    {
        for (int i = 0; i < original.Length; i++)
        {
            if (CollapseRepeatedPositions && i > 0 && original[i] == original[i - 1])
                continue;
            yield return original[i];
        }
    }
}
