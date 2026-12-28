using System;
using System.IO;
using System.Text;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using System.Collections.Generic;
using System.Buffers.Binary;
using Vovania.Deck;
using static Tests;

internal static class PacketTests
{
    internal static byte[] Key(int index,bool down=true,byte code=1){
        var b=new byte[Wire.Length];b[1]=b[2]=124;b[3]=1;b[4]=code;
        if(code==1||code==2){
            b[5]=0xf6;b[6]=3;b[9]=(byte)(index==13?0:1);
            b[10]=(byte)index;b[11]=1;b[12]=(byte)(down?1:0);
        }
        return b;
    }
    internal static void Test(Layout layout)
    {
        Check(ArtworkPacket.CRC(Encoding.ASCII.GetBytes("123456789"))==0xcbf43926,"crc32");
        for(int i=0;i<13;i++){
            Check(Wire.Parse(Key(i)).Down&&Wire.Parse(Key(i)).Slot==i,"down");
            var b=Key(i,false,2).Skip(1).ToArray();
            Check(!Wire.Parse(b).Down && Wire.Parse(b).Slot==i,"up");
        }
        Check(Wire.Parse(Key(0,true,11)).Ack,"ack");
        var dial=Key(1);dial[11]=2;
        Check(Wire.Parse(Key(13)).Slot==Wire.WideSlot&&Wire.Parse(Key(14))==null && Wire.Parse(dial)==null && Wire.Parse(null)==null && Wire.Parse(new byte[8])==null,"wide key and filter");
        var header=new byte[]{0x7c,0x7c,1,1,0xf6,3,0,0,1,9,1,1};
        Check(Wire.Parse(header).Slot==9&&Wire.Parse(header).Down,"captured slot 9 header without report ID");
        Check(Wire.Parse(new byte[]{0}.Concat(header).ToArray()).Slot==9,"Windows zero report id");
        header[8]=2;Check(Wire.Parse(header)==null,"non-key category");header[8]=1;
        header[4]=3;header[5]=0;Check(Wire.Parse(header)==null,"invalid payload");
        header[4]=4;header[11]=2;Check(Wire.Parse(header)==null,"non-key state");
        Check(Wire.Parse(header.Take(11).ToArray())==null,"truncated event");
        Check(Wire.Command(Key(2).Take(5).ToArray())==Wire.Button&&Wire.Parse(Key(2).Take(5).ToArray())==null,
            "a truncated key report can cancel a hold, never generate a press");
        string Payload(byte[] b)=>Encoding.ASCII.GetString(b,9,BitConverter.ToInt32(b,5));
        Check(Payload(Wire.Clock(new DateTime(2026,1,1,2,4,8),new LoadData(-3,101,82)))=="0|0|100|02:04:08|82|24H|","stats fields");
        Check(Payload(Wire.Clock(new DateTime(2026,1,1,2,4,8)))=="1|04|08|02:04:08|0|24H|","clock fields");
        var background=Wire.WideBackground();
        Check(background[4]==6&&Encoding.ASCII.GetString(background,9,BitConverter.ToInt32(background,5))=="2|||||24H|","background command");
        var empty=new Sheet{Name="Empty"};
        var text=new Sheet{Name="Text"};text.Keys[8].Label="A & Б\n\\\"🎮";
        text.Keys[0].Label=new string('x',64);
        text.Keys[1].Label=new string('y',65);
        text.Keys[2].Label=new string('z',128);
        text.Keys[3].Label=new string('s',63)+"🎮";
        Check(text.Keys[0].PanelCaption==text.Keys[0].Label&&text.Keys[1].PanelCaption==new string('y',64)
            &&text.Keys[2].PanelCaption==new string('z',64)&&text.Keys[2].Label.Length==128
            &&text.Keys[3].PanelCaption==new string('s',63),"64 UTF-16 units without splitting a surrogate pair");
        var damaged=Convert.FromBase64String(layout.Pages[0].Keys[0].Icon);
        damaged[damaged.Length-1]^=1;
        Check(GraphicsData.IsPanelPNG(damaged)&&!GraphicsData.CompletePNG(damaged)
            &&!GraphicsData.CompletePNG(damaged.Take(33).ToArray()),"good header, broken CRC or truncated body");
        int total=0;
        foreach(var p in layout.Pages.Concat(new[]{empty,text})){
            byte[] bundle=ArtworkPacket.Build(p);
            using(var recovered=new MemoryStream()){
                int size=0,count=0;
                Wire.Send(bundle,r=>{
                    Check(r.Length==1025 && r[0]==0,"id");
                    if(count++==0){
                        Check(r[1]==124&&r[2]==124&&r[3]==0&&r[4]==1,"page command");
                        size=BitConverter.ToInt32(r,5);recovered.Write(r,9,1016);
                    }else{
                        Check(r[1]!=0&&r[1]!=124,"boundary");
                        recovered.Write(r,1,1024);
                    }
                });
                Check(size==bundle.Length && size<=190000 && recovered.ToArray().Take(size).SequenceEqual(bundle),"reassembly");
                Check(recovered.ToArray().Skip(size).All(x=>x==0),"padding");
                recovered.SetLength(size);recovered.Position=0;
                using(var zip=new ZipArchive(recovered,ZipArchiveMode.Read,false)){
                    var files=new Dictionary<string,byte[]>();
                    foreach(var entry in zip.Entries){
                        using(var s=entry.Open())files.Add(entry.FullName,Files.Read(s,Wire.Maximum));
                        Check(entry.Length==entry.CompressedLength,"uncompressed");
                    }
                    var json=files["manifest.json"];
                    string raw=Encoding.UTF8.GetString(json);
                    Check(!raw.Contains(".exe")&&!raw.Contains("ActionParam")&&!raw.Contains("Hotkey"),"no macros");
                    var manifest=Fields.Read(json);
                    Check(manifest.Elements().Count()==13&&manifest.Get("3_2")==null,"all physical buttons are repainted without the active widget");
                    for(int i=0;i<13;i++){
                        var k=p.Keys[i];
                        var slot=manifest.Get((i%5)+"_"+(i/5));
                        var v=slot.Get("ViewParam").Elements().Single();
                        var icon=files[v.Text("Icon")];
                        Check(v.Text("Text")==k.PanelCaption,"panel and preview caption");
                        Check(GraphicsData.CompletePNG(icon),"196x196 complete PNG");
                        if(k.Empty){
                            Check(v.Text("Text")=="","empty slot has no title");
                            CheckBlack(icon,196);
                        }
                        if(!string.IsNullOrEmpty(k.Icon)){
                            Check(Convert.ToBase64String(icon)==k.Icon,"image exact");
                            total++;
                        }
                    }
                    Console.WriteLine("Panel packet: "+size+" bytes / "+count+" reports / "+manifest.Elements().Count()+" buttons");
                }
            }
        }
        Check(total==37,"all personal images");
        using(var stream=new MemoryStream(ArtworkPacket.Build(layout.Pages[2],clearWide:true)))
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Read,false)){
            XElement manifest;
            using(var data=zip.GetEntry("manifest.json").Open())manifest=Fields.Read(Files.Read(data,Wire.Maximum));
            Check(manifest.Elements().Count()==14&&manifest.Get("4_2")==null,"wide screen occupies one manifest slot");
            var wide=manifest.Get("3_2");
            Check(wide.Number("SmallViewMode")==2,"wide screen uses background mode");
            var view=wide.Get("ViewParam").Elements().Single();
            Check(view.Text("Text")=="","wide screen has no label overlay");
            using(var icon=zip.GetEntry(view.Text("Icon")).Open())CheckBlack(Files.Read(icon,Wire.Maximum),458);
        }
    }
    static void CheckBlack(byte[] icon,int width){
        Check(BinaryPrimitives.ReadInt32BigEndian(icon.AsSpan(16,4))==width&&
            BinaryPrimitives.ReadInt32BigEndian(icon.AsSpan(20,4))==196&&
            icon[24]==8&&icon[25]==2,"opaque RGB black image dimensions");
        Check(Encoding.ASCII.GetString(icon,37,4)=="IDAT","image data follows IHDR");
        int length=BinaryPrimitives.ReadInt32BigEndian(icon.AsSpan(33,4));
        using(var raw=new MemoryStream(icon,41,length))
        using(var z=new ZLibStream(raw,CompressionMode.Decompress)){
            byte[] pixels=Files.Read(z,1024*1024);
            Check(pixels.Length==196*(width*3+1)&&pixels.All(v=>v==0),"all background pixels are black");
        }
    }
}
