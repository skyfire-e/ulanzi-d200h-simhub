using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Globalization;

namespace Vovania.Deck
{
    internal sealed class PanelEvent
    {
        internal readonly bool Ack,Down;
        internal readonly int Slot;
        internal PanelEvent(int slot,bool down){Slot=slot;Down=down;Ack=slot<0;}
    }
    internal struct LoadData
    {
        internal int CPU,Memory,GPU;
        internal LoadData(int cpu,int ram,int gpu){CPU=cpu;Memory=ram;GPU=gpu;}
    }
    internal static class Wire
    {
        internal const int Length=1025, Maximum=190000, First=1016, WideSlot=13;
        internal const int Info=0x0303,Heartbeat=0x0103,Acknowledgement=0x010b,Button=0x0101,Alternate=0x0102;
        internal static byte[] Report(int command,byte[] content)
        {
            // The unnumbered collection still requires a report ID at offset 0.
            var b=new byte[Length];
            b[1]=b[2]=0x7c;b[3]=(byte)(command>>8);b[4]=(byte)command;
            for(int i=0;i<4;i++)b[i+5]=(byte)(content.Length>>(8*i));
            Buffer.BlockCopy(content,0,b,9,Math.Min(First,content.Length));
            return b;
        }
        static byte[] Text(int command,string s)=>Report(command,Encoding.UTF8.GetBytes(s));
        static string Number(int n)=>Math.Min(100,Math.Max(0,n)).ToString(CultureInfo.InvariantCulture);
        internal static byte[] Brightness(int n)=>Text(10,Number(Math.Max(1,n)));
        internal static byte[] QueryInfo()=>Report(3,Array.Empty<byte>());
        internal static byte[] WakeScreen()=>Report(0x10,Array.Empty<byte>());
        internal static byte[] Labels()=>Text(11,"{\"Align\":\"bottom\",\"Color\":16777215,\"FontName\":\"Roboto\",\"ShowTitle\":true,\"Size\":12,\"Weight\":75}");
        internal static byte[] WideBackground()=>Text(6,"2|||||24H|");
        internal static byte[] Clock(DateTime time,LoadData? status=null)
        {
            string hh=time.ToString("HH:mm:ss",CultureInfo.InvariantCulture);
            if(!status.HasValue)return Text(6,"1|"+time.ToString("mm|ss",CultureInfo.InvariantCulture)+"|"+hh+"|0|24H|");
            var v=status.Value;
            return Text(6,"0|"+Number(v.CPU)+"|"+Number(v.Memory)+"|"+hh+"|"+Number(v.GPU)+"|24H|");
        }
        internal static void Send(byte[] packet,Action<byte[]> write)
        {
            if(packet.Length<4||packet.Length>Maximum)throw new InvalidDataException("Check the D200H page size.");
            var report=Report(1,packet);write(report);
            for(int j=First;j<packet.Length;j+=1024){
                // write must complete before returning. Reuse the same 1 KiB buffer.
                int count=Math.Min(1024,packet.Length-j);
                Buffer.BlockCopy(packet,j,report,1,count);
                if(count<1024)Array.Clear(report,count+1,1024-count);
                write(report);
            }
        }
        internal static int Command(byte[] b)
        {
            if(b==null || b.Length<4)return -1;
            int p=b[0]==0?1:0;
            if(b.Length<p+4||b[p]!=124||b[p+1]!=124)return -1;
            int command=b[p+2]*256+b[p+3];
            // Even a truncated button report breaks a hold's continuity.
            return b.Length>=p+8||command==Button||command==Alternate?command:-1;
        }
        internal static PanelEvent Parse(byte[] b)
        {
            int command=Command(b);
            if(command==Acknowledgement)return new PanelEvent(-1,false);
            if(command!=Button&&command!=Alternate)return null;
            int p=b[0]==0?1:0;
            if(b.Length<p+12)return null;
            uint size=BitConverter.ToUInt32(b,p+4);
            // Some firmwares use 0x03f6 (the padded report), others four
            // bytes. A full-size report can omit the length field.
            if(size>1016 || (size<4 && !(size==0 && b.Length==p+1024)))return null;
            int slot=b[p+9],kind=b[p+8],flags=b[p+10];
            if(slot>WideSlot||flags>1||b[p+11]>1)return null;
            if(slot==WideSlot ? kind!=0&&kind!=1 : kind!=1)return null;
            return new PanelEvent(slot,b[p+11]==1);
        }
    }

