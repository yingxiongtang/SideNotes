using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SideNotes
{
    // These surfaces follow the pointer while the foreground application keeps keyboard focus.
    internal sealed class PassiveWindow : IDisposable
    {
        private const int PopupStyle = unchecked((int)0x80000000);
        private const int ExtendedStyles = 0x08000088; // NOACTIVATE | TOOLWINDOW | TOPMOST
        private const uint ShowWithoutMovingOrActivating = 0x0053;
        private readonly HwndSource source;

        internal PassiveWindow(string title, FrameworkElement content, bool transparent = false)
        {
            HwndSourceParameters parameters = new HwndSourceParameters(title, 1, 1)
            {
                WindowStyle = PopupStyle,
                ExtendedWindowStyle = ExtendedStyles,
                UsesPerPixelOpacity = transparent
            };
            source = new HwndSource(parameters);
            source.RootVisual = content;
            source.AddHook(OnMouseActivate);
            Content = content;
        }

        internal FrameworkElement Content { get; private set; }
        internal IntPtr Handle { get { return source.Handle; } }
        internal bool IsVisible { get; private set; }

        internal void AddHook(HwndSourceHook hook) { source.AddHook(hook); }

        internal void Show()
        {
            IsVisible = SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, ShowWithoutMovingOrActivating);
        }

        internal void Hide()
        {
            IsVisible = false;
            ShowWindow(Handle, 0);
        }

        public void Dispose() { source.Dispose(); }

        private static IntPtr OnMouseActivate(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != 0x0021) // WM_MOUSEACTIVATE
                return IntPtr.Zero;
            handled = true;
            return new IntPtr(3); // MA_NOACTIVATE
        }

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hwnd, int command);
    }
}
