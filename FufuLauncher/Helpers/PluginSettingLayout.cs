namespace FufuLauncher.Helpers;

/// <summary>Arrange the visible controls only. File order, values and individual pins stay independent.</summary>
internal static class PluginSettingLayout
{
    internal const int Spacing = 12; // SettingRowTemplate's horizontal StackLayout
    internal const int MinimumSlotWidth = 248; // 200-dip fields, frame padding, spacing and rounding
    internal const int MaximumSlotWidth = 312;

    internal static (int Columns, double SlotWidth) Measure(double viewportWidth)
    {
        const int scrollbar = 16;
        var available = Math.Max(1, viewportWidth - scrollbar + Spacing);
        var columns = Math.Max(1, (int)(available / MinimumSlotWidth));
        var width = Math.Max(Spacing + 1, Math.Floor(available / columns));
        // In a single column the frame can use the full line without separating the controls.
        return (columns, columns == 1 ? width : Math.Min(width, MaximumSlotWidth));
    }

    // When the camera family wraps, keep its three axes or movement parameters on the same line.
    // A filter may have removed a member. Only split when the entire numeric trio is visible.
    internal static int FirstLineCount<T>(T[] items, Func<T, string> section, int columns)
    {
        if (columns < 3 || items.Length <= columns) return items.Length;
        var firstParameter = section(items[^3]);
        return firstParameter.Equals("CameraOffsetX", StringComparison.OrdinalIgnoreCase)
               || firstParameter.Equals("FreeCamMoveSpeed", StringComparison.OrdinalIgnoreCase)
            ? items.Length - 3
            : items.Length;
    }

    // Use section IDs so that translations, preset ordering and similarly named third-party options
    // cannot pair an unrelated control with a hotkey.
    private static readonly string[][] Families =
    [
        ["FpsUnlock", "TargetFps"],
        ["LowRenderScale", "RenderScaleValue"],
        ["FovUnlock", "FovValue", "FovLimitCheck"],
        ["HideGrass", "HideGrassIndiscriminate"],
        ["EnableCustomTitle", "CustomTitleText"],
        ["EnableCameraOffset", "CameraOffsetKey", "CameraOffsetX", "CameraOffsetZ", "CameraOffsetY"],
        ["EnableFreeCam", "FreeCamKey", "FreeCamLockKey", "FreeCamMoveSpeed", "FreeCamSprintMult", "FreeCamMouseSensitivity"],
        ["EnableCameraDistance", "CameraMaxDistance"],
        ["RedirectCraft", "CraftKey"],
        ["AutoCook", "AutoCookKey"],
        ["AutoExpedition", "AutoExpeditionKey"],
        ["EnableRainbowDamage", "RainbowDamageMode", "RainbowFixedColorIdx"]
    ];

    private static readonly Dictionary<string, string[]> FamilyByKey = Families
        .SelectMany(family => family.Select(key => (key, family)))
        .ToDictionary(x => x.key, x => x.family, StringComparer.OrdinalIgnoreCase);

    // Each row consists of whole families. A family wider than the viewport uses multiple lines
    // inside its own frame. A lone visible member takes one ordinary slot, without an empty partner.
    internal static IEnumerable<T[][]> Rows<T>(IEnumerable<T> visible, Func<T, string> section, int columns)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        var remaining = visible.ToList();
        var blocks = new List<T[]>();
        while (remaining.Count > 0)
        {
            var first = remaining[0];
            if (!FamilyByKey.TryGetValue(section(first), out var family))
            {
                blocks.Add([first]);
                remaining.RemoveAt(0);
                continue;
            }

            var members = new List<T>();
            foreach (var key in family)
            {
                int at = remaining.FindIndex(item => key.Equals(section(item), StringComparison.OrdinalIgnoreCase));
                if (at < 0) continue;
                members.Add(remaining[at]);
                remaining.RemoveAt(at);
            }
            blocks.Add(members.ToArray());
        }

        // Keep related settings together at the top of each category. Use single controls to
        // fill the spare column on odd-width displays, never half of the next pair.
        var pending = blocks.OrderBy(block => block.Length == 1).ToList();
        while (pending.Count > 0)
        {
            var row = new List<T[]> { pending[0] };
            int free = columns - pending[0].Length;
            pending.RemoveAt(0);
            while (free > 0)
            {
                int at = pending.FindIndex(block => block.Length <= free);
                if (at < 0) break;
                row.Add(pending[at]);
                free -= pending[at].Length;
                pending.RemoveAt(at);
            }
            yield return row.ToArray();
        }
    }
}
