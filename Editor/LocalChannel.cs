using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEngine.UIElements;

namespace VibeBlueprint
{
    // Only the Unity main thread touches the board. No listener, port, or arbitrary file API.
    public sealed class LocalChannel
    {
        public readonly string dir;
        public string session {get;private set;}
        double beat,next,clean;
        public bool active=>!string.IsNullOrEmpty(session);
        public LocalChannel(string project){dir=Path.Combine(project,"Library","VibeBlueprintBridge");}
        string Room=>Path.Combine(dir,session);
        string Live=>Path.Combine(dir,"live.json");
        [Serializable] public class Info {public string session;public int processId;}
        public void Start(string id){
            Stop();session=id;Directory.CreateDirectory(Room);
            Shelf.WriteFile(Live,JsonUtility.ToJson(new Info{session=session,processId=System.Diagnostics.Process.GetCurrentProcess().Id}));
            beat=next=clean=0;
        }
        public void Stop(){
            if(!active)return;
            try{
                if(File.Exists(Live)&&JsonUtility.FromJson<Info>(File.ReadAllText(Live)).session==session)File.Delete(Live);
                if(Directory.Exists(Room)) foreach(var path in Directory.EnumerateFiles(Room,"*.json"))
                    if(ValidName(path))File.Delete(path);
            }catch(IOException){}catch(UnauthorizedAccessException){}
            session=null;
        }
        static bool ValidName(string file){
            var n=Path.GetFileName(file);
            return (n.EndsWith(".in.json")||n.EndsWith(".out.json"))&&Guid.TryParseExact(n.Split('.')[0],"N",out _);
        }
        public void Tick(double now,Func<Call,Envelope> handle){
            if(!active||now<next)return;next=now+.12;
            if(now>=beat){File.SetLastWriteTimeUtc(Live,DateTime.UtcNow);beat=now+2;}
            if(now>=clean){
                clean=now+30;
                foreach(var f in Directory.EnumerateFiles(Room,"*.out.json").Take(100))
                    if(ValidName(f)&&DateTime.UtcNow-File.GetLastWriteTimeUtc(f)>TimeSpan.FromMinutes(1))File.Delete(f);
            }
            foreach(var file in Directory.EnumerateFiles(Room,"*.in.json").Where(ValidName).Take(3).ToArray()){
                var output=Path.Combine(Room,Path.GetFileName(file).Split('.')[0]+".out.json");
                Envelope reply;
                try{
                    var fi=new FileInfo(file);
                    CollabOps.Must(fi.Length<=98304&&DateTime.UtcNow-fi.LastWriteTimeUtc<TimeSpan.FromSeconds(18),"EXPIRED 请求过期或过大");
                    var cmd=JsonUtility.FromJson<Call>(File.ReadAllText(file));
                    CollabOps.Must(cmd!=null&&cmd.session==session,"DISCONNECTED 会话已变更");
                    reply=handle(cmd);
                }catch(Exception e){
                    reply=new Envelope{code="ERROR",message=Gateway.Cut(e.Message,275)};
                }
                File.Delete(file);
                var outputJson=JsonUtility.ToJson(reply);
                if(outputJson.Length>160000)outputJson=JsonUtility.ToJson(new Envelope{code="ERROR",message="TOO_LARGE 请减少 limit 或只查一个对象。"});
                Shelf.WriteFile(output,outputJson);
            }
        }
    }

