using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace CaptureDemo.Lib
{
    public class WindowCaptureService : IDisposable
    {
        private ID3D11Device? _device;
        private ID3D11DeviceContext? _context;
        private Direct3D11CaptureFramePool? _framePool;
        private GraphicsCaptureSession? _session;
        private GraphicsCaptureItem? _item;

        public event EventHandler<BitmapSource>? FrameArrived;

        public WindowCaptureService()
        {
            InitializeD3D();
        }

        private void InitializeD3D()
        {
            // Create a D3D11 device with BGRA support (for WPF interop)
            var creationFlags = DeviceCreationFlags.BgraSupport;
            D3D11.D3D11CreateDevice(
                null,
                Vortice.Direct3D.DriverType.Hardware,
                creationFlags,
                null,
                out _device,
                out _context);
        }

        [DllImport(
            "d3d11.dll",
            EntryPoint = "CreateDirect3D11DeviceFromDXGIDevice",
            SetLastError = true,
            CharSet = CharSet.Unicode,
            ExactSpelling = true,
            CallingConvention = CallingConvention.StdCall
        )]
        static extern UInt32 CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

        public static IDirect3DDevice CreateDirect3DDevice(ID3D11Device d3dDevice)
        {
            IDirect3DDevice device = null;

            // Query for a DXGI device (use the highest version you need; Device3 was used previously)
            using (var dxgiDevice = d3dDevice.QueryInterface<IDXGIDevice>())
            {
                uint hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out IntPtr pUnknown);
                if (hr == 0)
                {
                    device = MarshalInspectable<IDirect3DDevice>.FromAbi(pUnknown);
                    Marshal.Release(pUnknown);
                }
            }

            return device;
        }

        public async Task<bool> PickAndStartCaptureAsync()
        {
            var picker = new GraphicsCapturePicker();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(System.Windows.Application.Current.MainWindow).Handle;
            WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);

            _item = await picker.PickSingleItemAsync();
            if (_item == null)
                return false;

            StartCaptureInternal(_item);
            return true;
        }

        public void StartCaptureFromItem(GraphicsCaptureItem item)
        {
            _item = item;
            StartCaptureInternal(item);
        }

        private void StartCaptureInternal(GraphicsCaptureItem item)
        {
            StopCapture(); // stop previous

            var size = item.Size;
            var winrtDevice = CreateDirect3DDevice(_device!);

            _framePool = Direct3D11CaptureFramePool.Create(
                winrtDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                2,
                size);

            _session = _framePool.CreateCaptureSession(item);

            _framePool.FrameArrived += OnFrameArrived;
            _session.StartCapture();
        }

        private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            using var frame = sender.TryGetNextFrame();
            if (frame == null)
                return;

            var contentSize = frame.ContentSize; // ✅ use actual rendered size
            var surface = frame.Surface;
            using var texture = Direct3D11Helper.GetTextureFromDirect3DSurface(surface);
            var bmp = ConvertToBitmapSource(texture, contentSize.Width, contentSize.Height);
            FrameArrived?.Invoke(this, bmp);
        }

        private BitmapSource ConvertToBitmapSource(ID3D11Texture2D texture, int width, int height)
        {
            var desc = texture.Description;
            desc.Usage = ResourceUsage.Staging;
            desc.BindFlags = BindFlags.None;
            desc.CPUAccessFlags = CpuAccessFlags.Read;
            desc.MiscFlags = ResourceOptionFlags.None;

            using var staging = _device!.CreateTexture2D(desc);
            _context!.CopyResource(staging, texture);

            var dataBox = _context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            var stride = dataBox.RowPitch; // ✅ real GPU stride

            // ✅ Get current window DPI (prevents scaling blur)
            var dpi = VisualTreeHelper.GetDpi(Application.Current.MainWindow);

            var bmp = BitmapSource.Create(
                width, height,
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, // ✅ DPI-aware
                System.Windows.Media.PixelFormats.Bgra32,
                null,
                dataBox.DataPointer,
                (int)(height * stride),
                (int)stride);

            _context.Unmap(staging, 0);
            bmp.Freeze(); // ✅ Safe for cross-thread WPF update
            return bmp;
        }

        public void StopCapture()
        {
            _session?.Dispose();
            _framePool?.Dispose();
            _session = null;
            _framePool = null;
        }

        public void Dispose()
        {
            StopCapture();
            _device?.Dispose();
            _context?.Dispose();
        }
    }

    internal static class Direct3D11Helper
    {
        [ComImport]
        [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [ComVisible(true)]
        interface IDirect3DDxgiInterfaceAccess
        {
            IntPtr GetInterface([In] ref Guid iid);
        };

        // Wrap a WinRT IDirect3DSurface as a Vortice ID3D11Texture2D.
        // The returned texture is a lightweight COM wrapper over the same native object.
        // Caller must Dispose() it when finished; disposing does NOT invalidate the original WinRT surface.
        public static ID3D11Texture2D GetTextureFromDirect3DSurface(IDirect3DSurface surface)
        {
            var access = surface.As<IDirect3DDxgiInterfaceAccess>();
            IntPtr nativePtr = access.GetInterface(typeof(ID3D11Texture2D).GUID);

            // Vortice wrapper. Constructor does not create a new texture; it wraps existing COM pointer.
            // (If you later need to verify it is a Texture2D you can QueryInterface again or inspect its Description.)
            return new ID3D11Texture2D(nativePtr);
        }
    }
}
