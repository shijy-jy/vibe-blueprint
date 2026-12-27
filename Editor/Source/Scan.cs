using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace VibeBlueprint.Source
{
    // No Roslyn assembly, user project DLL or analyzer is loaded into this process for indexing.
    public static class Scan {
        public static string Cache=>Path.GetFullPath("Library/VibeBlueprint/Index04");
        public static string Data=>EditorApplication.applicationContentsPath;
        static string Runtime=>Path.Combine(Data,"NetCoreRuntime","dotnet.exe");
        static string Roslyn=>Path.Combine(Data,"DotNetSdkRoslyn");
        public static string Worker=>Path.Combine(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Scan).Assembly).resolvedPath,"Analyzer~","VibeIndex.dll");
        public static string Platform=>EditorUserBuildSettings.activeBuildTarget+" / "+SystemInfo.graphicsDeviceType+" / Unity "+Application.unityVersion;
        public static bool Supported(string file){
            switch(Path.GetExtension(file).ToLowerInvariant()){
                case ".cs":case ".shader":case ".hlsl":case ".compute":case ".cginc":case ".hlsli":return true;
                default:return false;
            }
        }
        public static string Unify(string file)=>file.Replace('\\','/');
        static bool Valid(string path)=>!string.IsNullOrEmpty(path)&&!Path.IsPathRooted(path)&&!path.Contains(":")&&!path.Contains("\\")&&!path.Split('/').Any(k=>k==".."||k==""||k==".");
        public static string Disk(string path){
            if(!Valid(path)||!Supported(path))return null;
            if(path.StartsWith("Assets/"))return Path.GetFullPath(path);
            if(path.StartsWith("Builtin/"))return Path.Combine(Data,"CGIncludes",path.Substring(8));
            if(path.StartsWith("Packages/")){
                var pack=UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path);
                if(pack!=null&&path.StartsWith(pack.assetPath+"/"))return Path.Combine(pack.resolvedPath,path.Substring(pack.assetPath.Length+1));
            }
            return null;
        }
        static string Local(string path){
            var rel=Unify(Path.GetFullPath(path));
            var root=Unify(Path.GetFullPath("." )).TrimEnd('/')+"/";
            return rel.StartsWith(root,StringComparison.OrdinalIgnoreCase)?rel.Substring(root.Length):rel;
        }
        public static IndexRequest Manifest(string folder,string keywords){
            Item.Require(Valid(folder)&&(folder=="Assets"||folder.StartsWith("Assets/"))&&Directory.Exists(folder),"请选择 Assets 中的目录");
            var r=new IndexRequest{root=Path.GetFullPath("."),folder=folder,keywords=keywords.Trim(),platform=Platform,ticket=Item.Key(),builtin=Path.Combine(Data,"CGIncludes")};
            foreach(var p in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
                r.packages.Add(new Unit{path=p.assetPath,disk=p.resolvedPath});
            var paths=new HashSet<string>(AssetDatabase.GetAllAssetPaths().Where(x=>x.StartsWith("Assets/")&&Supported(x)&&File.Exists(x)),StringComparer.OrdinalIgnoreCase);
            // Also enumerate text assets Unity has not yet imported, notably .hlsli.
            var dirs=new Stack<string>();dirs.Push("Assets");
            while(dirs.Count>0){
                string dir=dirs.Pop();
                foreach(var sub in Directory.EnumerateDirectories(dir)){
                    var name=Path.GetFileName(sub);
                    if(!name.StartsWith(".")&&!name.EndsWith("~")&&(File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0)dirs.Push(sub);
                }
                foreach(var file in Directory.EnumerateFiles(dir))if(Supported(file))paths.Add(Unify(file));
            }
            foreach(var path in paths)r.units.Add(new Unit{path=path,disk=Path.GetFullPath(path),guid=AssetDatabase.AssetPathToGUID(path)});
            foreach(var a in CompilationPipeline.GetAssemblies(AssembliesType.Editor)){
                if(!a.sourceFiles.Any(x=>Local(x).StartsWith(folder+"/",StringComparison.OrdinalIgnoreCase)))continue;
                r.groups.Add(new CompilationGroup{name=a.name,files=a.sourceFiles.Select(Local).ToArray(),
                    refs=a.allReferences.Select(x=>Path.GetFullPath(x)).ToArray(),symbols=a.defines,options=a.compilerOptions.AllowUnsafeCode?"unsafe":""});
            }
            return r;
        }
        public static JobHandle Begin(IndexRequest request){
            Directory.CreateDirectory(Cache);
            var prefix=Path.Combine(Cache,request.ticket);
            var input=prefix+".json";
            File.WriteAllText(input,JsonUtility.ToJson(request),new UTF8Encoding(false));
            var job=new JobHandle{file=prefix+".result",request=request};
            string Quote(string val)=>"\""+val+"\"";
            Item.Require(File.Exists(Worker)&&File.Exists(Runtime),"需要带 NetCoreRuntime 和 Roslyn 的 Unity 2022.3 Windows 编辑器及完整插件。");
            var args="exec --runtimeconfig "+Quote(Path.Combine(Roslyn,"csc.runtimeconfig.json"))+" "+Quote(Worker)+" "+Quote(Roslyn)+" "+Quote(input)+" "+Quote(job.file);
            var info=new ProcessStartInfo(Runtime,args){CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=Cache};
            info.EnvironmentVariables["DOTNET_CLI_TELEMETRY_OPTOUT"]="1";
            job.process=Process.Start(info);
            return job;
        }
        public sealed class JobHandle : IDisposable {
            internal Process process;
            internal string file;
            internal IndexRequest request;
            public bool Done=>process.HasExited;
            public string Step {get{try{return File.ReadAllText(file+".step");}catch{return "准备程序集与文件";}}}
            public SourceMap Finish(){
                Item.Require(Done,"索引尚未完成");
                if(process.ExitCode!=0)throw new InvalidDataException(File.Exists(file+".error")?File.ReadAllText(file+".error"):"分析器退出 "+process.ExitCode);
                var data=JsonUtility.FromJson<Catalog>(File.ReadAllText(file));
                Item.Require(data.ticket==request.ticket&&data.platform==Platform,"结果不属于本次平台或请求");
                return new SourceMap(data);
            }
            public void Dispose(){
                if(process!=null){
                    if(!Done)try{process.Kill();}catch(InvalidOperationException){}
                    process.Dispose();process=null;
                }
                foreach(string path in new[]{file,file+".tmp",file+".step",file+".error",Path.ChangeExtension(file,"json")})
                    try{if(File.Exists(path))File.Delete(path);}catch(IOException){}
            }
        }
        public static SourceMap Blocking(string folder,string keywords=""){
            using(var job=Begin(Manifest(folder,keywords))){
                if(!job.process.WaitForExit(180000))throw new TimeoutException("分析器超过三分钟");
                return job.Finish();
            }
        }
    }

    [InitializeOnLoad] public static class IndexSession {
        public static SourceMap Map {get; private set;}
        public static string Status {get; private set;}="选择学习范围后开始扫描。源码只读，索引留在本机。";
        public static bool Busy=>job!=null||verify!=null;
        public static bool Stale {get; private set;}
        static Scan.JobHandle job;
        static Task<List<string>> verify;
        static SourceMap pending;
        static string scope="",symbols="";
        static double last;
        static bool changed;
        const string key="VBP04.scan.";
        public static int Count{get;private set;}
        public static event Action Changed;
        static IndexSession(){
            EditorApplication.update+=Tick;
            AssemblyReloadEvents.beforeAssemblyReload+=Stop;
            EditorApplication.quitting+=Stop;
            EditorApplication.delayCall+=Resume;
        }
        static void Resume(){
            var dir=SessionState.GetString(key+"folder","");
            if(dir!=""&&Directory.Exists(dir)&&Map==null&&!Busy&&!Application.isBatchMode)Start(dir,SessionState.GetString(key+"macros",""));
        }
        static void Stop(){job?.Dispose();job=null;pending=null;verify=null;}
        public static void Cancel(){
            Stop();SessionState.EraseString(key+"folder");Status="已停止 · 沿用上次完整结果，未覆盖笔记";Changed?.Invoke();
        }
        public static void Start(string folder,string keywords){
            Stop();changed=false;
            try{
                var request=Scan.Manifest(folder,keywords);scope=folder;symbols=keywords;
                Count=request.units.Count(u=>u.path.StartsWith(folder+"/",StringComparison.OrdinalIgnoreCase));
                job=Scan.Begin(request);
                SessionState.SetString(key+"folder",folder);SessionState.SetString(key+"macros",keywords);
                Status=scope+" · 正在读取 "+Count+" 份文件，未完成前显示旧结果";
            }catch(Exception e){Status="未更新 · "+e.Message;}
            Changed?.Invoke();
        }
        public static SourceMap RefreshNow(string folder,string keywords=""){
            Stop();scope=folder;symbols=keywords;changed=false;
            var ready=Scan.Blocking(folder,keywords);
            Map=ready;Stale=false;Status=folder+" · "+Map.db.files.Count+" 份含依赖 · "+Map.db.platform;
            Changed?.Invoke();return ready;
        }
        public static void Check(){
            if(!Busy&&Map!=null){changed=false;Verify(Map);}
        }
        static void Verify(SourceMap m){
            var files=m.db.files.Select(x=>(x.path,disk:Scan.Disk(x.path),x.stamp)).ToArray();
            var dir=m.db.folder;var platform=Scan.Platform;
            var now=AssetDatabase.GetAllAssetPaths().Where(x=>x.StartsWith(dir+"/")&&Scan.Supported(x)).Except(files.Select(x=>x.path),StringComparer.OrdinalIgnoreCase).ToArray();
            verify=Task.Run(()=>{
                var list=now.ToList();
                if(platform!=m.db.platform)list.Add("目标平台已变化");
                foreach(var z in files)try{
                    if(z.disk==null||!File.Exists(z.disk)||SourceMap.Stamp(z.disk)!=z.stamp)list.Add(z.path);
                }catch(Exception){list.Add(z.path);}
                return list;
            });
        }
        public static void Notify(IEnumerable<string> paths){
            if(scope==""||!paths.Any(path=>Scan.Supported(path)&&(path.StartsWith(scope+"/")||Map?.File(path)!=null||path.EndsWith(".cs"))))return;
            changed=Stale=true;last=EditorApplication.timeSinceStartup;Status="文件有变化 · 等待导入结束";
        }
        static void Tick(){
            try {
                if(job!=null){
                    if(!job.Done){
                        if(EditorApplication.timeSinceStartup-last>.25){last=EditorApplication.timeSinceStartup;Status=scope+" · "+Count+" 份 · "+job.Step;Changed?.Invoke();}
                        return;
                    }
                    using(var finished=job){job=null;pending=finished.Finish();}
                    Verify(pending);
                }
                if(verify!=null&&verify.IsCompleted){
                    var result=verify;verify=null;
                    var delta=result.GetAwaiter().GetResult();
                    if(delta.Count>0||changed){
                        Stale=true;pending=null;Status="快照过期 · "+string.Join("、",delta.Take(2))+" · 重扫后再关联";
                    }else{
                        if(pending!=null){Map=pending;pending=null;}
                        Stale=false;Status=Map.db.folder+" · "+Map.db.files.Count(x=>!x.outside)+" 份 + "+Map.db.files.Count(x=>x.outside)+" 份依赖 · "+Map.db.parts.Count+" 条 · "+Map.db.platform;
                    }
                    Changed?.Invoke();
                }
                if(changed&&!Busy&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating&&EditorApplication.timeSinceStartup-last>1){
                    if(Directory.Exists(scope))Start(scope,symbols);else{changed=false;Stale=true;Status="目录失联 · 已保留来源和笔记";Changed?.Invoke();}
                }
            } catch(Exception ex){Stop();Stale=true;Status="索引未覆盖 · "+ex.Message;Changed?.Invoke();}
        }
    }
    class SourceImportObserver:AssetPostprocessor {
        static void OnPostprocessAllAssets(string[] incoming,string[] removed,string[] moved,string[] previous){
            IndexSession.Notify(incoming.Concat(removed).Concat(moved).Concat(previous));
        }
    }
}
