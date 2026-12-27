using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VibeBlueprint.Release;

namespace VibeBlueprint {
    public partial class VibeWindow {
        void TransferMenu(GenericMenu m){
            Opt(m,"导入 JSON 或 ZIP 为副本…",()=>TryFile(()=>{
                var f=EditorUtility.OpenFilePanelWithFilters("选择蓝图或完整包","",new[]{"蓝图","json,zip"});
                if(f=="")return;
                var review=Exchange.Read(f);
                TransferReview.Open(this,review);
            }));
            Opt(m,"导出/蓝图 JSON…",()=>ExportAs("json"));
            Opt(m,"导出/Markdown 阅读稿…",()=>ExportAs("md"));
            Opt(m,"导出/完整蓝图 ZIP…",()=>ExportAs("zip"));
        }
        public void ExportAs(string format){
            TryFile(()=>{
                EndText();
                var title=string.Concat(doc.title.Select(ch=>Path.GetInvalidFileNameChars().Contains(ch)?'_':ch)).Trim();
                if(title.Length>54)title=title.Substring(0,54);
                string note=format=="md"?"阅读稿包含节点、图片、路径、批注和问答。":"包含已记录的来源片段、图片、任务、草案、回收站和个人批注。";
                if(!EditorUtility.DisplayDialog("保存到本机 · "+format.ToUpperInvariant(),note+"\n外发前请核对内容。工程文件、授权和受管恢复备份不随包导出。","选择位置","取消"))return;
                string file=EditorUtility.SaveFilePanel("导出蓝图","",title+"-r"+doc.revision+"."+format,format);
                if(file=="")return;
                Exchange.Write(doc,file);
                Say("已导出并核对 "+Path.GetFileName(file));
            });
        }
    }
    public class TransferReview:EditorWindow {
        VibeWindow target;
        Review report;
        Vector2 scroll;
        int page;
        public static void Open(VibeWindow win,Review review){
            var ui=CreateInstance<TransferReview>();ui.titleContent=new GUIContent("导入核对");
            ui.target=win;ui.report=review;ui.minSize=new Vector2(520,370);ui.ShowUtility();
        }
        void OnGUI(){
            if(report==null){EditorGUILayout.HelpBox("预览已失效，请重新选择文件。",MessageType.Info);return;}
            GUILayout.Space(10);
            GUILayout.Label(report.CanCopy?"检查来源与对象数量":"不受支持的版本 · 只读",EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(report.Report,report.warnings.Count!=0||report.blocked?MessageType.Warning:MessageType.Info);
            int count=Math.Max(1,(report.raw.Length+2999)/3000);
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("上一段")&&page>0){page--;scroll=Vector2.zero;}
            GUILayout.Label("原文　"+(page+1)+" / "+count);
            if(GUILayout.Button("下一段")&&page<count-1){page++;scroll=Vector2.zero;}
            EditorGUILayout.EndHorizontal();
            scroll=EditorGUILayout.BeginScrollView(scroll);
            GUILayout.Label(report.raw.Substring(page*3000,Math.Min(3000,report.raw.Length-page*3000)),EditorStyles.wordWrappedLabel);
            EditorGUILayout.EndScrollView();
            EditorGUILayout.BeginHorizontal();
            if(GUILayout.Button("取消",GUILayout.Height(28)))Close();
            using(new EditorGUI.DisabledScope(!report.CanCopy||target==null)){
                if(GUILayout.Button("保留原件，打开新副本",GUILayout.Height(28))){
                    try{target.ShowBoard(report.Copy());Close();}
                    catch(Exception e){EditorUtility.DisplayDialog("导入未完成",e.Message,"检查");}
                }
            }
            EditorGUILayout.EndHorizontal();
        }
    }
}
