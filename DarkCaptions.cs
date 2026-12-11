using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Cocorico
{
    sealed class DarkCaptions : IDisposable
    {
        const uint ObjectShow = 0x8002;
        const int WindowStyle = -16;
        const int Caption = 0x00C00000, Child = 0x40000000;
        readonly EventCallback callback;
        readonly IntPtr hook;

        public DarkCaptions()
        {
            // Solo los diálogos nativos del hilo de interfaz de Cocorico.
            callback = OnShow;
            hook = SetWinEventHook(ObjectShow, ObjectShow, IntPtr.Zero, callback, GetCurrentProcessId(), GetCurrentThreadId(), 0);
        }

        public static void Attach(Window window)
        {
            window.SourceInitialized += (sender, args) => Apply(new WindowInteropHelper(window).Handle);
        }

        void OnShow(IntPtr handle, uint type, IntPtr window, int objectId, int childId, uint thread, uint time)
        {
            if (window == IntPtr.Zero || objectId != 0 || childId != 0) return;
            int style = GetWindowLong(window, WindowStyle);
            if ((style & Caption) == Caption && (style & Child) == 0) Apply(window);
        }

        static void Apply(IntPtr window)
        {
            if (SystemParameters.HighContrast) return;
            const int immersive = 20, previousImmersive = 19, captionColor = 35, textColor = 36;
            int enabled = 1;
            if (DwmSetWindowAttribute(window, immersive, ref enabled, sizeof(int)) < 0)
                DwmSetWindowAttribute(window, previousImmersive, ref enabled, sizeof(int));
            int background = 0x1A1717, foreground = 0xF6F3F4;
            DwmSetWindowAttribute(window, captionColor, ref background, sizeof(int));
            DwmSetWindowAttribute(window, textColor, ref foreground, sizeof(int));
        }

        public void Dispose()
        {
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            GC.KeepAlive(callback);
        }

        delegate void EventCallback(IntPtr handle, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("user32.dll")]
        static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, EventCallback handler, uint process, uint thread, uint flags);
        [DllImport("user32.dll")]
        static extern bool UnhookWinEvent(IntPtr handle);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")]
        static extern uint GetCurrentProcessId();
    }
}

