using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Vovania.Deck
{
    // Do not block button reads on Windows performance counter discovery.
    internal sealed class MiniStats
    {
        readonly object sync=new object();
        bool enabled,running;
        LoadData previous;
        internal LoadData? Sample(bool active){
            lock(sync){
                enabled=active;
                if(active&&!running){
                    running=true;
                    Task.Run((Action)Read);
                }else if(!active&&!running)Reset();
                return active?(LoadData?)previous:null;
            }
        }
        void Read(){
            try{
                var next=new LoadData(Cpu(),Ram(),Gpu());
                lock(sync)previous=next;
            }catch(Exception){}
            finally{
                lock(sync){
                    running=false;
                    if(!enabled)Reset();
                }
            }
        }
        void Reset(){
            if(query!=IntPtr.Zero)PdhCloseQuery(query);
            lastTotal=lastIdle=0;
            query=counter=IntPtr.Zero;tried=false;previous=new LoadData();
        }

        ulong lastIdle,lastTotal;
        bool tried;
        IntPtr query,counter;
        const string Pdh="pdh.dll";
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
        [DllImport("kernel32.dll",ExactSpelling=true)]
        static extern bool GlobalMemoryStatusEx([In,Out] uint[] b);
        [DllImport(Pdh,ExactSpelling=true)]
        static extern uint PdhOpenQueryW(IntPtr source,UIntPtr user,out IntPtr query);
        [DllImport(Pdh,ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern uint PdhAddEnglishCounterW(IntPtr query,string path,UIntPtr user,out IntPtr counter);
        [DllImport(Pdh,ExactSpelling=true)]
        static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport(Pdh,ExactSpelling=true)]
        static extern uint PdhGetFormattedCounterArrayW(IntPtr counter,uint options,ref uint bytes,out uint entries,IntPtr data);
        [DllImport(Pdh,ExactSpelling=true)]
        static extern uint PdhCloseQuery(IntPtr query);

        int Cpu(){
            if(!GetSystemTimes(out ulong idle,out ulong kernel,out ulong user))return 0;
            ulong total=kernel+user;
            int value=(lastTotal>0 && total>lastTotal && idle>=lastIdle)?100-(int)(100*(idle-lastIdle)/(total-lastTotal)):0;
            lastIdle=idle;lastTotal=total;
            return Math.Max(0,value);
        }
        static int Ram(){
            uint[] a=new uint[16];a[0]=64;return GlobalMemoryStatusEx(a)?(int)a[1]:0;
        }
        int Gpu(){
            if(IntPtr.Size!=8)return 0;
            if(!tried){
                tried=true;
                if(PdhOpenQueryW(IntPtr.Zero,UIntPtr.Zero,out query)!=0){query=IntPtr.Zero;return 0;}
                if(PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",UIntPtr.Zero,out counter)!=0){counter=IntPtr.Zero;return 0;}
                PdhCollectQueryData(query);return 0;
            }
            if(counter==IntPtr.Zero||PdhCollectQueryData(query)!=0)return 0;
            uint size=0;
            if(PdhGetFormattedCounterArrayW(counter,0x200,ref size,out uint count,IntPtr.Zero)!=0x800007d2 ||
                size==0 || size>8*1024*1024)return 0;
            int limit=(int)size;
            IntPtr block=Marshal.AllocHGlobal(limit);
            try{
                if(PdhGetFormattedCounterArrayW(counter,0x200,ref size,out count,block)!=0 || count>limit/24)return 0;
                var engines=new Dictionary<string,double>();
                double max=0;
                for(int i=0;i<count;i++){
                    IntPtr p=IntPtr.Add(block,24*i);
                    if((uint)Marshal.ReadInt32(p,8)>1)continue;
                    double value=BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p,16));
                    if(value<=0||value>100||double.IsNaN(value))continue;
                    IntPtr name=Marshal.ReadIntPtr(p);
                    long delta=name.ToInt64()-block.ToInt64();
                    if(delta<0||delta>limit-2||delta%2!=0)continue;
                    int length=0,end=Math.Min(512,(limit-(int)delta)/2);
                    while(length<end&&Marshal.ReadInt16(name,length*2)!=0)length++;
                    string path=Marshal.PtrToStringUni(name,length);
                    int n=path.IndexOf("_luid_",StringComparison.Ordinal);if(n<0)continue;
                    string id=path.Substring(n+6);
                    engines.TryGetValue(id,out double before);
                    engines[id]=before+value;max=Math.Max(max,engines[id]);
                }
                return Math.Min(100,(int)Math.Round(max));
            }finally{Marshal.FreeHGlobal(block);}
        }
    }
}
