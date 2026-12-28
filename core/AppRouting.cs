using System;
using System.Linq;

namespace Vovania.Deck
{
    // Called only by the USB worker. An opt-in foreground link is a single
    // entry action. A manual gearbox page stays selected within the same app.
    internal sealed class AppRouting
    {
        Layout document;
        bool linked,observed;
        Sheet pending;
        Request atEntry;
        IntPtr candidate;
        long changedAt,next;
        string lastPage;
        internal bool Due(Layout layout,long now)
        {
            if(document!=layout){
                document=layout;linked=layout.Pages.Any(p=>!string.IsNullOrEmpty(p.ActivateFor));
                candidate=IntPtr.Zero;observed=false;next=0;lastPage=null;pending=null;atEntry=null;
            }
            if(!linked||now<next)return false;
            next=now+200;
            return true;
        }
        internal Sheet Observe(IBackend host,Request screen,long now)
        {
            IntPtr window=host.Foreground();
            // Count a refused pending link as observed before changing the
            // candidate. The same app may replace its window during redraw.
            if(pending!=null&&screen!=atEntry)Applied();
            if(window!=candidate){
                candidate=window;changedAt=now;observed=false;pending=null;atEntry=screen;return null;
            }
            if(observed)return pending;
            if(window==IntPtr.Zero||now-changedAt<400)return null;
            // Keep only the matching page ID. Never collect window titles,
            // process paths or a history of applications.
            var name=host.ForegroundApp(window);
            if(name==null||window!=host.Foreground())return null;
            observed=true;
            var target=screen.Document.Pages.FirstOrDefault(p=>string.Equals(name,p.ActivateFor,StringComparison.OrdinalIgnoreCase));
            if(target==null){lastPage=null;return null;}
            if(lastPage==target.Id)return null;
            pending=target;
            // A newer page request wins, even while the foreground app is
            // stabilizing or the panel is still busy with a prior hold.
            if(screen!=atEntry)Applied();
            return pending;
        }
        internal void Applied(){
            lastPage=pending?.Id;
            pending=null;
        }
    }
}
