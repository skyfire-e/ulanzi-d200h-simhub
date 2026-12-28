using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.ComponentModel;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Vovania.Deck
{
    internal sealed class WindowsPanel : IPanel
    {
        const string Kernel="kernel32.dll",Setup="setupapi.dll",Hid="hid.dll";
        [StructLayout(LayoutKind.Sequential)]
        struct InterfaceData {internal int Size;internal Guid Class;internal uint Flags;internal UIntPtr Reserved;}
        [StructLayout(LayoutKind.Sequential)]
        struct Attributes {internal int Size;internal ushort Vendor,Product,Version;}
        [StructLayout(LayoutKind.Sequential)]
        struct NativeOverlappedData {internal UIntPtr Internal,InternalHigh;internal uint Offset,OffsetHigh;internal IntPtr Event;}
        [DllImport(Hid,ExactSpelling=true)] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport(Hid,ExactSpelling=true)] static extern byte HidD_GetAttributes(SafeFileHandle h,ref Attributes a);
        [DllImport(Hid,ExactSpelling=true)] static extern byte HidD_GetPreparsedData(SafeFileHandle h,out IntPtr d);
        [DllImport(Hid,ExactSpelling=true)] static extern byte HidD_FreePreparsedData(IntPtr d);
        [DllImport(Hid,ExactSpelling=true)] static extern int HidP_GetCaps(IntPtr d,[Out] ushort[] caps);
        [DllImport(Hid,ExactSpelling=true)] static extern byte HidD_SetNumInputBuffers(SafeFileHandle h,uint count);
        [DllImport(Setup,ExactSpelling=true,SetLastError=true)]
        static extern IntPtr SetupDiGetClassDevsW(ref Guid guid,IntPtr enumerator,IntPtr parent,uint flags);
        [DllImport(Setup,ExactSpelling=true,SetLastError=true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr list,IntPtr device,ref Guid guid,int index,ref InterfaceData info);
        [DllImport(Setup,ExactSpelling=true,SetLastError=true)]
        static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr list,ref InterfaceData info,IntPtr detail,int size,out int need,IntPtr device);
        [DllImport(Setup,ExactSpelling=true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr list);
        [DllImport(Kernel,ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr sa,uint create,uint flags,IntPtr template);
        [DllImport(Kernel,ExactSpelling=true,SetLastError=true)]
        static extern bool WriteFile(SafeFileHandle h,IntPtr buffer,uint size,IntPtr bytes,IntPtr ov);
        [DllImport(Kernel,ExactSpelling=true,SetLastError=true)]
        static extern bool ReadFile(SafeFileHandle h,IntPtr buffer,uint size,IntPtr bytes,IntPtr ov);
        [DllImport(Kernel,ExactSpelling=true,SetLastError=true)]
        static extern bool GetOverlappedResult(SafeFileHandle h,IntPtr ov,out uint count,bool wait);
        [DllImport(Kernel,ExactSpelling=true,SetLastError=true)]
        static extern bool CancelIoEx(SafeFileHandle h,IntPtr ov);

        internal static void CheckConflict()
        {
            // One snapshot every two seconds, no service management or process termination.
            var all=Process.GetProcesses();
            try{
                foreach(var process in all){
                    string name;
                    try{name=process.ProcessName.ToLowerInvariant();}
                    catch(InvalidOperationException){continue;}
                    catch(Win32Exception){continue;}
                    switch(name){
                        case "ulanzideck":case "ulanzistudio":case "ulanzi studio":
                            throw new IOException("Exit Ulanzi Studio from the system tray. The plugin will reconnect automatically.");
                        case "d200x_plugin":
                            throw new IOException("Release the D200H in OpenDeck.");
                        case "d200hdesk":case "d200h-desk-vovania":
                            throw new IOException("Exit D200H Desk from the system tray to release the panel.");
                    }
                }
            }finally{foreach(var p in all)p.Dispose();}
        }
        static List<string> Candidates()
        {
            HidD_GetHidGuid(out Guid guid);
            IntPtr list=SetupDiGetClassDevsW(ref guid,IntPtr.Zero,IntPtr.Zero,0x12);
            if(list==new IntPtr(-1))throw new Win32Exception();
            var paths=new List<string>();
            try{
                for(int index=0;;index++){
                    var row=new InterfaceData{Size=Marshal.SizeOf(typeof(InterfaceData))};
                    if(!SetupDiEnumDeviceInterfaces(list,IntPtr.Zero,ref guid,index,ref row)){
                        int err=Marshal.GetLastWin32Error();
                        if(err==259)break;
                        throw new Win32Exception(err);
                    }
                    SetupDiGetDeviceInterfaceDetailW(list,ref row,IntPtr.Zero,0,out int need,IntPtr.Zero);
                    if(need<10||need>65536)continue;
                    IntPtr detail=Marshal.AllocHGlobal(need);
                    try{
                        Marshal.WriteInt32(detail,IntPtr.Size==8?8:6);
                        if(!SetupDiGetDeviceInterfaceDetailW(list,ref row,detail,need,out int used,IntPtr.Zero))continue;
                        // DevicePath starts at byte 4 even with the x64 cbSize of 8.
                        string path=Marshal.PtrToStringUni(IntPtr.Add(detail,4),(Math.Min(used,need)-4)/2).TrimEnd('\0');
                        string lower=path.ToLowerInvariant();
                        if(!lower.Contains("vid_2207&pid_0019") || (lower.Contains("&mi_")&&!lower.Contains("&mi_00")))continue;
                        paths.Add(path);
                    }finally{Marshal.FreeHGlobal(detail);}
                }
            }finally{SetupDiDestroyDeviceInfoList(list);}
            return paths;
        }
        static bool Matches(SafeFileHandle file)
        {
            var a=new Attributes{Size=Marshal.SizeOf(typeof(Attributes))};
            if(HidD_GetAttributes(file,ref a)==0 || a.Vendor!=0x2207 || a.Product!=0x0019)return false;
            if(HidD_GetPreparsedData(file,out IntPtr data)==0)return false;
            try{
                var caps=new ushort[32];
                return HidP_GetCaps(data,caps)>=0 && caps[0]==1 && caps[1]==0x0c &&
                    caps[2]==Wire.Length && caps[3]==Wire.Length;
            }finally{HidD_FreePreparsedData(data);}
        }
        internal static IPanel Connect()
        {
            SafeFileHandle found=null;
            string error="Connect the D200H to this computer by USB.";
            try{
                foreach(string path in Candidates()){
                    var file=CreateFileW(path,0xc0000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
                    try{
                        if(file.IsInvalid){error="Could not open the D200H. Windows error "+Marshal.GetLastWin32Error();continue;}
                        if(!Matches(file)){error="The USB interface or report size does not match the D200H.";continue;}
                        if(found!=null)throw new IOException("Connect one D200H panel at a time.");
                        found=file;file=null;
                    }finally{file?.Dispose();}
                }
                if(found==null)throw new IOException(error);
                // Leave the driver's default in place if it declines this
                // optional buffer increase. Read and write are independent.
                HidD_SetNumInputBuffers(found,128);
                var panel=new WindowsPanel(found);
                found=null;return panel;
            }finally{found?.Dispose();}
        }

        // Windows retains both the buffer and OVERLAPPED pointer until
        // completion. A read may remain pending across many polling intervals.
        sealed class Operation : IDisposable
        {
            readonly SafeFileHandle file;
            readonly ManualResetEvent signal;
            IntPtr block,ov;
            bool pending;
            internal Operation(SafeFileHandle h)
            {
                file=h;
                signal=new ManualResetEvent(false);
                try{
                    int size=Marshal.SizeOf(typeof(NativeOverlappedData));
                    ov=Marshal.AllocHGlobal(size+Wire.Length);
                    block=IntPtr.Add(ov,size);
                }catch{signal.Dispose();throw;}
            }
            internal int Transfer(byte[] outgoing,int timeout)
            {
                if(!pending){
                    signal.Reset();
                    var native=new NativeOverlappedData{Event=signal.SafeWaitHandle.DangerousGetHandle()};
                    Marshal.StructureToPtr(native,ov,false);
                    bool ok;
                    if(outgoing!=null){
                        if(outgoing.Length!=Wire.Length)throw new IOException("Invalid HID report length.");
                        Marshal.Copy(outgoing,0,block,Wire.Length);
                        ok=WriteFile(file,block,Wire.Length,IntPtr.Zero,ov);
                    }else ok=ReadFile(file,block,Wire.Length,IntPtr.Zero,ov);
                    if(!ok){
                        int e=Marshal.GetLastWin32Error();
                        if(e!=997)throw new Win32Exception(e);
                        pending=true;
                    }
                }else if(outgoing!=null)throw new IOException("The previous transfer is still pending.");
                if(pending&&!signal.WaitOne(timeout))return -1;
                if(!GetOverlappedResult(file,ov,out uint count,false)){
                    int e=Marshal.GetLastWin32Error();pending=e==996;throw new Win32Exception(e);
                }
                pending=false;
                if(count==0 || count>Wire.Length)throw new IOException("Lost connection to the D200H.");
                return (int)count;
            }
            internal byte[] Read(int timeout)
            {
                int n=Transfer(null,timeout);
                if(n<0)return null;
                var bytes=new byte[n];Marshal.Copy(block,bytes,0,n);return bytes;
            }
            public void Dispose()
            {
                if(ov==IntPtr.Zero)return;
                if(pending){
                    CancelIoEx(file,ov);
                    GetOverlappedResult(file,ov,out uint _,true);
                    pending=false;
                }
                Marshal.FreeHGlobal(ov);ov=IntPtr.Zero;signal.Dispose();
            }
        }
        readonly SafeFileHandle handle;
        readonly Operation reader,writer;
        WindowsPanel(SafeFileHandle file)
        {
            handle=file;
            reader=new Operation(file);
            try{writer=new Operation(file);}catch{reader.Dispose();throw;}
        }
        public void Write(byte[] data){
            if(writer.Transfer(data,2500)!=Wire.Length)throw new IOException("The D200H did not receive the full report.");
        }
        public byte[] Read(int timeout)=>reader.Read(timeout);
        public void Dispose(){reader.Dispose();writer.Dispose();handle.Dispose();}
    }
}
