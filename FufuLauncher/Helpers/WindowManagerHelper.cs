/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using WinRT.Interop;

namespace FufuLauncher.Helpers
{
    public static class WindowManagerHelper
    {
        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        public static double GetScaleFactor(Microsoft.UI.Xaml.Window window)
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            var dpi = GetDpiForWindow(hwnd);
            return dpi / 96.0;
        }

        public static void ResizeWithDpi(AppWindow appWindow, Microsoft.UI.Xaml.Window window, int logicalWidth,
            int logicalHeight)
        {
            var hwnd = WindowNative.GetWindowHandle(window);
            var dpi = GetDpiForWindow(hwnd);
            var scale = dpi / 96.0;
            var physicalWidth = (int)Math.Round(logicalWidth * scale);
            var physicalHeight = (int)Math.Round(logicalHeight * scale);
            appWindow.Resize(new SizeInt32(physicalWidth, physicalHeight));
        }

        public static void PlaceOnOwnerDisplay(AppWindow window, Microsoft.UI.Xaml.Window owner, int width, int height)
        {
            var area = DisplayArea.GetFromWindowId(owner.AppWindow.Id, DisplayAreaFallback.Primary);
            if (area == null) return;

            var work = area.WorkArea;
            var scale = GetScaleFactor(owner);
            var w = Math.Min((int)Math.Round(width * scale), work.Width);
            var h = Math.Min((int)Math.Round(height * scale), work.Height);
            var target = new RectInt32(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h);
            window.MoveAndResize(target);
            // Moving to a display with a different DPI can resize the window again during WM_DPICHANGED.
            if (window.Size.Width != w || window.Size.Height != h ||
                window.Position.X != target.X || window.Position.Y != target.Y)
                window.MoveAndResize(target);
        }

        public static void CenterWindowOnScreen(AppWindow appWindow, double currentWidth, double currentHeight)
        {
            try
            {
                var displayArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
                if (displayArea == null) return;

                var workArea = displayArea.WorkArea;
                var currentSize = appWindow.Size;

                if (currentSize.Width <= 0 || currentSize.Height <= 0)
                {
                    currentSize = new SizeInt32((int)Math.Round(currentWidth), (int)Math.Round(currentHeight));
                }

                var targetX = workArea.X + Math.Max(0, (workArea.Width - currentSize.Width) / 2);
                var targetY = workArea.Y + Math.Max(0, (workArea.Height - currentSize.Height) / 2);

                var testArea = Environment.GetEnvironmentVariable("FUFU_TEST_RECT")?.Split(',');
                if (testArea?.Length == 4 && int.TryParse(testArea[0], out int x) && int.TryParse(testArea[1], out int y)
                    && int.TryParse(testArea[2], out int w) && int.TryParse(testArea[3], out int h))
                {
                    currentSize = new SizeInt32(Math.Min(w,currentSize.Width), Math.Min(h,currentSize.Height));
                    appWindow.Resize(currentSize);
                    targetX = x + Math.Max(0, (w-currentSize.Width)/2);
                    targetY = y + Math.Max(0, (h-currentSize.Height)/2);
                }
                appWindow.Move(new PointInt32(targetX, targetY));
            }
            catch
            {
            }
        }
    }
}