using System;
using System.Linq;
using System.IO;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using VibeBlueprint.Source;

namespace VibeBlueprint.Managed {
    [InitializeOnLoad]
    public static class Monitor05 {
        const string Session="VibeBlueprint.05.pending";
        static Receipt current;
        static bool scanning;
        static double ready;
        static Monitor05(){
            CompilationPipeline.assemblyCompilationFinished+=AssemblyDone;
            CompilationPipeline.compilationFinished+=CompileDone;
            EditorApplication.delayCall+=Resume;
            EditorApplication.update+=Update;
        }
        static void Resume(){
            if(current!=null)return;
            var id=SessionState.GetString(Session,"");
            if(id=="")return;
            try{
                var r=Receipt.Open(id);
                if(r.progress.finished||r.files.Any(t=>t.Protected)){SessionState.EraseString(Session);return;}
                current=r;ready=EditorApplication.timeSinceStartup+1;
                r.progress.stage="已重载 · 重新核对磁盘";r.Save();
            }catch(Exception e){Debug.LogWarning("Vibe Blueprint 核验中断 "+e.Message);SessionState.EraseString(Session);}
        }
        public static bool Active=>current!=null;
        public static void Track(Receipt r){
            current=r;scanning=false;ready=EditorApplication.timeSinceStartup+1;
            SessionState.SetString(Session,r.id);
            IndexSession.Notify(r.files.Select(f=>f.path));
            EditorApplication.delayCall+=Refresh;
        }
        static void Refresh(){
            if(current==null)return;
            current.progress.stage="已请求重新导入";current.Save();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        }
        static void AssemblyDone(string name,CompilerMessage[] messages){
            if(current==null)return;
            var e=messages.FirstOrDefault(x=>x.type==CompilerMessageType.Error);
            if(e.type!=CompilerMessageType.Error||string.IsNullOrEmpty(e.message))return;
            current.progress.compiled="失败 · "+Path.GetFileName(e.file)+" L"+e.line;
            current.Save();
        }
        static void CompileDone(object context){
            if(current==null)return;
            if(!current.progress.compiled.StartsWith("失败"))current.progress.compiled="C# 编译通过";
            current.Save();
        }
        static void Update(){
            if(current==null||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.timeSinceStartup<ready)return;
            try{
                var r=current;
                if(!scanning){
                    if(IndexSession.Busy)return;
                    scanning=true;IndexSession.Start("Assets",r.keywords);return;
                }
                if(IndexSession.Busy)return;
                Inspect(r,IndexSession.Map);
                current=null;SessionState.EraseString(Session);
            }catch(Exception ex){current=null;SessionState.EraseString(Session);Debug.LogWarning("Vibe Blueprint 待核验 "+ex.Message);}
        }
        public static void Inspect(Receipt r,SourceMap map){
            var s=r.progress;
            if(s.selection.Count==0){s.stage="无完整提交记录，请按磁盘逐项比较";s.finished=false;r.Save();return;}
            bool exact=s.selection.Count>0&&s.selection.All(i=>r.files[i].State()==(s.rollback?"原版":"任务版"));
            bool imported=true,indexed=map!=null&&map.db.folder=="Assets"&&map.db.keywords==r.keywords&&!IndexSession.Stale;
            bool cs=false,shader=false;
            foreach(var i in s.selection){
                var t=r.files[i];var path=t.path;
                if(!Scan.Supported(path))continue;
                var asset=AssetDatabase.LoadMainAssetAtPath(path);bool exists=File.Exists(path);
                imported&=(asset!=null)==exists;
                var f=map?.File(path);
                indexed&=exists?f!=null&&f.stamp==Files.State(path)&&f.issue=="":f==null;
                cs|=path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase);
                if(asset is ComputeShader compute){
                    shader=true;
                    foreach(var msg in ShaderUtil.GetComputeShaderMessages(compute))if(msg.severity.ToString()=="Error")s.compiled="失败 · "+path+" L"+msg.line;
                }
                if(asset is Shader sh){
                    shader=true;
                    foreach(var msg in ShaderUtil.GetShaderMessages(sh))if(msg.severity.ToString()=="Error")s.compiled="失败 · "+path+" L"+msg.line;
                }
            }
            if(!s.compiled.StartsWith("失败")){
                if(!cs)s.compiled=shader?"当前 Shader 未报告编译错误":"未触发独立编译 · 需核验引用方";
                else if(EditorUtility.scriptCompilationFailed)s.compiled="失败 · C#";
                else if(!s.compiled.StartsWith("C# 编译通过"))s.compiled="需重新核实 C# 编译事件";
                else if(shader)s.compiled="C# 编译通过 · 当前 Shader 未报告错误";
            }
            s.imported=imported&&exact?"已核对":"待核对导入或版本";s.indexed=indexed&&exact?"已核对":"未覆盖或文件已变";
            s.finished=imported&&exact&&indexed&&!s.compiled.StartsWith("失败")&&!s.compiled.StartsWith("需")&&!s.compiled.StartsWith("未")&&!r.files.Any(t=>t.Protected);
            s.stage=s.finished?"文件检查通过 · 仍需验证效果":"请核对或恢复 · 保留草案";r.Save();
        }
    }
}
