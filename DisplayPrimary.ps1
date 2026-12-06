param([switch]$Apply,[string]$DisplayName='\\.\DISPLAY5',[int]$ScalePercent=0)
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class VirtualDisplaySettings {
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags,ref uint paths,IntPtr pathBuffer,ref uint modes,IntPtr modeBuffer,IntPtr topology);
    [DllImport("user32.dll")] private static extern int SetDisplayConfig(uint paths,IntPtr pathBuffer,uint modes,IntPtr modeBuffer,uint flags);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(IntPtr packet);
    [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(IntPtr packet);
    private static void Check(int error,string operation) {
        if(error!=0) throw new InvalidOperationException(operation+" returned Windows error "+error);
    }
    private static void FillHeader(IntPtr packet,int type,int size,IntPtr source) {
        Marshal.WriteInt32(packet,0,type);
        Marshal.WriteInt32(packet,4,size);
        Marshal.WriteInt64(packet,8,Marshal.ReadInt64(source,0));
        Marshal.WriteInt32(packet,16,Marshal.ReadInt32(source,8));
    }
    public static void Run(string display,bool apply,int requestedScale) {
        const int PathSize=72,ModeSize=64;
        uint pathCount,modeCount;
        Check(GetDisplayConfigBufferSizes(2,out pathCount,out modeCount),"Get display configuration size");
        IntPtr paths=Marshal.AllocHGlobal(checked((int)pathCount*PathSize));
        IntPtr modes=Marshal.AllocHGlobal(checked((int)modeCount*ModeSize));
        IntPtr packet=Marshal.AllocHGlobal(84);
        try {
            Check(QueryDisplayConfig(2,ref pathCount,paths,ref modeCount,modes,IntPtr.Zero),"Read display configuration");
            IntPtr targetSource=IntPtr.Zero,targetMode=IntPtr.Zero;
            for(int i=0;i<pathCount;i++) {
                IntPtr src=IntPtr.Add(paths,i*PathSize);
                FillHeader(packet,1,84,src);
                Check(DisplayConfigGetDeviceInfo(packet),"Read display source name");
                string name=Marshal.PtrToStringUni(IntPtr.Add(packet,20));
                if(name!=display) continue;
                int index=Marshal.ReadInt32(src,12);
                if(index<0 || index>=modeCount) throw new InvalidOperationException("Virtual display has no source mode.");
                targetSource=src;
                targetMode=IntPtr.Add(modes,index*ModeSize);
                break;
            }
            if(targetMode==IntPtr.Zero || Marshal.ReadInt32(targetMode)!=1) throw new InvalidOperationException("Virtual display source not found.");
            int x=Marshal.ReadInt32(targetMode,28), y=Marshal.ReadInt32(targetMode,32);
            if(apply && (x!=0 || y!=0)) {
                for(int i=0;i<modeCount;i++) {
                    IntPtr mode=IntPtr.Add(modes,i*ModeSize);
                    if(Marshal.ReadInt32(mode)!=1) continue;
                    Marshal.WriteInt32(mode,28,Marshal.ReadInt32(mode,28)-x);
                    Marshal.WriteInt32(mode,32,Marshal.ReadInt32(mode,32)-y);
                }
                Check(SetDisplayConfig(pathCount,paths,modeCount,modes,0x60),"Validate display positions");
                Check(SetDisplayConfig(pathCount,paths,modeCount,modes,0x2a0),"Apply display positions");
                x=Marshal.ReadInt32(targetMode,28); y=Marshal.ReadInt32(targetMode,32);
            }
            Console.WriteLine("Virtual display origin: "+x+","+y);
            int[] scales={100,125,150,175,200,225,250,300,350,400,450,500};
            FillHeader(packet,-3,32,targetSource);
            Check(DisplayConfigGetDeviceInfo(packet),"Read virtual display scale");
            int min=Marshal.ReadInt32(packet,20), current=Marshal.ReadInt32(packet,24), max=Marshal.ReadInt32(packet,28);
            int target=requestedScale==0 ? current : Array.IndexOf(scales,requestedScale)+min;
            if(target<min || target>max) throw new InvalidOperationException("Windows does not offer the requested scale on the virtual monitor.");
            if(apply && target!=current) {
                FillHeader(packet,-4,24,targetSource);
                Marshal.WriteInt32(packet,20,target);
                Check(DisplayConfigSetDeviceInfo(packet),"Set virtual display scale");
                FillHeader(packet,-3,32,targetSource);
                Check(DisplayConfigGetDeviceInfo(packet),"Verify virtual display scale");
                current=Marshal.ReadInt32(packet,24);
            }
            Console.WriteLine("Virtual display scale: "+scales[current-min]+"%");
        } finally {
            Marshal.FreeHGlobal(packet);
            Marshal.FreeHGlobal(modes);
            Marshal.FreeHGlobal(paths);
        }
    }
}
'@
[VirtualDisplaySettings]::Run($DisplayName,$Apply.IsPresent,$ScalePercent)