    public partial class VibeWindow
    {
        [NonSerialized] Access grant=new Access();
        [NonSerialized] LocalChannel channel;
        [NonSerialized] string clientName="",presentId="",writer="";
        double lastSeen;
        string authorizedSheet="",uiMsg="";
        Label badge;
        Button collabButton;
        bool aiView,rememberView;
        Vector2 focusPan;
        string savedSheet;
        string projectDir=>Directory.GetParent(Application.dataPath).FullName;
        public void Authorize(int level){
            if(channel==null)channel=new LocalChannel(projectDir);
            channel.Stop();clientName="";writer="";presentId="";
            if(grant==null)grant=new Access();
            authorizedSheet=C.id;grant.sources=grant.drafts=false;grant.level=level;grant.session=Item.Key();grant.follow=false;rememberView=false;
            try{
                if(level>0)channel.Start(grant.session);
                Say("外部 AI  ·  "+Access.names[level]);
            }catch(Exception ex){grant.level=0;channel.Stop();Say("连接未开启："+ex.Message,true);}
            if(readied)DrawGraph();Badges();
        }
        void CloseGrant(){
            channel?.Stop();grant=new Access();clientName=writer=presentId="";rememberView=false;
        }
        void Listen(){
            if(channel==null||!channel.active)return;
            try{channel.Tick(EditorApplication.timeSinceStartup,Receive);Badges();}
            catch(Exception e){CloseGrant();Badges();Say("本地连接已暂停："+e.Message,true);}
        }
        void Badges(){
            if(badge==null||doc==null)return;
            string linked=grant.level==0?"AI 已关闭":Access.names[grant.level]+"  ·  "+
               (clientName!=""&&EditorApplication.timeSinceStartup-lastSeen<30?clientName:"等待请求");
            if(badge.text!=linked)badge.text=linked;
            int pendingCount=doc.ai.Waiting;
            string caption="AI 协作"+(pendingCount>0?"  "+pendingCount:"");
            if(collabButton.text!=caption)collabButton.text=caption;
            collabButton.EnableInClassList("activeSmall",grant.level>0||aiView);
        }
        public Envelope Receive(Call req){
            if(previewLayout!=null&&Gateway.IsWrite(req.tool))throw new InvalidOperationException("BUSY 用户正在预览布局");
            if(mode!=""||editStart!=""||pending!=null||freeSource!=null||redirect!=null||TypingInPanel())throw new InvalidOperationException("BUSY 用户正在编辑，请稍后重试");
            if(dirty&&!Save())throw new IOException("UNSAVED 本地保存失败，未接受修改");
            CollabOps.Must(!string.IsNullOrEmpty(req.actor)&&req.actor.Length<96,"ACTOR 客户端名称无效");
            grant.selection=link!=null?new[]{link}:selected.ToArray();
            bool writing=Gateway.IsWrite(req.tool);
            if(writing&&writer!=""&&writer!=req.client&&EditorApplication.timeSinceStartup-lastWrite<40)
                throw new InvalidOperationException("ONE_WRITER 另一个连接正写入，请等待或在白板重新授权");
            var old=doc;
            var reply=Gateway.Execute(ref doc,grant,req,shelf);
            lastSeen=EditorApplication.timeSinceStartup;clientName=req.actor;
            if(writing){writer=req.client;lastWrite=lastSeen;}
            if(old!=doc){
                uiMsg="";
                history=new Timeline(); // A remote commit is a barrier, never undo an interleaved user action by accident.
                if(rememberView&&savedSheet!=C.id)TakeControl();
                Refresh();Say(req.actor+" · "+reply.message);
            }
            if(req.tool=="vb_focus")Present(reply.result);
            Badges();return reply;
        }
        double lastWrite;
        void Present(string id){
            savedSheet=C.id;
            var p=CollabOps.Owner(doc,C,id);
            var w=C.wires.Find(x=>x.id==id);
            presentId=p!=null?p.id:id;
            var center=p!=null?R(p).center:(R(C.At(w.source)).center+R(C.At(w.target)).center)*.5f;
            var view=board.contentRect;
            if(view.width>1&&view.height>1){focusPan=view.center-center;rememberView=true;}
            DrawGraph();Say("AI 正在聚焦  ·  操作画布即可接管，Esc 恢复原视角");
        }
        void TakeControl(bool restore=false){
            if(!grant.follow&&!rememberView&&presentId=="")return;
            grant.follow=false;presentId="";
            if(!restore&&rememberView&&savedSheet==C.id){ViewFit=false;ViewX=focusPan.x;ViewY=focusPan.y;ViewZoom=1;}
            rememberView=false;DrawGraph();if(aiView&&aiTab==0)Inspect();Say("你已接管画布");
        }
        bool PromptAt(string id)=>doc.ai.questions.Any(q=>q.sheet==C.id&&q.target==id&&q.state!="closed");
        bool PromptFor(Place p){
            var n=doc.Of(p);return PromptAt(p.id)||PromptAt(n.id)||n.ports.Any(a=>PromptAt(a.id))||n.blocks.Any(b=>PromptAt(b.id));
        }
    }
}
