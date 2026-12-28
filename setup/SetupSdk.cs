using System;
using System.IO;
using System.Collections.Generic;

namespace Vovania.Deck
{
    internal sealed class SdkCheck
    {
        internal readonly string Message;
        internal readonly bool Blocked;
        SdkCheck(string message,bool blocked=false){Message=message;Blocked=blocked;}
        internal static readonly SdkCheck Unknown=new SdkCheck("Could not validate all SDK methods. The plugin targets SimHub 9.13.15.");
        internal void Require(){
            if(Blocked)throw new IOException(Message);
        }

        // Passing this check establishes only the presence of the public
        // names and parameter counts used by this build, not binary compatibility.
        static readonly Dictionary<string,Dictionary<string,int>> Required=new Dictionary<string,Dictionary<string,int>>{
            {"IPlugin",new Dictionary<string,int>{{"Init",1},{"End",1},{"set_PluginManager",1}}},
            {"IInputPlugin",null},
            {"IWPFSettings",new Dictionary<string,int>{{"GetWPFSettingsControl",1}}},
            {"IWPFSettingsV2",new Dictionary<string,int>{{"get_PictureIcon",0},{"get_LeftMenuTitle",0}}},
            {"IPluginExtensions",new Dictionary<string,int>{{"AddAction",4},{"AttachDelegate",3}}},
            {"PluginManager",new Dictionary<string,int>{
                {"TriggerInput",3},{"TriggerInputPress",2},{"TriggerInputRelease",2},
                {"TriggerAction",1},{"AddInput",2},{"GetPropertyValue",1}}},
            {"PressType",null},{"PluginAuthorAttribute",null},{"PluginDescriptionAttribute",null},{"PluginNameAttribute",null}
        };
        static SdkCheck Missing(string name)=>new SdkCheck("The SDK is missing "+name+". Update SimHub or select another installation.",true);
        internal static SdkCheck Inspect(Func<string,Func<string,int,bool>> find){
            bool uncertain=false;
            foreach(var item in Required){
                Func<string,int,bool> hasMethod;
                try{hasMethod=find("SimHub.Plugins."+item.Key);}
                catch(Exception){uncertain=true;continue;}
                if(hasMethod==null)return Missing(item.Key);
                if(item.Value==null)continue;
                foreach(var method in item.Value){
                    try{
                        if(!hasMethod(method.Key,method.Value))
                            return Missing(item.Key+"."+method.Key+" ("+method.Value+(method.Value==1?" parameter)":" parameters)"));
                    }catch(Exception){uncertain=true;}
                }
            }
            return uncertain?Unknown:new SdkCheck("");
        }
    }
}