    internal static class ArtworkPacket
    {
        static readonly uint[] table=Enumerable.Range(0,256).Select(i=>{
            uint c=(uint)i;
            for(int n=0;n<8;n++)c=(c>>1)^((c&1)==0?0:0xedb88320u);
            return c;
        }).ToArray();
        internal static uint CRC(byte[] b)=>CRC(b,0,b.Length);
        internal static uint CRC(byte[] b,int offset,int size)
        {
            uint c=0xffffffff;
            for(int i=offset;i<offset+size;i++)c=table[(byte)(c^b[i])]^(c>>8);
            return ~c;
        }
        static readonly Lazy<byte[]> blank=new Lazy<byte[]>(()=>BlackPng(196));
        static readonly Lazy<byte[]> wideBlank=new Lazy<byte[]>(()=>BlackPng(458));
        static byte[] BlackPng(int width)
        {
            const int height=196;
            using(var stream=new MemoryStream()){
                Action<byte[]> put=b=>stream.Write(b,0,b.Length);
                Action<uint> big=n=>put(new byte[]{(byte)(n>>24),(byte)(n>>16),(byte)(n>>8),(byte)n});
                Action<string,byte[]> chunk=(type,bytes)=>{
                    var crcData=Encoding.ASCII.GetBytes(type).Concat(bytes).ToArray();
                    big((uint)bytes.Length);put(crcData);big(CRC(crcData));
                };
                put(new byte[]{137,80,78,71,13,10,26,10});
                chunk("IHDR",new byte[]{0,0,(byte)(width>>8),(byte)width,0,0,0,height,8,2,0,0,0});
                using(var z=new MemoryStream()){
                    z.WriteByte(0x78);z.WriteByte(0x9c);
                    var zeros=new byte[height*(1+3*width)];
                    using(var d=new DeflateStream(z,CompressionLevel.Optimal,true))d.Write(zeros,0,zeros.Length);
                    // Adler-32 for zero-filled scanlines, including their filter bytes.
                    int sum=zeros.Length%65521;
                    z.WriteByte((byte)(sum>>8));z.WriteByte((byte)sum);z.WriteByte(0);z.WriteByte(1);
                    chunk("IDAT",z.ToArray());
                }
                chunk("IEND",new byte[0]);return stream.ToArray();
            }
        }
        static string Escape(string value)
        {
            var sb=new StringBuilder();
            foreach(char c in value){
                if(c=='\\'||c=='"')sb.Append('\\').Append(c);
                else if(c<' '||c=='<'||c=='>'||c=='&'||c==0x2028||c==0x2029)sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        // If a page exceeds the firmware's space, reduce the largest icons
        // in the outbound copy only. Never replace the artwork in the profile.
        internal static byte[] Build(Sheet p,Func<byte[],int,byte[]> reduce=null,bool clearWide=false)
        {
            var originals=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            var ids=new string[13];
            for(int i=0;i<13;i++){
                var k=p.Keys[i];
                string id=string.IsNullOrEmpty(k.Icon)?"blank":k.Icon;
                ids[i]=id;
                if(!originals.ContainsKey(id)){
                    byte[] icon=id=="blank"?blank.Value:Convert.FromBase64String(k.Icon);
                    if(!GraphicsData.IsPanelPNG(icon))throw new InvalidDataException("Invalid icon for button "+(i+1));
                    originals.Add(id,icon);
                }
            }
            var output=new Dictionary<string,byte[]>(originals);
            var packet=Pack(p,ids,output,clearWide);
            for(int quality=1;packet==null && quality<=5 && reduce!=null;quality++){
                foreach(var pair in output.OrderByDescending(x=>x.Value.Length).ToArray()){
                    if(pair.Value.Length<8000)continue;
                    byte[] smaller=reduce(originals[pair.Key],quality);
                    if(smaller!=null && smaller.Length<pair.Value.Length && GraphicsData.IsPanelPNG(smaller))output[pair.Key]=smaller;
                    if(output.Sum(x=>x.Value.Length)<Wire.Maximum-5500)break;
                }
                packet=Pack(p,ids,output,clearWide);
            }
            if(packet==null)throw new InvalidDataException("Page ‘"+p.Name+"’ is too large for the panel. Try simpler icons.");
            return packet;
        }
        private sealed class Entry
        {
            internal readonly byte[] Name,Data;
            internal readonly uint Sum;
            internal int Offset;
            internal int Total=>76+Name.Length*2+Data.Length;
            internal Entry(string name,byte[] data){Name=Encoding.ASCII.GetBytes(name);Data=data;Sum=CRC(data);}
            internal void Write(BinaryWriter w,bool central)
            {
                if(central){w.Write(0x02014b50);w.Write((ushort)20);}
                else {Offset=(int)w.BaseStream.Position;w.Write(0x04034b50);}
                w.Write((ushort)20);w.Write((ushort)0);w.Write((ushort)0);
                w.Write((ushort)0);w.Write((ushort)33);
                w.Write(Sum);w.Write(Data.Length);w.Write(Data.Length);
                w.Write((ushort)Name.Length);w.Write((ushort)0);
                if(central){
                    w.Write((ushort)0);w.Write((ushort)0);w.Write((ushort)0);
                    w.Write(0);w.Write(Offset);
                }
                w.Write(Name);
                if(!central)w.Write(Data);
            }
        }
        static byte[] Pack(Sheet p,string[] ids,Dictionary<string,byte[]> icons,bool clearWide)
        {
            var slots=new SortedDictionary<string,string>(StringComparer.Ordinal);
            var files=new List<Entry>{null};
            var names=new HashSet<string>();
            string AddIcon(byte[] icon){
                string name="Images/"+Files.Hash(icon).Substring(0,18)+".png";
                if(names.Add(name))files.Add(new Entry(name,icon));
                return name;
            }
            for(int i=0;i<13;i++){
                var name=AddIcon(icons[ids[i]]);
                var label=p.Keys[i].Empty?"":Escape(p.Keys[i].PanelCaption);
                // Only display data goes over USB. Never give firmware a
                // command that could replay a hotkey or an application path.
                string code=(i%5)+"_"+(i/5);
                slots[code]="\""+code+"\":{\"State\":0,\"ViewParam\":[{\"Icon\":\""+name+"\",\"Text\":\""+label+"\"}]}";
            }
            if(clearWide){
                var name=AddIcon(wideBlank.Value);
                slots["3_2"]="\"3_2\":{\"State\":0,\"SmallViewMode\":2,\"ViewParam\":[{\"Icon\":\""+name+"\",\"Text\":\"\"}]}";
            }
            var manifest="{"+string.Join(",",slots.Values)+"}";
            files.Add(new Entry("manifest.json",Encoding.UTF8.GetBytes(manifest)));
            int fixedSize=files.Skip(1).Sum(e=>e.Total)+112;
            if(fixedSize>=Wire.Maximum)return null;
            using(var memory=new MemoryStream(fixedSize+1024))
            using(var w=new BinaryWriter(memory)){
                // ZIP_STORE with known lengths and no data descriptors. Shift
                // chunk boundaries away from ambiguous leading 00 or 7c.
                for(int n=1;n<=Math.Min(1024,Wire.Maximum-fixedSize);n++){
                    files[0]=new Entry("pad.txt",Enumerable.Repeat((byte)'x',n).ToArray());
                    memory.SetLength(0);memory.Position=0;
                    foreach(var f in files)f.Write(w,false);
                    int start=(int)memory.Position;
                    foreach(var f in files)f.Write(w,true);
                    int size=(int)memory.Position-start;
                    w.Write(0x06054b50);w.Write(0);w.Write((ushort)files.Count);w.Write((ushort)files.Count);
                    w.Write(size);w.Write(start);w.Write((ushort)0);w.Flush();
                    bool usable=true;
                    byte[] bytes=memory.GetBuffer();
                    for(int i=Wire.First;i<memory.Length;i+=1024){
                        if(bytes[i]==0||bytes[i]==0x7c){usable=false;break;}
                    }
                    if(usable && memory.Length<=Wire.Maximum)return memory.ToArray();
                }
            }
            return null;
        }
    }
}
