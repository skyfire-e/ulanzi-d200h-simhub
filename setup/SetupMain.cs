using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("D200H for SimHub Setup")]
[assembly: AssemblyProduct("D200H for SimHub · "+Vovania.Deck.Files.Edition)]
[assembly: AssemblyVersion("1.2.5.0")]
[assembly: AssemblyFileVersion("1.2.5.0")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Vovania.Deck
{
    internal static class SetupProgram
    {
        [STAThread]
        static int Main(string[] args){
            try{
                if(!Environment.Is64BitOperatingSystem)throw new PlatformNotSupportedException("Windows 11 x64 is required.");
                if(args.Length==2&&args[0]==Deployment.Switch){
                    if(!Deployment.IsAdmin())throw new UnauthorizedAccessException("The installer needs permission to write the DLL.");
                    Deployment.WriteModule(args[1]);return 0;
                }
                using(var guard=new Mutex(true,@"Local\Vovania.D200H.SimHub.Setup",out bool owner)){
                    if(!owner)throw new InvalidOperationException("Setup is already open.");
                    if(args.Length>1)throw new InvalidOperationException("Drop one Ulanzi export file onto the installer.");
                    var app=new Application();
                    app.DispatcherUnhandledException+=(o,e)=>{
                        e.Handled=true;
                        MessageBox.Show(e.Exception.GetBaseException().Message,Files.SetupName,MessageBoxButton.OK,MessageBoxImage.Warning);
                    };
                    return app.Run(new SetupWindow(args.Length==1?args[0]:null));
                }
            }catch(Exception e){
                MessageBox.Show(e.GetBaseException().Message,Files.SetupName,MessageBoxButton.OK,MessageBoxImage.Warning);
                return 1;
            }
        }
    }
}
