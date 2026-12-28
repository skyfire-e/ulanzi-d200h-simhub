using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;

namespace Vovania.Deck
{
    internal static class Artwork
    {
        const int Side=196;
        internal static BitmapSource Decode(byte[] bytes,int size=196)
        {
            if(bytes==null||bytes.Length>Files.PictureLimit||bytes.Length<8)
                throw new InvalidDataException("Images must be at most 8 MB.");
            using(var stream=new MemoryStream(bytes,false)){
                int w,h;
                var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.IgnoreColorProfile|BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                var frame=decoder.Frames[0];
                w=frame.PixelWidth;h=frame.PixelHeight;
                if(w<1||h<1||w>8192||h>8192||(long)w*h>24*1024*1024)
                    throw new InvalidDataException("The image exceeds 24 MP or 8,192 pixels on one side.");
                using(var copy=new MemoryStream(bytes,false)){
                    var img=new BitmapImage();
                    img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;
                    img.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
                    img.StreamSource=copy;
                    if(w>=h)img.DecodePixelWidth=size;
                    else img.DecodePixelHeight=size;
                    img.EndInit();img.Freeze();return img;
                }
            }
        }
        internal static BitmapSource Preview(string png)
        {
            if(string.IsNullOrEmpty(png))return null;
            try{return Decode(System.Convert.FromBase64String(png));}catch(Exception){return null;}
        }
        // Flatten transparency against the LCD's black background. Preserve
        // aspect ratio and use a single still frame for animated containers.
        static byte[] Pixels(BitmapSource source)
        {
            var pre=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);
            int w=pre.PixelWidth,h=pre.PixelHeight;
            if(w>Side||h>Side||w<1||h<1)throw new InvalidDataException("Check the image dimensions.");
            var pixels=new byte[w*h*4];
            pre.CopyPixels(pixels,w*4,0);
            var bgr=new byte[Side*Side*3];
            for(int y=0;y<h;y++)
            for(int x=0;x<w;x++){
                int start=(y*w+x)*4;
                int next=(((Side-h)/2+y)*Side+(Side-w)/2+x)*3;
                bgr[next]=pixels[start];bgr[next+1]=pixels[start+1];bgr[next+2]=pixels[start+2];
            }
            return bgr;
        }
        static byte[] Png(BitmapSource source)
        {
            using(var stream=new MemoryStream()){
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));encoder.Save(stream);
                return stream.ToArray();
            }
        }
        internal static string Prepare(byte[] bytes)
        {
            try{
                var raw=Pixels(Decode(bytes));
                var img=BitmapSource.Create(Side,Side,96,96,PixelFormats.Bgr24,null,raw,Side*3);
                return System.Convert.ToBase64String(Png(img));
            }catch(InvalidDataException){throw;}
            catch(Exception e){throw new InvalidDataException("Could not read the image. Choose a PNG or JPEG.",e);}
        }
        internal static byte[] Reduce(byte[] raw,int quality)
        {
            int side=new[]{196,196,196,147,98,56}[quality];
            int colors=new[]{256,256,128,64,32,16}[quality];
            var src=Decode(raw,side);
            if(src.PixelWidth!=side || src.PixelHeight!=side)throw new InvalidDataException("The icon must be square.");
            var palette=new BitmapPalette(src,colors);
            var indexed=new FormatConvertedBitmap(src,PixelFormats.Indexed8,palette,0);
            var img=new byte[side*side];indexed.CopyPixels(img,side,0);
            var full=new byte[Side*Side];
            for(int y=0;y<Side;y++)
            for(int x=0;x<Side;x++)full[y*Side+x]=img[(y*side/Side)*side+(x*side/Side)];
            return Png(BitmapSource.Create(Side,Side,96,96,PixelFormats.Indexed8,palette,full,Side));
        }
        internal static void Validate(Layout l)
        {
            var validated=new HashSet<string>();
            foreach(var p in l.Pages){
                for(int slot=0;slot<p.Keys.Length;slot++){
                    var k=p.Keys[slot];
                    try{
                        foreach(string pic in k.Steps.Select(x=>x.Badge).Concat(new[]{k.Icon})){
                            if(string.IsNullOrEmpty(pic)||!validated.Add(pic))continue;
                            byte[] png=System.Convert.FromBase64String(pic);
                            if(!GraphicsData.CompletePNG(png))throw new InvalidDataException("The PNG is incomplete or damaged.");
                            var b=Decode(png);
                            if(b.PixelWidth!=Side || b.PixelHeight!=Side)throw new InvalidDataException("The icon is corrupted.");
                            Pixels(b);
                        }
                    }catch(Exception e){
                        throw new InvalidDataException(p.Name+" · Button "+(slot+1)+" · Cannot read the icon. "+e.Message,e);
                    }
                }
                try{
                    ArtworkPacket.Build(p,Reduce,true);
                    ArtworkPacket.Build(p,Reduce,false);
                }catch(Exception e){throw new InvalidDataException(p.Name+" · Cannot prepare the display. "+e.Message,e);}
            }
        }
    }
}
