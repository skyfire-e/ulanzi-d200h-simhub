using System;
using System.IO;
using System.Linq;
using System.Threading;
using Vovania.Deck;
using static Tests;

internal static class EditionTests
{
    static void RequiresLocation(Action run,string name){
        try{run();}
        catch(FileNotFoundException e){
            Check(e.Message.Contains(name),"location message identifies the missing program");
            return;
        }
        throw new Exception("Unconfigured launch must stop before starting a program.");
    }
    internal static void Test(Layout source){
        var doc=source.Copy();
        var home=doc.Find(doc.Home);
        var game=home.Keys[0];
        var fire=home.Keys[1];
        var apps=doc.Pages.SelectMany(p=>p.Keys).SelectMany(k=>k.Steps).Where(s=>s.Kind=="app").ToArray();
        var names=new[]{"iRacingUI.exe","irSidekickLivery.exe","garage61-launcher.exe","PimaxClient.exe","sc-tuner.exe","SimHubWPF.exe"};
        Check(apps.Select(x=>x.ProgramName).SequenceEqual(names),"launch order and names");
        Check(apps.All(x=>!x.Optional&&string.IsNullOrEmpty(x.Args))&&apps.Last().IsHub,"no automatic skips except the running host");
        Check(apps.All(x=>Files.IsPersonal?x.SuggestedExe==null&&x.Value!=x.ProgramName:x.Value==""&&x.ProgramName==x.SuggestedExe),
            "preset paths must match the selected edition");
        Check(Files.IsPersonal||apps.Count(x=>x.NeedsLocation)==5,"one game and four launch targets require locations");
        var review=ReviewText.Describe(doc);
        Check(review.Contains("Shift+F10")&&review.Contains("Ctrl+Alt+T")&&review.Contains("20 ms")&&!review.Contains("70 ms")&&
            !ReviewText.Describe(doc,false).Contains("Shift+F10"),"show keyboard-only actions when importing a layout");
        doc.Pages[2].OnlyIn="race.exe";doc.Pages[2].Keys[0].Confirm=true;
        doc.PublishInputs=true;
        review=ReviewText.Describe(doc);
        Check(review.Contains("race.exe")&&review.Contains("Hold 0.8 s")&&review.Contains("13 physical"),"review restrictions and input publishing");
        for(int i=0;i<apps.Length;i++){apps[i].Value="";apps[i].SuggestedExe=names[i];}
        var panel=new Simulator();
        var issues=Commands.Problems(doc,panel);
        Check(issues.Count==5&&issues.All(p=>p.Blocks)&&issues.Count(p=>p.Slot==1)==4,"only unresolved launch steps need repair");
        RequiresLocation(()=>Commands.Run(doc,game,panel,null,CancellationToken.None),names[0]);
        RequiresLocation(()=>Commands.Run(doc,fire,panel,null,CancellationToken.None),names[1]);
        Check(panel.events.IsEmpty,"bare names never launch through the working directory or PATH");
        Commands.Run(doc,doc.Pages[2].Keys[0],panel,null,CancellationToken.None);
        Check(panel.presses==1,"unconfigured launch buttons cannot block other shortcuts");
        apps[0].Value=@"D:\Games\Demo.exe";
        for(int i=1;i<=3;i++)apps[i].Value=@"D:\Tools\"+i+".exe";
        RequiresLocation(()=>Commands.Run(doc,fire,panel,null,CancellationToken.None),names[4]);
        Check(!panel.events.Any(s=>s.StartsWith("open:")),"last required path missing prevents all app launches");
        apps[4].Optional=true;
        Check(Commands.Problems(doc,panel).Single().Optional,"missing optional app can be skipped");
        apps[4].Value="bad.exe";
        try{Commands.Run(doc,fire,panel,null,CancellationToken.None);throw new Exception("Invalid path bypassed review");}
        catch(FormatException e){Check(e.Message.Contains("local EXE"),"relative filenames stay invalid");}
        apps[4].Value="";apps[4].Args="--option";
        try{Commands.Run(doc,fire,panel,null,CancellationToken.None);throw new Exception("Arguments without a selected file");}
        catch(FormatException e){Check(e.Message.Contains("arguments"),"a missing path cannot hide launch arguments");}
        Check(!panel.events.Any(s=>s.StartsWith("open:")),"bad paths and arguments never advance the macro");
        apps[4].Args="";
        var saved=doc.Copy();
        var host=new Simulator();
        int omitted=Commands.Run(saved,saved.Find(saved.Home).Keys[1],host,null,CancellationToken.None);
        Check(omitted==1&&host.events.SequenceEqual(new[]{"open:1.exe","open:2.exe","open:3.exe"}),
            "save and restore configured paths without launching the host or optional placeholder");
        Console.WriteLine("Edition: "+Files.Edition+" · preset, path selection, preflight, shortcut review and optional steps OK.");
    }
}
