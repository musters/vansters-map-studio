using System;
using System.Text.Json.Serialization;

namespace VanstersMapStudio.Core;

// The intro and every minimap observe one project-owned instance. Render jobs
// capture Current once so subsequent edits cannot change an in-flight frame.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ProjectTheme
{
    public MapTheme Defaults { get; private set; }
    public ThemeOverrides Overrides { get; private set; }
    [JsonIgnore] public MapTheme Current { get; private set; }
    public event EventHandler? Changed;

    [JsonConstructor]
    public ProjectTheme(MapTheme defaults, ThemeOverrides overrides)
    {
        Current = Resolve(defaults, overrides);
        Defaults = defaults;
        Overrides = overrides;
    }

    public void SetDefaults(MapTheme defaults) => Apply(defaults, Overrides);
    public void SetOverrides(ThemeOverrides overrides) => Apply(Defaults, overrides);

    private void Apply(MapTheme defaults, ThemeOverrides overrides)
    {
        if (defaults == Defaults && overrides == Overrides)
            return;
        var next = Resolve(defaults, overrides);
        Defaults = defaults;
        Overrides = overrides;
        Current = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static MapTheme Resolve(MapTheme defaults, ThemeOverrides overrides)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(overrides);
        defaults.Validate();
        var result = overrides.Resolve(defaults);
        result.Validate();
        return result;
    }
}
