using System;
using System.Drawing; // System.Drawing.Common
using System.Threading;
using System.Threading.Tasks;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using Device = SharpDX.Direct3D11.Device;

namespace GameBarOCR.Backend
{
    public class ScreenCaptureService : IDisposable
    {
        private GraphicsCaptureItem? _captureItem;
        private Direct3D11CaptureFramePool? _framePool;
        private GraphicsCaptureSession? _session;
        private Rectangle _targetRegion; // 欲裁切的區域 (相對於被擷取視窗的左上角)

        // SharpDX D3D11 Device
        private SharpDX.Direct3D11.Device? _d3dDevice;
        private IDirect3DDevice? _winrtDevice;
        
        // 用來讀取記憶體的暫存 Texture
        private SharpDX.Direct3D11.Texture2D? _stagingTexture;

        public event Action<Bitmap>? OnRegionCaptured;

        public void UpdateRegion(Rectangle newRegion)
        {
            _targetRegion = newRegion;
        }

        // ComImport For SharpDX & WinRT Interop
        [ComImport]
        [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [ComVisible(true)]
        interface IDirect3DDxgiInterfaceAccess
        {
            IntPtr GetInterface([In] ref Guid iid);
        }

        [DllImport("d3d11.dll", EntryPoint = "CreateDirect3D11DeviceFromDXGIDevice", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true, CallingConvention = CallingConvention.StdCall)]
        static extern uint CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

        public void StartCapture(GraphicsCaptureItem item, Rectangle region)
        {
            _targetRegion = region;
            _captureItem = item;

            // 建立 SharpDX D3D11 Device (加上 BgraSupport 讓 Win2D/D2D 相容)
            _d3dDevice = new SharpDX.Direct3D11.Device(
                SharpDX.Direct3D.DriverType.Hardware, 
                DeviceCreationFlags.BgraSupport);
                
            _winrtDevice = CreateWinRTDeviceFromDXGI(_d3dDevice);

            // 建立 FramePool 接收影像 (Bgra8, 容量2, 尺寸)
            // 在 Console App 中必須使用 CreateFreeThreaded，否則事件不會觸發 (因為沒有 Message Loop)
            _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                _winrtDevice,
                Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized,
                2,
                item.Size);

            _framePool.FrameArrived += FramePool_FrameArrived;
            
            _session = _framePool.CreateCaptureSession(item);
            _session.IsCursorCaptureEnabled = false; // 不錄製滑鼠
            _session.StartCapture();
        }

        private void FramePool_FrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            try
            {
                using (var frame = sender.TryGetNextFrame())
                {
                    if (frame == null) return;

                    var surface = frame.Surface;
                    
                    // 在 .NET 8 取出 COM 介面
                    var unk = WinRT.MarshalInspectable<Windows.Graphics.DirectX.Direct3D11.IDirect3DSurface>.FromManaged(surface);
                    var access = (IDirect3DDxgiInterfaceAccess)Marshal.GetObjectForIUnknown(unk);
                    Marshal.Release(unk);

                    var guid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c"); // ID3D11Resource
                    var ptr = access.GetInterface(ref guid);
                    using (var surfaceTexture = new SharpDX.Direct3D11.Texture2D(ptr))
                    {
                        EnsureStagingTexture(surfaceTexture.Description.Width, surfaceTexture.Description.Height);
                        _d3dDevice!.ImmediateContext.CopyResource(surfaceTexture, _stagingTexture);
                    }
                    
                    // 將指定區域轉出成 C# System.Drawing.Bitmap
                    Bitmap? croppedBitmap = ProcessStagingTextureToBitmap(_targetRegion);
                    
                    if (croppedBitmap != null)
                    {
                        OnRegionCaptured?.Invoke(croppedBitmap);
                    }
                    else
                    {
                        Console.WriteLine("[CaptureError] 無法產生截圖，可能是裁切範圍超出螢幕或無效。");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CaptureError] FrameArrived 發生例外狀況: {ex.Message}");
            }
        }

