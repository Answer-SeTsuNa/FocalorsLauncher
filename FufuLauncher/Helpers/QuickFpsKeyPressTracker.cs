/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

namespace FufuLauncher.Helpers;

public sealed class QuickFpsKeyPressTracker
{
    public const long DefaultStaleKeyTimeoutMs = 1500;

    private readonly long _staleKeyTimeoutMs;
    private readonly object _lock = new();
    private readonly Dictionary<int, long> _downKeyTicks = new();

    public QuickFpsKeyPressTracker(long staleKeyTimeoutMs = DefaultStaleKeyTimeoutMs)
    {
        _staleKeyTimeoutMs = staleKeyTimeoutMs > 0 ? staleKeyTimeoutMs : DefaultStaleKeyTimeoutMs;
    }

    public bool TryAcceptKeyDown(int vkCode, long timestampMs)
    {
        lock (_lock)
        {
            if (_downKeyTicks.TryGetValue(vkCode, out var lastTick) &&
                timestampMs - lastTick >= 0 &&
                timestampMs - lastTick <= _staleKeyTimeoutMs)
            {
                _downKeyTicks[vkCode] = timestampMs;
                return false;
            }

            _downKeyTicks[vkCode] = timestampMs;
            return true;
        }
    }

    public void ReleaseKey(int vkCode)
    {
        lock (_lock)
        {
            _downKeyTicks.Remove(vkCode);
        }
    }

    // Treat the key as held even when it belongs to another shortcut. Releasing
    // Alt before Tab must not turn the tail end of Alt+Tab into a new press.
    internal bool AcceptSingleKey(int vk, long tick, Func<int, bool> down)
    {
        if (!TryAcceptKeyDown(vk, tick)) return false;
        // Do not interpret modified input as a standalone binding. Retain explicit
        // bindings to a modifier itself when it is the only key being pressed.
        return (vk == 0x5B || !down(0x5B)) && (vk == 0x5C || !down(0x5C)) &&
               (vk is 0x12 or 0xA4 or 0xA5 || !down(0x12)) &&
               (vk is 0x11 or 0xA2 or 0xA3 || !down(0x11)) &&
               (vk is 0x10 or 0xA0 or 0xA1 || !down(0x10));
    }

    public void Clear()
    {
        lock (_lock)
        {
            _downKeyTicks.Clear();
        }
    }

    public static int NormalizeRawInputVirtualKey(ushort vKey, ushort makeCode, ushort flags,
        Func<uint, uint>? mapScanCodeToVkEx = null)
    {
        if (vKey == 0 || vKey == 0xFF)
        {
            return 0;
        }

        const ushort riKeyE0 = 0x0002;
        var isE0 = (flags & riKeyE0) != 0;

        return vKey switch
        {
            0x10 => mapScanCodeToVkEx != null
                ? ResolveMappedOrFallback(mapScanCodeToVkEx(makeCode), 0x10)
                : (makeCode == 0x36 ? 0xA1 : 0xA0),
            0x11 => isE0 ? 0xA3 : 0xA2,
            0x12 => isE0 ? 0xA5 : 0xA4,
            _ => vKey
        };
    }

    private static int ResolveMappedOrFallback(uint mapped, int fallback) =>
        mapped is > 0 and < 256 ? (int)mapped : fallback;
}
