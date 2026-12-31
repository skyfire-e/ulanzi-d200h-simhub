using System;
using System.Linq;
using System.IO;
using System.Text;
using Vovania.Deck;
using System.Collections.Generic;
internal static class Tests
{
    internal static void Check(bool success,string msg){if(!success)throw new Exception(msg);}
    internal static void Main(string[] args)
    {
        var p=Layout.Preset();
        if(args.Length==1&&args[0]=="--hold-limit"){ShortcutTests.HoldLimit();return;}
        if(args.Length==1&&args[0]=="--shortcuts"){ShortcutTests.Test(p);return;}
        if(args.Length==2&&args[0]=="--upgrade-from"){ShortcutTests.Upgrade(p,Files.Read(args[1]));return;}
        if(args.Length==1&&args[0]=="--edition"){EditionTests.Test(p);Editing125.Test(p);return;}
        if(args.Length==1&&args[0]=="--regression123"){KeyboardTests.Test();Regression123.Test(p);return;}
        if(args.Length==1&&args[0]=="--reliability"){Reliability.Test(p);Regression122.Test(p);KeyboardTests.Test();Regression123.Test(p);return;}
        Console.WriteLine("Preset: "+p.Pages.Count+" pages; "+p.Icons+" icons; "+p.Hotkeys+" chords.");
        Check(p.Pages.Count==3 && p.Icons==37 && p.Used==37 && p.Hotkeys==32,"preset");
        var oldNames=Encoding.UTF8.GetString(Files.Resource("Vovania.json"))
            .Replace("\"name\":\"Page 1\"", "\"name\":\"Страница 1\"")
            .Replace("\"name\":\"Page 2\"", "\"name\":\"Страница 2\"")
            .Replace("\"name\":\"Page 3\"", "\"name\":\"Мои настройки\"");
        var upgraded=Layout.Read(Encoding.UTF8.GetBytes(oldNames));
        Check(upgraded.Pages.Select(page=>page.Name).SequenceEqual(new[]{"Page 1","Page 2","Мои настройки"}),
            "English built-in page names preserve custom names");
        if(args.Length>0&&args[0]=="--studio"&&args.Length!=2)throw new ArgumentException("Pass a Windows D200H export after --studio.");
        if(args.Length>0&&args[0]!="--studio"){
            int fallback=0;
            var q=new Studio(b=>{fallback++;return null;}).Import(args[0]);
            Console.WriteLine("Archive: "+q.Pages.Count+" pages; "+q.Icons+" icons; "+q.Hotkeys+" shortcuts. Unknown artwork: "+fallback);
            for(int j=0;j<3;j++)
            {
                var a=p.Pages[j];var b=q.Pages[j];
                Check(a.Id==b.Id && a.Profile==b.Profile && a.Name==b.Name && a.Mini==b.Mini,"page metadata "+j);
                for(int i=0;i<13;i++){
                    var k=a.Keys[i];var r=b.Keys[i];
                    string info=" on "+j+"/"+i;
                    Check(k.Icon==r.Icon && k.Label==r.Label,"artwork"+info);
                    Check(k.Steps.Count==r.Steps.Count,"steps"+info);
                    for(int t=0;t<k.Steps.Count;t++){
                        var x=k.Steps[t];var y=r.Steps[t];
                        Check(x.Kind==y.Kind && x.Value==y.Value && x.Args==y.Args && x.Badge==y.Badge&&
                            x.PressMs==y.PressMs&&x.HoldWhilePressed==y.HoldWhilePressed,"action "+t+info);
                    }
                }
            }
            Check(p.Home==q.Home && fallback==0,"preset mismatch");
        }
        Check(p.Pages[0].Keys[1].Label=="Fire Up" && p.Pages[0].Keys[1].Steps.Count==9,"Fire Up");
        foreach(var s in p.Pages.SelectMany(x=>x.Keys).SelectMany(x=>x.Steps).Where(x=>x.Kind=="keys"))Shortcuts.Parse(s.Value);
        Check(p.Pages[0].Keys[9].Steps.Single().Value==p.Pages[2].Id,"gearbox");
        Check(p.Pages[2].Keys[10].Steps.Single().Value==p.Home,"red");
        Check(p.Pages[2].Keys.Skip(11).All(x=>x.Empty),"blanks");
        EditionTests.Test(p);
        Editing125.Test(p);
        PacketTests.Test(p);
        KeyboardTests.Test();
        ShortcutTests.Test(p);
        StorageTests.Test(p,args);
        BehaviorTests.Test(p);
        RacingTests.Test(p);
        Reliability.Test(p);
        Regression122.Test(p);
        Regression123.Test(p);
        Console.WriteLine("Data tests passed");
    }
}
