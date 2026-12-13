using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using OpenCvSharp;

namespace Unsat;

public sealed class Capture(nint hwnd) : IDisposable
{
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter, int type, nint software, int flags,
        nint levels, int count, int sdk, out nint device, out int level, out nint context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint result);

    GraphicsCaptureItem? target;
    IDirect3DDevice? device;
    public string Name => target?.DisplayName ?? "Окно не выбрано";
    public async Task Pick()
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("Windows Graphics Capture недоступен");
        var picker = new GraphicsCapturePicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        var item = await picker.PickSingleItemAsync();
        if (item != null) target = item;
    }
    static IDirect3DDevice CreateDevice()
    {
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 1, 0, 32, 0, 0, 7, out var d, out _, out var context));
        nint dxgi = 0, result = 0;
        try
        {
            Guid iid = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out result));
            return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(result);
        }
        finally
        {
            if (result != 0) Marshal.Release(result);
            if (dxgi != 0) Marshal.Release(dxgi);
            Marshal.Release(context); Marshal.Release(d);
        }
    }
    public Task<Mat> Shot() => Shot(target ?? throw new InvalidOperationException("Выберите окно в настройках"));
    public async Task<Mat> Shot(GraphicsCaptureItem item)
    {
        device ??= CreateDevice();
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived += (_, _) => ready.TrySetResult();
        session.StartCapture();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(4));
        using var frame = pool.TryGetNextFrame() ?? throw new InvalidOperationException("Нет кадра");
        using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
        if (bitmap.PixelWidth != frame.ContentSize.Width || bitmap.PixelHeight != frame.ContentSize.Height)
            throw new InvalidOperationException("Размер окна изменился. Повторите захват.");
        var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyToBuffer(bytes.AsBuffer());
        using var raw = Mat.FromPixelData(bitmap.PixelHeight, bitmap.PixelWidth, MatType.CV_8UC4, bytes);
        return raw.CvtColor(ColorConversionCodes.BGRA2BGR);
    }
    public void Dispose()
    {
        device?.Dispose();
    }
}
