using System;
using System.IO;
using System.Linq;
using Vovania.Deck;
using static Tests;

internal static class Editing125
{
    internal static void Test(Layout source){
        var model=source.Copy();
        var original=model.Bytes();
        var fire=model.Find(model.Home).Keys[1];
        var apps=fire.Steps.Where(op=>op.Kind=="app"&&!op.IsHub).ToArray();
        var icons=apps.Select(s=>s.Badge).ToArray();
        var paths=apps.Select(s=>s.Value).ToArray();
        Check(apps.Length==4&&icons.All(icon=>!string.IsNullOrEmpty(icon)),"the four launch steps have badges");
        var old=fire.Copy();
        old.Steps[0].Badge=null;
        old.Steps[0].Value=@"D:\Games\"+apps[0].ProgramName.ToUpperInvariant();
        Check(AppPathEdit.DisplayBadge(old,0)==icons[0]&&old.Steps[0].Badge==null,
            "display a lost 1.2.4 badge without changing the saved layout");
        old.Label="Custom";
        Check(AppPathEdit.DisplayBadge(old,0)==null,"no fallback for a renamed button");
        old.Label=fire.Label;old.Icon=icons[1];
        Check(AppPathEdit.DisplayBadge(old,0)==null,"no fallback for a custom button");
        old.Icon=fire.Icon;old.Steps[0].Value=@"D:\Games\"+apps[1].ProgramName;
        Check(AppPathEdit.DisplayBadge(old,0)==null,"do not borrow a badge from a different position");
        old.Steps[0].Value=@"D:\Games\Other.exe";
        Check(AppPathEdit.DisplayBadge(old,0)==null,"no fallback for a different program");
        old.Steps[0].Value=apps[0].Value;old.Steps[0].Badge=icons[1];
        Check(AppPathEdit.DisplayBadge(old,0)==icons[1],"an explicit icon takes priority");
        var draft=new SetupDraft();
        bool NoQuestion()=>throw new Exception("Clean setup must not ask about unsaved files.");
        Check(draft.Replace(model,NoQuestion)&&!draft.HasChanges,"initial source");
        for(int i=0;i<apps.Length;i++){
            string next=@"D:\Applications\"+apps[i].ProgramName.ToUpperInvariant();
            draft.Locate(apps[i],next);
            Check(draft.HasChanges&&apps[i].Value==next&&apps[i].Badge==icons[i],"locate the original program in a new folder");
        }
        byte[] chosen=draft.Data.Bytes();
        var roundtrip=Layout.Read(chosen).Find(model.Home).Keys[1];
        Check(roundtrip.Steps.Select(x=>x.Badge).SequenceEqual(fire.Steps.Select(x=>x.Badge)),
            "all launch and wait badges survive serialization");
        Check(roundtrip.Icon==fire.Icon&&roundtrip.Label=="Fire Up","panel artwork stays unchanged");
        int asks=0;
        var replacement=source.Copy();
        Check(!draft.Replace(replacement,()=>{asks++;return false;})&&asks==1&&draft.Data==model&&
            draft.Data.Bytes().SequenceEqual(chosen)&&draft.HasChanges,"declining a layout switch preserves all choices");
        try{
            draft.Replace(Layout.Read(new byte[]{1}),NoQuestion);
            throw new Exception("A corrupt import must fail");
        }catch(InvalidDataException){}
        Check(draft.Data==model&&draft.HasChanges&&draft.Data.Bytes().SequenceEqual(chosen),"failed import keeps the draft");
        draft.Locate(apps[0],@"D:\Applications\Alternative.exe");
        Check(apps[0].Badge==null,"a different program cannot inherit an old icon");
        for(int i=0;i<apps.Length;i++)draft.Locate(apps[i],paths[i]);
        Check(!draft.HasChanges&&original.SequenceEqual(model.Bytes()),"restoring every choice clears pending edits");
        var synthetic=new Op{Kind="app",Value="C:/Tools/Sample.exe",Badge=icons[0]};
        var entry=new AppPathEdit(synthetic);
        entry.Locate(@"c:\tools\SAMPLE.EXE");
        Check(synthetic.Value=="C:/Tools/Sample.exe"&&!entry.Changed,"same location keeps its original serialization");
        entry.Set("");entry.Set(@"D:\Games\Sam");
        Check(synthetic.Badge==null,"hide artwork while the filename differs");
        entry.Set(@"D:\Games\SAMPLE.exe");
        Check(synthetic.Badge==icons[0]&&entry.Changed,"restore artwork after a multi-character edit");
        var link=new Op{Kind="app",Value=@"D:\Old\Sample.lnk",Badge=icons[1]};
        var shortcut=new AppPathEdit(link);
        shortcut.Set(@"D:\New\Sample.lnk");
        Check(link.Badge==null,"a moved shortcut can refer to another executable");
        shortcut.Set(@"D:\Old\Sample.lnk");
        Check(link.Badge==icons[1]&&!shortcut.Changed,"restore an unchanged shortcut");
        draft.Locate(apps[2],@"C:\Selected\Tool.exe");
        Check(draft.Replace(replacement,()=>{asks++;return true;})&&asks==2&&draft.Data==replacement&&
            !draft.HasChanges&&draft.Data.Bytes().SequenceEqual(original),"a confirmed source switch drops only the draft");
        Check(draft.Replace(source.Copy(),NoQuestion),"no repeated prompt after replacement");
        Console.WriteLine("Path edits: Fire Up artwork, manual input, shortcut identity, cancelled and failed source switches OK.");
    }
}
