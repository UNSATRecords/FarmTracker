using System.Runtime.InteropServices;
using Windows.Graphics.Capture;

namespace Unsat;

public sealed record Display(string Id, string Label, bool Primary, nint Handle)
{
    public override string ToString() => Label;
}

public static class Displays
{
    delegate bool MonitorCallback(nint monitor,nint dc,nint rect,nint context);
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct MonitorInfo
    {
        public int Size,Left,Top,Right,Bottom,WorkLeft,WorkTop,WorkRight,WorkBottom,Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
    }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Device
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Path;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint dc,nint clip,MonitorCallback callback,nint context);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevices(string name,int index,ref Device device,int flags);

    public static Display[] List()
    {
        List<Display> displays=[];
        EnumDisplayMonitors(0,0,(handle,_,_,_)=>
        {
            var info=new MonitorInfo { Size=Marshal.SizeOf<MonitorInfo>() };
            if(!GetMonitorInfo(handle,ref info)) return true;
            var device=new Device { Size=Marshal.SizeOf<Device>() };
            // Device interface paths survive DISPLAY1 / DISPLAY2 renumbering.
            bool identified=EnumDisplayDevices(info.Name,0,ref device,1) && !string.IsNullOrEmpty(device.Path);
            string id=identified ? device.Path : $"session:{info.Name}:{handle}";
            string name=info.Name.Replace(@"\\.\DISPLAY","Display ",StringComparison.OrdinalIgnoreCase);
            bool primary=(info.Flags & 1)!=0;
            displays.Add(new(id,primary ? name+"  ·  основной" : name,primary,handle));
            return true;
        },0);
        return displays.OrderBy(d=>d.Label,StringComparer.Ordinal).ToArray();
    }

}

public static class CaptureItem
{
    [DllImport("combase.dll",CharSet=CharSet.Unicode)] static extern int WindowsCreateString(string text,int length,out nint value);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(nint text);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(nint name,in Guid iid,out nint factory);
    delegate int CreateItem(nint self,nint handle,in Guid iid,out nint result);

    public static GraphicsCaptureItem ForMonitor(Display screen) => Create(screen.Handle,4);
    public static GraphicsCaptureItem ForWindow(nint hwnd) => Create(hwnd,3);

    // IGraphicsCaptureItemInterop: IUnknown followed by CreateForWindow and CreateForMonitor.
    static GraphicsCaptureItem Create(nint handle,int slot)
    {
        if(!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("Windows Graphics Capture недоступен");
        const string name="Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(name,name.Length,out var text));
        nint factory=0,item=0;
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text,new Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356"),out factory));
            var create=Marshal.GetDelegateForFunctionPointer<CreateItem>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory),slot*IntPtr.Size));
            Marshal.ThrowExceptionForHR(create(factory,handle,new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760"),out item));
            return GraphicsCaptureItem.FromAbi(item);
        }
        finally
        {
            if(item!=0)Marshal.Release(item);
            if(factory!=0)Marshal.Release(factory);
            WindowsDeleteString(text);
        }
    }
}
