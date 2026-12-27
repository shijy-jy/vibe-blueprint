using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VibeBlueprint.Source;
using static VibeBlueprint.Item;

namespace VibeBlueprint {
    public partial class VibeWindow {
        public void RecallBlock(string boardId,string nodeId,string blockId,string version,string expected){
            Require(doc.id==boardId&&shelf.Versions(doc.id).Contains(version),"蓝图或快照已切换");
            var n=doc.Get(nodeId);var prior=Document.Parse(File.ReadAllText(version));
            var old=prior.Get(nodeId)?.blocks.SingleOrDefault(x=>x.id==blockId);
            Require(prior.id==doc.id&&old!=null&&old.type!="图片","对象标识不一致");
            var live=n?.blocks.SingleOrDefault(x=>x.id==blockId);
            Require(live!=null&&live.type==old.type&&live.text==expected,"目标内容已改变，请重新比较");
            SetSource(n,"从快照恢复单个内容块",target=>{
                var item=target.blocks.Single(x=>x.id==blockId);
                item.text=old.text;item.title=old.title;
            });
        }
        void VersionPicker(Node n,Content block){
            EndText();var menu=new GenericMenu();int found=0;
            foreach(var path in shelf.Versions(doc.id)){
                try{
                    var old=Document.Parse(File.ReadAllText(path));
                    var item=old.Get(n.id)?.blocks.Find(z=>z.id==block.id&&z.type==block.type);
                    if(item==null||old.id!=doc.id||item.text==block.text&&item.title==block.title)continue;
                    found++;string card=doc.id,now=block.text;
                    Opt(menu,"r"+old.revision+"  ·  "+File.GetLastWriteTime(path).ToString("MM-dd HH:mm:ss")+"   "+Short(item.title),()=>TryFile(()=>{
                        var diff=SourceMap.Difference(now,item.text);
                        if(diff.Length>2000)diff=diff.Substring(0,2000)+"\n…完整内容可从历史副本查看";
                        if(EditorUtility.DisplayDialog("比较推导 · r"+old.revision,diff+"\n仅恢复此块的标题和正文。其他批注、已确认基线与工程文件保持不变。","恢复该块","取消"))
                            RecallBlock(card,n.id,block.id,path,now);
                    }));
                }catch(Exception){/* The original snapshot remains on disk. */}
            }
            if(found==0)Opt(menu,"暂无不同版本 · 手动保存可创建快照",null);
            menu.ShowAsContext();
        }
    }
}
