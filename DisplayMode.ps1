param([switch]$Apply,[switch]$Primary,[switch]$Scale,[int]$Width=2560,[int]$Height=1600,[int]$Refresh=120)
$ErrorActionPreference='Stop'
if($Width -lt 640 -or $Width -gt 7680 -or $Height -lt 360 -or $Height -gt 4320 -or $Refresh -lt 30 -or $Refresh -gt 240){throw 'Display mode outside supported limits.'}
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class VddDisplayMode {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Display {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Mode {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Device;
        public short Spec,Driver,Size,Extra;
        public uint Fields;
        public int X,Y;
        public uint Orientation,FixedOutput;
        public short Color,Duplex,YResolution,TTOption,Collate;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Form;
        public ushort LogPixels;
        public uint Bits,Width,Height,Flags,Hz,ICMMethod,ICMIntent,Media,Dither,Reserved1,Reserved2,PanningW,PanningH;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string parent,uint index,ref Display display,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string name,int index,ref Mode mode);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string name,ref Mode mode,IntPtr window,uint flags,IntPtr param);
    [DllImport("user32.dll",EntryPoint="ChangeDisplaySettingsExW")]
    private static extern int Commit(IntPtr dev,IntPtr mode,IntPtr window,uint flags,IntPtr param);
    private static Display NewDisplay() { return new Display { Size=Marshal.SizeOf(typeof(Display)) }; }
    private static Mode NewMode() { return new Mode { Size=(short)Marshal.SizeOf(typeof(Mode)) }; }
    public static void Run(bool apply,bool primary,int width,int height,int refresh) {
        string target=null;
        for(uint i=0;;i++) {
            Display adapter=NewDisplay();
            if(!EnumDisplayDevices(null,i,ref adapter,0)) break;
            for(uint j=0;;j++) {
                Display monitor=NewDisplay();
                if(!EnumDisplayDevices(adapter.Name,j,ref monitor,0)) break;
                if((adapter.Flags&1)!=0 && monitor.Id != null && monitor.Id.Contains("MTT1337")) target=adapter.Name;
            }
        }
        if(target==null) throw new InvalidOperationException("Active virtual monitor not found.");
        Mode current=NewMode();
        if(!EnumDisplaySettings(target,-1,ref current)) throw new InvalidOperationException("Could not read virtual display mode.");
        Console.WriteLine("{0} is {1}x{2} at {3} Hz",target,current.Width,current.Height,current.Hz);
        int[] required=apply ? new int[]{refresh} : new int[]{60,120,165,175};
        foreach(int hz in required) {
            Mode test=current;
            test.Width=(uint)width; test.Height=(uint)height; test.Hz=(uint)hz;
            test.Fields=0x00080000|0x00100000|0x00400000;
            int result=ChangeDisplaySettingsEx(target,ref test,IntPtr.Zero,2,IntPtr.Zero);
            Console.WriteLine("Mode {0}x{1} at {2} Hz: {3}",width,height,hz,result==0 ? "accepted" : result.ToString());
            if(apply) {
                if(result!=0) throw new InvalidOperationException("Windows did not accept the requested display mode.");
                int changed=ChangeDisplaySettingsEx(target,ref test,IntPtr.Zero,1,IntPtr.Zero);
                if(changed!=0) throw new InvalidOperationException("Could not set mode: "+changed);
                Mode verified=NewMode();
                if(!EnumDisplaySettings(target,-1,ref verified) || verified.Width!=width || verified.Height!=height || verified.Hz!=refresh)
                    throw new InvalidOperationException("The applied monitor mode did not match the requested mode.");
            }
        }
        if(primary && (GetFlags(target)&4)==0) {
            current=NewMode();
            if(!EnumDisplaySettings(target,-1,ref current)) throw new InvalidOperationException("Could not read current display position.");
            for(uint i=0;;i++) {
                Display adapter=NewDisplay();
                if(!EnumDisplayDevices(null,i,ref adapter,0)) break;
                if((adapter.Flags&1)==0 || adapter.Name==target) continue;
                Mode other=NewMode();
                if(!EnumDisplaySettings(adapter.Name,-1,ref other)) throw new InvalidOperationException("Could not read another monitor's position.");
                other.X-=current.X; other.Y-=current.Y; other.Fields=0x20;
                int result=ChangeDisplaySettingsEx(adapter.Name,ref other,IntPtr.Zero,0x10000001,IntPtr.Zero);
                if(result!=0) throw new InvalidOperationException("Could not stage monitor position: "+result);
            }
            current.X=0; current.Y=0; current.Fields=0x20;
            int stage=ChangeDisplaySettingsEx(target,ref current,IntPtr.Zero,0x10000011,IntPtr.Zero);
            if(stage!=0) throw new InvalidOperationException("Could not stage primary display: "+stage);
            int commit=Commit(IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,0,IntPtr.Zero);
            if(commit!=0) throw new InvalidOperationException("Could not apply primary display: "+commit);
        }
        Console.WriteLine("Virtual primary: "+((GetFlags(target)&4)!=0));
    }
    private static uint GetFlags(string target) {
        for(uint i=0;;i++) {
            Display adapter=NewDisplay();
            if(!EnumDisplayDevices(null,i,ref adapter,0)) break;
            if(adapter.Name==target) return adapter.Flags;
        }
        return 0;
    }
}
'@
[VddDisplayMode]::Run($Apply.IsPresent,$Primary.IsPresent,$Width,$Height,$Refresh)
