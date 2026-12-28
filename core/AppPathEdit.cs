using System;

namespace Vovania.Deck
{
    // One edit can span many TextChanged events. Always compare against the
    // starting program, even after an incomplete edit hid its step icon.
    internal sealed class AppPathEdit
    {
        // Some earlier editors discarded the step image on any path edit.
        // Match the built-in button and position before borrowing artwork.
        // The saved layout is never modified by this display fallback.
        static readonly Lazy<KeyDef> fireUp=new Lazy<KeyDef>(()=>{
            var preset=Layout.Preset();
            return preset.Find(preset.Home).Keys[1];
        });
        internal static string DisplayBadge(KeyDef key,int index){
            var op=key.Steps[index];
            if(!string.IsNullOrEmpty(op.Badge)||op.Kind!="app"||key.Label!="Fire Up"||
                string.IsNullOrEmpty(key.Icon))return op.Badge;
            var template=fireUp.Value;
            if(key.Icon!=template.Icon||key.Steps.Count!=template.Steps.Count)return null;
            var expected=template.Steps[index];
            return expected.Kind=="app"&&string.Equals(expected.ProgramName,op.ProgramName,
                StringComparison.OrdinalIgnoreCase)?expected.Badge:null;
        }

        readonly Op step;
        readonly string original,program,badge;
        internal AppPathEdit(Op step){
            if(step==null||step.Kind!="app")throw new ArgumentException("Choose a launch step.");
            this.step=step;
            original=step.Value??"";
            program=step.ProgramName;
            badge=step.Badge;
        }
        static bool SamePath(string a,string b)=>string.Equals(
            a.Replace('/','\\'),b.Replace('/','\\'),StringComparison.OrdinalIgnoreCase);
        internal bool Changed=>!SamePath(original,step.Value??"")||step.Badge!=badge;
        internal void Locate(string value){
            Set(value);
            // Do not rotate a valid backup for a different spelling of the
            // same path returned by the Windows file picker.
            if(!Changed)step.Value=original;
        }
        internal void Set(string value){
            step.Value=value??"";
            // A shortcut of the same name can point to a different target.
            // Keep its badge only if the entire shortcut path is unchanged.
            bool sameExe=Commands.ValidProgramName(program)&&
                string.Equals(program,step.ProgramName,StringComparison.OrdinalIgnoreCase);
            step.Badge=(sameExe||SamePath(original,step.Value))?badge:null;
        }
    }
}
