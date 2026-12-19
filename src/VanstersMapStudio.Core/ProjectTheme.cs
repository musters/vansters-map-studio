using System;
using System.Text.Json.Serialization;
using VanstersMapStudio.Core.Rendering;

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

    public static ProjectTheme CreateDefault()
    {
        var gold = new Rgba(0xF7, 0xD3, 0x6B);
        return new ProjectTheme(new MapTheme
        {
            SchemaVersion = MapTheme.CurrentVersion,
            Name = "Vansters (provisional)",
            Background = new(0x20, 0x26, 0x25),
            Water = new(0x30, 0x4B, 0x55),
            Contours = new(0x48, 0x52, 0x4A),
            Route = new(0x85, 0x85, 0x85),
            Progress = new(0xE6, 0x46, 0x40),
            Landmark = gold,
            Activity = gold,
            Text = new(0xF5, 0xF5, 0xF5),
            TitleFont = new("Segoe UI", 48),
            LabelFont = new("Segoe UI", 32),
            RouteWidthPixels = 8,
            ProgressWidthPixels = 8,
            Icon = ActivityIcon.Hiking,
            ActivitySizePixels = 48,
            StarSizePixels = 32
        }, new ThemeOverrides());
    }

    [JsonConstructor]
    public ProjectTheme(MapTheme defaults, ThemeOverrides overrides)
    {
        Current = Resolve(defaults, overrides);
        Defaults = defaults;
        Overrides = overrides;
    }

    public void SetDefaults(MapTheme defaults) => Apply(defaults, Overrides);
    public void SetOverrides(ThemeOverrides overrides) => Apply(Defaults, overrides);

    internal void Apply(MapTheme defaults, ThemeOverrides overrides)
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
