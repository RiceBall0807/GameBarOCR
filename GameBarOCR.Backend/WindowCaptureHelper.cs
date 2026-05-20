using System;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;

namespace GameBarOCR.Backend
{
    public static class WindowCaptureHelper
    {
        [ComImport]
        [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [ComVisible(true)]
        interface IGraphicsCaptureItemInterop
        {
            IntPtr CreateForWindow([In] IntPtr window, [In] ref Guid iid);
            IntPtr CreateForMonitor([In] IntPtr monitor, [In] ref Guid iid);
        }

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
        public static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

        [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
        public static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("combase.dll", PreserveSig = true)]
        public static extern int RoGetActivationFactory(
            IntPtr activatableClassId,
            ref Guid iid,
            out IntPtr factory);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        public const uint MONITOR_DEFAULTTOPRIMARY = 1;

        public static IntPtr GetPrimaryMonitorHandle()
        {
            return MonitorFromWindow(IntPtr.Zero, MONITOR_DEFAULTTOPRIMARY);
        }

        public static GraphicsCaptureItem CreateItemForMonitor(IntPtr hmon)
        {
            Guid interopGuid = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
            string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
            WindowsCreateString(className, className.Length, out IntPtr hstring);
            
            int hr = RoGetActivationFactory(hstring, ref interopGuid, out IntPtr factoryPtr);
            WindowsDeleteString(hstring);
            
            if (hr != 0) throw new Exception("Failed to get activation factory");

            var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factoryPtr);
            var itemGuid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");

            IntPtr itemPtr = interop.CreateForMonitor(hmon, ref itemGuid);

            return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPtr);
        }

        // 取得指定視窗的 GraphicsCaptureItem
        public static GraphicsCaptureItem CreateItemForWindow(IntPtr hwnd)
        {
            Guid interopGuid = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"); // IGraphicsCaptureItemInterop
            string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
            WindowsCreateString(className, className.Length, out IntPtr hstring);
            
            int hr = RoGetActivationFactory(hstring, ref interopGuid, out IntPtr factoryPtr);
            WindowsDeleteString(hstring);
            
            if (hr != 0) throw new Exception("Failed to get activation factory");

            var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factoryPtr);
            var itemGuid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"); // IGraphicsCaptureItem
            
            IntPtr itemPtr = interop.CreateForWindow(hwnd, ref itemGuid);
            
            // In .NET 5+ with CsWinRT, we can use MarshalInterface<GraphicsCaptureItem> or simply use dynamic cast from object
            // Let's use WinRT's generic cast
            return WinRT.MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPtr);
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
            
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }
    }
}
