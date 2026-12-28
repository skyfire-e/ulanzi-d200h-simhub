using System;
using System.Collections.Generic;
using System.Linq;

namespace Vovania.Deck
{
    // Keep unsaved path choices separate from file revisions and the DLL
    // transaction. Never replace the current draft on a failed or declined load.
    internal sealed class SetupDraft
    {
        readonly Dictionary<Op,AppPathEdit> edits=new Dictionary<Op,AppPathEdit>();
        internal Layout Data{get;private set;}
        internal bool HasChanges=>edits.Values.Any(e=>e.Changed);
        internal void Locate(Op step,string path){
            if(!edits.TryGetValue(step,out var edit)){
                edit=new AppPathEdit(step);
                edits.Add(step,edit);
            }
            edit.Locate(path);
        }
        internal bool Replace(Layout next,Func<bool> confirm){
            if(next==null)throw new ArgumentNullException(nameof(next));
            if(HasChanges&&!confirm())return false;
            Data=next;edits.Clear();
            return true;
        }
    }
}
