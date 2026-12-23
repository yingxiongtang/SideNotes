using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace SideNotes
{
    internal static class ClipboardText
    {
        private const uint UnicodeText = 13;
        private const uint MoveableMemory = 0x0002;

        internal static bool TryCopy(IntPtr owner, string text)
        {
            char[] characters = (text + '\0').ToCharArray();
            IntPtr memory = GlobalAlloc(MoveableMemory, new UIntPtr((ulong)characters.Length * sizeof(char)));
            if (memory == IntPtr.Zero)
                return false;

            try
            {
                IntPtr address = GlobalLock(memory);
                if (address == IntPtr.Zero)
                    return false;
                try { Marshal.Copy(characters, 0, address, characters.Length); }
                finally { GlobalUnlock(memory); }

                if (!OpenWithRetry(owner))
                    return false;
                try
                {
                    if (!EmptyClipboard() || SetClipboardData(UnicodeText, memory) == IntPtr.Zero)
                        return false;

                    // Windows owns the memory after SetClipboardData succeeds.
                    memory = IntPtr.Zero;
                    return true;
                }
                finally { CloseClipboard(); }
            }
            finally
            {
                if (memory != IntPtr.Zero)
                    GlobalFree(memory);
            }
        }

        private static bool OpenWithRetry(IntPtr owner)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (OpenClipboard(owner))
                    return true;
                Thread.Sleep(25);
            }
            return false;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr memory);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr memory);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalFree(IntPtr memory);

        [DllImport("user32.dll")]
        private static extern bool OpenClipboard(IntPtr owner);

        [DllImport("user32.dll")]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll")]
        private static extern IntPtr SetClipboardData(uint format, IntPtr memory);

        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();
    }
}
