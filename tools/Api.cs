using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Collections.Immutable;
using System.Collections.Generic;
using Vovania.Deck;

internal sealed class Info: ISignatureTypeProvider<string,int>
{
    public string GetArrayType(string e, ArrayShape shape)=>e+"[]";
    public string GetByReferenceType(string e)=>"ref "+e;
    public string GetFunctionPointerType(MethodSignature<string> sig)=>"fn";
    public string GetGenericInstantiation(string g,ImmutableArray<string> a)=>g+"<"+String.Join(",",a)+">";
    public string GetGenericMethodParameter(int x,int i)=>"M"+i;
    public string GetGenericTypeParameter(int x,int i)=>"T"+i;
    public string GetModifiedType(string m,string e,bool req)=>e;
    public string GetPinnedType(string t)=>t;
    public string GetPointerType(string t)=>t+"*";
    public string GetPrimitiveType(PrimitiveTypeCode t)=>t.ToString();
    public string GetSZArrayType(string t)=>t+"[]";
    public string GetTypeFromDefinition(MetadataReader m, TypeDefinitionHandle h,byte k){var t=m.GetTypeDefinition(h);return m.GetString(t.Namespace)+"."+m.GetString(t.Name);}
    public string GetTypeFromReference(MetadataReader m, TypeReferenceHandle h,byte k){var t=m.GetTypeReference(h);return m.GetString(t.Namespace)+"."+m.GetString(t.Name);}
    public string GetTypeFromSpecification(MetadataReader m,int ctx,TypeSpecificationHandle h,byte k)=>m.GetTypeSpecification(h).DecodeSignature(this,ctx);
    string Full(MetadataReader m,EntityHandle h) {
       switch(h.Kind){case HandleKind.TypeDefinition:return GetTypeFromDefinition(m,(TypeDefinitionHandle)h,0);
       case HandleKind.TypeReference:return GetTypeFromReference(m,(TypeReferenceHandle)h,0);
       default:return h.Kind.ToString();}
    }
    void Read(string file){
        using(var stream=File.OpenRead(file))
        using(var pe=new PEReader(stream)){
            var m=pe.GetMetadataReader();
            var a=m.GetAssemblyDefinition();
            Console.WriteLine("Assembly: "+m.GetString(a.Name)+" "+a.Version+" key "+m.GetBlobBytes(a.PublicKey).Length);
            Console.WriteLine("Local refs: "+string.Join(" ",m.AssemblyReferences.Select(r=>m.GetAssemblyReference(r)).Where(r=>!m.GetString(r.Name).StartsWith("System")).Select(r=>m.GetString(r.Name)+":"+r.Version)));
            foreach(var h in m.TypeDefinitions){
                var t=m.GetTypeDefinition(h);
                var n=m.GetString(t.Name);
                if(!new[]{"IPlugin","IWPFSettingsV2","IWPFSettings","IInputPlugin","PluginManager","PluginExtensions","IPluginV2","PressType","D200HPlugin","PluginNameAttribute","PluginAuthorAttribute","PluginDescriptionAttribute"}.Contains(n) && !n.EndsWith("PluginExtensions"))continue;
                Console.WriteLine("Type "+m.GetString(t.Namespace)+"."+n);
                foreach(var i in t.GetInterfaceImplementations()) Console.WriteLine("   : "+Full(m,m.GetInterfaceImplementation(i).Interface));
                foreach(var method in t.GetMethods()){
                    var x=m.GetMethodDefinition(method); string name=m.GetString(x.Name);
                    if((x.Attributes&MethodAttributes.MemberAccessMask)!=MethodAttributes.Public)continue;
                    if(n=="PluginManager" || n.EndsWith("Extensions")){
                        if(!new[]{"Action","Input","Property","Attach","GetName"}.Any(s=>name.Contains(s)))continue;
                    }
                    var sig=x.DecodeSignature(this,0);
                    var required=x.GetParameters().Select(ph=>m.GetParameter(ph)).Count(o=>o.SequenceNumber>0 && (o.Attributes&ParameterAttributes.Optional)==0);
                    Console.WriteLine("    "+sig.ReturnType+" "+name+"("+string.Join(", ",sig.ParameterTypes)+") "+required);
                }
            }
        }
    }
    void CheckSdk(string file){
        using(var stream=File.OpenRead(file))
        using(var pe=new PEReader(stream)){
            var m=pe.GetMetadataReader();
            if(m.GetString(m.GetAssemblyDefinition().Name)!="SimHub.Plugins")throw new InvalidDataException("Expected SimHub.Plugins.dll");
            var sdk=SdkCheck.Inspect(fullName=>{
                foreach(var h in m.TypeDefinitions){
                    var type=m.GetTypeDefinition(h);
                    if(m.GetString(type.Namespace)+"."+m.GetString(type.Name)!=fullName)continue;
                    if((type.Attributes&TypeAttributes.VisibilityMask)!=TypeAttributes.Public)return null;
                    return (name,arity)=>type.GetMethods().Select(method=>m.GetMethodDefinition(method)).Any(method=>
                        (method.Attributes&MethodAttributes.MemberAccessMask)==MethodAttributes.Public&&
                        m.GetString(method.Name)==name&&method.DecodeSignature(this,0).ParameterTypes.Length==arity);
                }
                return null;
            });
            if(sdk.Message!="")throw new InvalidDataException(sdk.Message);
            Console.WriteLine("SimHub.Plugins "+m.GetAssemblyDefinition().Version+" · setup SDK names and parameter counts verified.");
        }
    }
    static void Main(string[] args){
        var p=new Info();
        if(args.Length==2&&args[0]=="--check"){p.CheckSdk(args[1]);return;}
        foreach(string file in args)p.Read(file);
    }
}