        private void EnsureStagingTexture(int width, int height)
        {
            if (_stagingTexture != null)
            {
                if (_stagingTexture.Description.Width == width && _stagingTexture.Description.Height == height)
                    return; // 尺寸相符，不需重建
                
                _stagingTexture.Dispose();
            }

            var desc = new Texture2DDescription
            {
                Width = width,
                Height = height,
                Format = SharpDX.DXGI.Format.B8G8R8A8_UNorm,
                MipLevels = 1,
                ArraySize = 1,
                SampleDescription = new SharpDX.DXGI.SampleDescription(1, 0),
                BindFlags = BindFlags.None,
                CpuAccessFlags = CpuAccessFlags.Read, // 允許 CPU 讀取
                Usage = ResourceUsage.Staging,
                OptionFlags = ResourceOptionFlags.None
            };
            _stagingTexture = new SharpDX.Direct3D11.Texture2D(_d3dDevice, desc);
        }

        private Bitmap? ProcessStagingTextureToBitmap(Rectangle cropRegion)
        {
            if (_stagingTexture == null) return null;

            // Map the resource (取得記憶體指標)
            var mapSource = _d3dDevice!.ImmediateContext.MapSubresource(_stagingTexture, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
            
            try
            {
                // 對於 Bgra8 格式，每像素 4 byte
                int bpp = 4;
                
                // 檢查裁切範圍是否超出截圖，若超出則縮小裁切範圍
                var actualRegion = Rectangle.Intersect(cropRegion, new Rectangle(0, 0, _stagingTexture.Description.Width, _stagingTexture.Description.Height));
                if (actualRegion.Width <= 0 || actualRegion.Height <= 0)
                {
                    Console.WriteLine($"[錯誤] 範圍無效。Crop={cropRegion}, Staging={_stagingTexture.Description.Width}x{_stagingTexture.Description.Height}");
                    return null;
                }

                var bitmap = new Bitmap(actualRegion.Width, actualRegion.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                
                // 鎖定 Bitmap 到記憶體
                var bmpData = bitmap.LockBits(new Rectangle(0, 0, actualRegion.Width, actualRegion.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bitmap.PixelFormat);

                try
                {
                    // 逐行複製處理
                    for (int y = 0; y < actualRegion.Height; y++)
                    {
                        // Staging Texture 上的來源位置 (RowPitch 可能大於 width * bpp)
                        IntPtr sourcePointer = IntPtr.Add(mapSource.DataPointer, (actualRegion.Y + y) * mapSource.RowPitch + actualRegion.X * bpp);
                        
                        // Bitmap 上的目的位置
                        IntPtr destPointer = IntPtr.Add(bmpData.Scan0, y * bmpData.Stride);

                        // 每次複製一行 (actualRegion.Width * 4 bytes)
                        MemoryHelpers.CopyMemory(destPointer, sourcePointer, actualRegion.Width * bpp);
                    }
                }
                finally
                {
                    bitmap.UnlockBits(bmpData);
                }

                return bitmap;
            }
            finally
            {
                _d3dDevice.ImmediateContext.UnmapSubresource(_stagingTexture, 0);
            }
        }

        private static IDirect3DDevice CreateWinRTDeviceFromDXGI(SharpDX.Direct3D11.Device d3dDevice)
        {
            using (var dxgiDevice = d3dDevice.QueryInterface<SharpDX.DXGI.Device>())
            {
                uint hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out IntPtr pUnknown);
                if (hr != 0) throw new Exception("CreateDirect3D11DeviceFromDXGIDevice failed!");
                
                var winrtDevice = WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(pUnknown);
                Marshal.Release(pUnknown);
                return winrtDevice;
            }
        }

        public void StopCapture()
        {
            _session?.Dispose();
            _framePool?.Dispose();
            _captureItem = null;
        }

        public void Dispose()
        {
            StopCapture();
            _stagingTexture?.Dispose();
            _d3dDevice?.Dispose();
        }
    }

    public static class MemoryHelpers
    {
        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory", SetLastError = false)]
        public static extern void CopyMemory(IntPtr dest, IntPtr src, int count);
    }
}
