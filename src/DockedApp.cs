using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SideNotes
{
    internal sealed class DockedApp : IDisposable
    {
        private const int HotkeyId = 1;
        private const int HotkeyMessage = 0x0312;
        private const int SettingChangeMessage = 0x001A;
        private const int SetWorkArea = 0x002F;
        private const uint HotkeyModifiers = 0x4003; // MOD_NOREPEAT | MOD_CONTROL | MOD_ALT
        private const uint KeyJ = 0x4A;

        private enum Surface
        {
            Panel,
            Trigger,
            Peek
        }

        private readonly Application app;
        private readonly Panel panel;
        private readonly PassiveWindow edge;
        private readonly Button reveal;
        private readonly IntPtr edgeHandle;
        private readonly bool hotkeyAvailable;
        private readonly Forms.NotifyIcon tray;
        private readonly Forms.ContextMenuStrip trayMenu;
        private readonly Icon trayIcon;
        private readonly DispatcherTimer revealTimer;
        private readonly DispatcherTimer hideTimer;
        private QuickPeek peek;
        private double peekHeight;
        private string screenName;
        private bool exiting;

        internal DockedApp(Application app, Panel panel, bool recovered)
        {
            this.app = app;
            this.panel = panel;
            reveal = Program.LoadXaml<Button>("EdgeHandle.xaml");
            edge = new PassiveWindow("侧签屏幕边缘", reveal, true);
            edgeHandle = edge.Handle;
            edge.AddHook(OnWindowMessage);
            Native.UseSystemCorners(new WindowInteropHelper(panel.Window).EnsureHandle());

            revealTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            revealTimer.Tick += delegate
            {
                revealTimer.Stop();
                if (edge.IsVisible && Native.PointerOver(edgeHandle))
                    ShowPeek();
            };
            hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            hideTimer.Tick += delegate
            {
                hideTimer.Stop();
                if (PeekVisible && !Native.PointerOver(peek.Surface.Handle) && !Native.PointerOver(edgeHandle))
                    peek.Surface.Hide();
            };
            reveal.MouseEnter += delegate
            {
                hideTimer.Stop();
                if (!PeekVisible && edge.IsVisible && !panel.Window.IsVisible)
                    revealTimer.Start();
            };
            reveal.MouseLeave += delegate
            {
                revealTimer.Stop();
                ScheduleHide();
            };

            hotkeyAvailable = Native.RegisterHotKey(edgeHandle, HotkeyId, HotkeyModifiers, KeyJ);
            reveal.Click += delegate { ShowPeek(); };

            panel.InitializeStatus(hotkeyAvailable, recovered);
            panel.CollapseRequested += Collapse;
            panel.PlacementChanged += Reposition;
            panel.ExitRequested += Exit;
            panel.Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs args)
            {
                if (!exiting)
                {
                    args.Cancel = true;
                    Collapse();
                }
            };
            SystemEvents.DisplaySettingsChanged += OnDisplayChange;

            trayIcon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            trayMenu = new Forms.ContextMenuStrip();
            trayMenu.Items.Add("展开侧签", null, delegate { OpenOnPointerScreen(); });
            trayMenu.Items.Add("退出侧签", null, delegate { Exit(); });
            tray = new Forms.NotifyIcon { Icon = trayIcon, Text = "侧签 · 命令与文本", ContextMenuStrip = trayMenu, Visible = true };
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs args)
            {
                if (args.Button == Forms.MouseButtons.Left)
                    OpenOnPointerScreen();
            };
        }

        internal void OpenOnPointerScreen()
        {
            Open(Forms.Screen.FromPoint(Forms.Cursor.Position));
        }

        private bool PeekVisible { get { return peek != null && peek.Surface.IsVisible; } }

        private void Open(Forms.Screen screen, bool startNew = false)
        {
            if (exiting || panel.Confirming)
                return;
            screenName = screen.DeviceName;
            StopHoverTimers();
            if (PeekVisible)
                peek.Surface.Hide();
            Place(screen, Surface.Panel);
            panel.Window.Show();
            edge.Hide();
            panel.Window.Activate();
            if (startNew)
                panel.BeginNew();
            else
                panel.FocusInput();
        }

        private void ShowPeek()
        {
            if (exiting || !edge.IsVisible || panel.Window.IsVisible || PeekVisible)
                return;
            StopHoverTimers();
            if (peek == null)
            {
                peek = new QuickPeek(panel.TryCopy);
                Native.UseSystemCorners(peek.Surface.Handle);
                peek.OpenRequested += delegate { Open(CurrentScreen()); };
                peek.NewRequested += delegate { Open(CurrentScreen(), true); };
                peek.Surface.Content.MouseEnter += delegate { hideTimer.Stop(); };
                peek.Surface.Content.MouseLeave += delegate { ScheduleHide(); };
            }
            peekHeight = peek.Prepare(panel.CommonEntries());
            Place(CurrentScreen(), Surface.Peek);
            peek.Surface.Show();
        }

        private void ScheduleHide()
        {
            if (PeekVisible)
            {
                hideTimer.Stop();
                hideTimer.Start();
            }
        }

        private void StopHoverTimers()
        {
            revealTimer.Stop();
            hideTimer.Stop();
        }

        private void Collapse()
        {
            if (exiting || panel.Confirming || !panel.Window.IsVisible)
                return;
            panel.CloseSettings(false);
            panel.StopTransientStatus();
            reveal.Tag = panel.Position.ToString();
            Place(CurrentScreen(), Surface.Trigger);
            panel.Window.Hide();
            edge.Show();
        }

        private void Exit()
        {
            if (exiting || panel.Confirming)
                return;
            if (panel.HasDraft)
            {
                Open(CurrentScreen());
                panel.ConfirmExit(Shutdown);
            }
            else
                Shutdown();
        }

        private void Shutdown()
        {
            exiting = true;
            StopHoverTimers();
            if (PeekVisible)
                peek.Surface.Hide();
            edge.Hide();
            panel.FlushUsage();
            tray.Visible = false;
            app.Shutdown();
        }

        private void Reposition()
        {
            if (exiting)
                return;
            Forms.Screen screen = CurrentScreen();
            screenName = screen.DeviceName;
            reveal.Tag = panel.Position.ToString();
            if (panel.Window.IsVisible)
                Place(screen, Surface.Panel);
            if (edge.IsVisible)
                Place(screen, Surface.Trigger);
            if (PeekVisible)
                Place(screen, Surface.Peek);
        }

        private void OnDisplayChange(object sender, EventArgs args)
        {
            app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Reposition));
        }

        private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == HotkeyMessage && wParam.ToInt32() == HotkeyId)
            {
                handled = true;
                if (panel.Window.IsVisible)
                    Collapse();
                else
                    OpenOnPointerScreen();
            }
            else if (message == SettingChangeMessage && wParam.ToInt64() == SetWorkArea)
                OnDisplayChange(this, EventArgs.Empty);
            return IntPtr.Zero;
        }

        private Forms.Screen CurrentScreen()
        {
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
                if (screen.DeviceName == screenName)
                    return screen;
            return Forms.Screen.FromPoint(Forms.Cursor.Position);
        }

        private void Place(Forms.Screen screen, Surface surface)
        {
            Rectangle area = screen.WorkingArea;
            IntPtr handle;
            if (surface == Surface.Trigger)
                handle = edgeHandle;
            else if (surface == Surface.Peek)
                handle = peek.Surface.Handle;
            else
                handle = new WindowInteropHelper(panel.Window).Handle;
            if (Forms.Screen.FromHandle(handle).DeviceName != screen.DeviceName)
                Native.Move(handle, area.Left + area.Width / 2, area.Top + area.Height / 2);

            double scale = Native.WindowScale(handle);
            DockPosition position = panel.Position;
            bool top = position == DockPosition.Top;
            int inset = surface == Surface.Trigger ? 0 : (int)Math.Round(10 * scale);
            double logicalWidth;
            double logicalHeight;
            switch (surface)
            {
                case Surface.Trigger:
                    logicalWidth = top ? 144 : 32;
                    logicalHeight = top ? 32 : 112;
                    break;
                case Surface.Peek:
                    logicalWidth = top ? 348 : 320;
                    logicalHeight = peekHeight;
                    break;
                default:
                    logicalWidth = top ? 520 : 374;
                    logicalHeight = 760;
                    break;
            }

            int width = Math.Max(1, Math.Min((int)Math.Round(logicalWidth * scale), area.Width - 2 * inset));
            int height = Math.Max(1, Math.Min((int)Math.Round(logicalHeight * scale), area.Height - 2 * inset));
            int x = top ? area.Left + (area.Width - width) / 2 :
                (position == DockPosition.Left ? area.Left + inset : area.Right - width - inset);
            int y = area.Top + inset;
            if (!top && surface != Surface.Panel)
                y = Math.Min(area.Bottom - height - inset, Math.Max(y, area.Top + (int)(area.Height * 0.42) - height / 2));

            if (surface == Surface.Panel)
            {
                panel.Window.Width = width / scale;
                panel.Window.Height = height / scale;
            }
            Native.Place(handle, x, y, width, height);
        }

        public void Dispose()
        {
            exiting = true;
            StopHoverTimers();
            panel.FlushUsage();
            SystemEvents.DisplaySettingsChanged -= OnDisplayChange;
            if (hotkeyAvailable)
                Native.UnregisterHotKey(edgeHandle, HotkeyId);
            if (peek != null)
                peek.Surface.Dispose();
            edge.Dispose();
            tray.Dispose();
            trayMenu.Dispose();
            if (trayIcon != null)
                trayIcon.Dispose();
        }

        private static class Native
        {
            private const uint NoSize = 0x0001;
            private const uint NoZOrder = 0x0004;
            private const uint NoActivate = 0x0010;

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);

            [DllImport("user32.dll")]
            private static extern uint GetDpiForWindow(IntPtr hwnd);

            [DllImport("user32.dll")]
            private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

            [DllImport("user32.dll")]
            private static extern bool GetWindowRect(IntPtr hwnd, out WindowRectangle rectangle);

            [DllImport("dwmapi.dll")]
            private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

            [StructLayout(LayoutKind.Sequential)]
            private struct WindowRectangle
            {
                internal int Left;
                internal int Top;
                internal int Right;
                internal int Bottom;
            }

            internal static void UseSystemCorners(IntPtr handle)
            {
                const int cornerAttribute = 33;
                int rounded = 2;
                DwmSetWindowAttribute(handle, cornerAttribute, ref rounded, sizeof(int));
            }

            internal static bool PointerOver(IntPtr handle)
            {
                WindowRectangle bounds;
                if (!GetWindowRect(handle, out bounds))
                    return false;
                System.Drawing.Point pointer = Forms.Cursor.Position;
                return pointer.X >= bounds.Left && pointer.X < bounds.Right && pointer.Y >= bounds.Top && pointer.Y < bounds.Bottom;
            }

            internal static double WindowScale(IntPtr handle)
            {
                try
                {
                    uint dpi = GetDpiForWindow(handle);
                    if (dpi != 0)
                        return dpi / 96.0;
                }
                catch (EntryPointNotFoundException) { }

                HwndSource window = HwndSource.FromHwnd(handle);
                return window.CompositionTarget.TransformToDevice.M11;
            }

            internal static void Move(IntPtr handle, int x, int y)
            {
                SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, NoActivate | NoZOrder | NoSize);
            }

            internal static void Place(IntPtr handle, int x, int y, int width, int height)
            {
                SetWindowPos(handle, IntPtr.Zero, x, y, width, height, NoActivate | NoZOrder);
            }
        }
    }
}
