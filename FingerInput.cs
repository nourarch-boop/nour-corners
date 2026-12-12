using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Listen only to the touchscreen collection, never the touchpad, keyboard or pen.
internal sealed class FingerInput : NativeWindow, IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Registration { public ushort page,usage; public uint flags; public IntPtr target; }
    [StructLayout(LayoutKind.Sequential)] struct Device { public IntPtr handle; public uint type; }
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterRawInputDevices(ref Registration r,uint count,int size);
    [DllImport("user32.dll")] static extern uint GetRawInputDeviceList([Out] Device[] list,ref uint count,int size);
    [DllImport("user32.dll")] static extern uint GetRawInputDeviceInfo(IntPtr device,uint cmd,[Out] byte[] data,ref uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr raw,uint cmd,[Out] byte[] data,ref uint size,int header);
    [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type,[Out] byte[] caps,ref ushort count,byte[] prep);
    [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type,ushort page,ushort link,ushort usage,out uint value,byte[] prep,byte[] report,int size);
    [DllImport("hid.dll")] static extern int HidP_GetUsages(int type,ushort page,ushort link,[Out] ushort[] usages,ref uint count,byte[] prep,byte[] report,int size);
    const int OK=0x110000;
    byte[] descriptor;
    ushort finger;
    int xmax,ymax,id;
    IntPtr source;
    bool down;
    Point last;
    int lastTick;
    readonly Action<bool,Point,uint> contact;
    readonly ushort[] buttons=new ushort[32];
    public FingerInput(Action<bool,Point,uint> callback)
    {
        contact=callback;
        CreateHandle(new CreateParams{Parent=new IntPtr(-3)});
        Registration r=new Registration{page=13,usage=4,flags=0x100,target=Handle};
        if(!RegisterRawInputDevices(ref r,1,Marshal.SizeOf(typeof(Registration))))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    public void Dispose(){DestroyHandle();}
    public string Probe()
    {
        uint n=0; int s=Marshal.SizeOf(typeof(Device));
        GetRawInputDeviceList(null,ref n,s);
        Device[] list=new Device[n]; GetRawInputDeviceList(list,ref n,s);
        foreach(Device d in list) if(d.type==2 && Load(d.handle))
            return "Registered touchscreen, report "+id+", finger "+finger+", range "+xmax+" x "+ymax;
        throw new Exception("No touchscreen report found");
    }
    bool Load(IntPtr device)
    {
        uint size=0;
        GetRawInputDeviceInfo(device,0x20000005,null,ref size);
        if(size==0 || size>1048576) return false;
        byte[] prep=new byte[size];
        if(GetRawInputDeviceInfo(device,0x20000005,prep,ref size)!=size) return false;
        byte[] info=new byte[64];
        if(HidP_GetCaps(prep,info)!=OK || BitConverter.ToUInt16(info,0)!=4 || BitConverter.ToUInt16(info,2)!=13) return false;
        ushort n=BitConverter.ToUInt16(info,48);
        byte[] caps=new byte[72*n];
        if(HidP_GetValueCaps(0,caps,ref n,prep)!=OK) return false;
        int x=0,y=0;
        for(int i=0;i<n*72;i+=72)
        {
            if(BitConverter.ToUInt16(caps,i)!=1) continue;
            ushort link=BitConverter.ToUInt16(caps,i+6);
            int u=BitConverter.ToUInt16(caps,i+56);
            if(u==48 && x==0){finger=link; id=caps[i+2]; x=BitConverter.ToInt32(caps,i+44);}
            if(link==finger && (u==49 || (u==48 && caps[i+12]!=0 && BitConverter.ToUInt16(caps,i+58)>=49)))
                y=BitConverter.ToInt32(caps,i+44);
        }
        if(x<=0 || y<=0) return false;
        xmax=x; ymax=y; descriptor=prep; source=device; down=false;
        return true;
    }
    [DllImport("hid.dll")] static extern int HidP_GetCaps(byte[] prep,[Out] byte[] info);
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0xff)
        {
            try { Read(m.LParam); }
            catch(Exception ex){down=false; NourCorners.Log(ex);}
        }
        base.WndProc(ref m);
    }
    void Read(IntPtr raw)
    {
        int header=8+2*IntPtr.Size;
        uint size=0;
        GetRawInputData(raw,0x10000003,null,ref size,header);
        if(size<header+9 || size>65536) return;
        byte[] data=new byte[size];
        if(GetRawInputData(raw,0x10000003,data,ref size,header)!=size || BitConverter.ToInt32(data,0)!=2) return;
        IntPtr device=IntPtr.Size==8 ? new IntPtr(BitConverter.ToInt64(data,8)) : new IntPtr(BitConverter.ToInt32(data,8));
        if((descriptor==null || source!=device) && !Load(device)) return;
        int length=BitConverter.ToInt32(data,header), count=BitConverter.ToInt32(data,header+4);
        if(length<=0 || count>(data.Length-header-8)/length) return;
        byte[] report=new byte[length];
        for(int i=0;i<count;i++)
        {
            Buffer.BlockCopy(data,header+8+i*length,report,0,length);
            if(report[0]!=id) continue;
            uint n=(uint)buttons.Length;
            if(HidP_GetUsages(0,13,finger,buttons,ref n,descriptor,report,length)!=OK) continue;
            bool tip=Array.IndexOf(buttons,(ushort)0x42,0,(int)n)>=0;
            int now=Environment.TickCount;
            if(tip)
            {
                uint x,y;
                if(HidP_GetUsageValue(0,1,finger,48,out x,descriptor,report,length)!=OK ||
                   HidP_GetUsageValue(0,1,finger,49,out y,descriptor,report,length)!=OK) continue;
                Rectangle b=Screen.PrimaryScreen.Bounds;
                last=new Point(b.Left+(int)((long)x*(b.Width-1)/xmax),b.Top+(int)((long)y*(b.Height-1)/ymax));
                if(!down || unchecked(now-lastTick)>300) contact(true,last,unchecked((uint)now));
                lastTick=now;
            }
            else if(down) contact(false,last,unchecked((uint)now));
            down=tip;
        }
    }
}
