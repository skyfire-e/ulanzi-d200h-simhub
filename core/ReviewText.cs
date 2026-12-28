using System;
using System.Text;
using System.Linq;

namespace Vovania.Deck
{
    // Setup and imported profiles must also disclose shortcuts on buttons
    // without an app or a SimHub action. Local edits keep the compact review.
    internal static class ReviewText
    {
        internal static string Describe(Layout l,bool includeShortcuts=true)
        {
            var result=new StringBuilder();
            if(l.PublishInputs)result.AppendLine("All 13 physical button inputs are also sent to SimHub.");
            foreach(var p in l.Pages)for(int i=0;i<13;i++){
                var k=p.Keys[i];
                if(!k.Steps.Any(x=>(includeShortcuts&&x.Kind=="keys")||x.Kind=="app"||x.Kind=="url"||x.Kind=="hub"||x.Kind=="input"||x.Kind=="hold"||x.Kind=="ab9"))continue;
                result.Append(p.Name).Append("   /   Button ").Append(i+1);
                if(k.Label!="")result.Append("   /   ").Append(k.Label);
                if(k.Confirm)result.Append("   /   Hold 0.8 s, then release");
                result.AppendLine();
                for(int j=0;j<k.Steps.Count;j++){
                    var op=k.Steps[j];
                    result.Append("   ").Append(j+1).Append(". ");
                    if(op.Kind=="app"){
                        if(op.NeedsLocation)result.Append(op.Optional?"Location optional · ":"Location required · ");
                        string path=op.IsHub?"SimHub":op.NeedsLocation?op.ProgramName:op.Value;
                        result.Append(Environment.ExpandEnvironmentVariables(path??"").Replace('/','\\'));
                        if(!string.IsNullOrEmpty(op.Args))result.Append("   ·   Arguments  ").Append(op.Args);
                        if(op.IsHub)result.Append("   ·   already running, step skipped");
                        else if(op.Optional)result.Append("   ·   skip if missing");
                    }else if(op.Kind=="url")result.Append(op.Value);
                    else if(op.Kind=="keys"){
                        result.Append("Keys  ").Append(op.Value).Append("   ·   ").Append(op.PulseMs)
                            .Append(" ms   ·   ").Append(string.IsNullOrEmpty(p.OnlyIn)?"Active window":p.OnlyIn);
                    }else result.Append(op.Title(l));
                    result.AppendLine();
                }
                result.AppendLine();
            }
            return result.ToString();
        }
    }
}
