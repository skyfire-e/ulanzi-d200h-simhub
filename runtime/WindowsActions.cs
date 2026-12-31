using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.ComponentModel;

namespace Vovania.Deck
{
    internal class WindowsActions : IActions,IKeyboardStatus
    {
        static readonly KeyboardDriver keyboard=new KeyboardDriver();
        public string PendingKeys=>keyboard.PendingKeys;
        public void CheckFile(string file)
        {
            var path=Commands.Resolve(file);
            if(!File.Exists(path))throw new FileNotFoundException("Could not find "+Op.FileName(path)+". Choose its location in the editor.");
        }
        public void Open(string file,string args,Action beforeStart)
        {
            CheckFile(file);
            bool shortcut=file.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase);
            Start(file,args,shortcut?"":Path.GetDirectoryName(file),beforeStart);
        }
        public void Link(string url,Action beforeStart)
        {
            if(!Commands.UrlOk(url))throw new InvalidOperationException("This link is unsupported.");
            Start(url,"","",beforeStart);
        }
        static void Start(string target,string args,string directory,Action beforeStart)
        {
            var info=new ProcessStartInfo(target,args??""){
                UseShellExecute=true,Verb="open",WorkingDirectory=directory??"",ErrorDialog=false
            };
            beforeStart?.Invoke();
            using(var instance=Process.Start(info)){}
        }
        public virtual void HubAction(string name){throw new InvalidOperationException("Open SimHub.");}
        public virtual void HubInput(string name){throw new InvalidOperationException("Open SimHub.");}
        [StructLayout(LayoutKind.Sequential)]
        struct NativeInput {internal uint Type;internal InputEvent Event;}
        [StructLayout(LayoutKind.Explicit)]
        struct InputEvent {
            [FieldOffset(0)]internal KeyInfo Key;
            [FieldOffset(0)]internal MouseInfo Mouse;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MouseInfo {internal int X,Y;internal uint Data,Flags,Time;internal UIntPtr Extra;}
        [StructLayout(LayoutKind.Sequential)]
        struct KeyInfo {internal ushort Vk,Scan;internal uint Flags,Time;internal UIntPtr Extra;}
        [DllImport("user32.dll",ExactSpelling=true,SetLastError=true)]
        static extern uint SendInput(uint count,[In] NativeInput[] input,int size);
        [DllImport("user32.dll",ExactSpelling=true)]
        static extern uint MapVirtualKeyW(uint code,uint kind);
        [DllImport("user32.dll",ExactSpelling=true)]
        static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll",ExactSpelling=true)]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll",ExactSpelling=true)]
        static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern void SetLastError(uint error);

        static NativeInput Input(Stroke key)
        {
            var k=new KeyInfo{Vk=key.Vk,Flags=key.Extended?1u:0u};
            uint scan=MapVirtualKeyW(k.Vk,0);
            if(scan!=0 && k.Vk!=19 && k.Vk!=44 && (k.Vk<173||k.Vk>179)){
                k.Vk=0;k.Scan=(ushort)scan;k.Flags|=8;
            }
            return new NativeInput{Type=1,Event=new InputEvent{Key=k}};
        }
        public IntPtr Foreground()=>GetForegroundWindow();
        public string ForegroundApp(IntPtr window){
            if(window==IntPtr.Zero||GetWindowThreadProcessId(window,out int pid)==0||pid<=0)return null;
            try{
                using(var process=Process.GetProcessById(pid))return process.ProcessName+".exe";
            }catch(Exception e)when(e is ArgumentException||e is InvalidOperationException||e is Win32Exception||e is NotSupportedException){
                return null;
            }
        }
        public void Send(List<Stroke> chord,int milliseconds,IntPtr foreground,string onlyIn,CancellationToken cancel,Action beforeDown,KeyDelivery delivery,KeyboardHold hold)
        {
            keyboard.Send(chord,milliseconds,foreground,onlyIn,cancel,beforeDown,delivery,hold);
        }
        sealed class KeyboardDriver : KeyboardOutput<NativeInput>
        {
            protected override IntPtr ActiveWindow()=>GetForegroundWindow();
            protected override bool Down(int vk)=>GetAsyncKeyState(vk)<0;
            protected override NativeInput Translate(Stroke key)=>Input(key);
            protected override bool Matches(IntPtr window,string exe){
                if(GetWindowThreadProcessId(window,out int pid)==0||pid<=0)return false;
                try{
                    using(var process=Process.GetProcessById(pid))
                        return string.Equals(process.ProcessName+".exe",exe,StringComparison.OrdinalIgnoreCase);
                }catch(Exception e)when(e is ArgumentException||e is InvalidOperationException||e is Win32Exception||e is NotSupportedException){
                    throw new InvalidOperationException("Could not verify the active application. Shortcut skipped.");
                }
            }
            protected override int Write(NativeInput[] data,bool up,out int error){
                int size=Marshal.SizeOf(typeof(NativeInput));
                if(size!=(IntPtr.Size==8?40:28))throw new InvalidOperationException("Unexpected Windows INPUT structure size.");
                if(up)for(int i=0;i<data.Length;i++)data[i].Event.Key.Flags|=2;
                // .NET Framework can retain an earlier Win32 error if SendInput
                // fails without setting one (for instance at a privilege boundary).
                SetLastError(0);
                int done=(int)SendInput((uint)data.Length,data,size);
                error=Marshal.GetLastWin32Error();
                return done;
            }
        }
    }
}
