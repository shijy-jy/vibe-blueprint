using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;

namespace VibeBlueprint.Source
{
    internal partial class Indexer {
        void ResolveShader(){
            var visited=new HashSet<int>();var trail=new List<int>();
            void Walk(int f,int depth){
                if(!visited.Add(f)||!includes.ContainsKey(f))return;
                trail.Add(f);
                foreach(var u in includes[f].Where(x=>x.ids.Count==1&&useState[x]>=0)){
                    int to=db.parts[u.ids[0]].file;
                    if(trail.Contains(to)||depth>=128){
                        u.certain=false;
                        u.reason=depth>=128?"Include 超过递归限制":"循环 Include · "+string.Join(" → ",trail.Skip(trail.IndexOf(to)).Append(to).Select(k=>Path.GetFileName(db.files[k].path)));
                        db.warnings.Add(db.files[f].path+" · "+u.reason);
                    }else Walk(to,depth+1);
                }
                trail.RemoveAt(trail.Count-1);
            }
            foreach(int f in includes.Keys)Walk(f,0);
            var contexts=new Dictionary<int,SortedSet<string>>();
            var extScope=new Dictionary<int,HashSet<int>>();
            var roots=new Dictionary<int,HashSet<int>>();
            foreach(int f in includes.Keys){
                contexts[f]=new();extScope[f]=new();roots[f]=new();
            }
            foreach(var pair in programs){
                int f=pair.Key;
                foreach(var p in pair.Value){
                    string ctx=db.files[f].path+" · "+p.pass+" · "+p.signature+" · "+db.parts[members[f][0]].context;
                    p.context=ctx;
                    var below=new HashSet<int>();
                    var stack=new Stack<int>();stack.Push(f);
                    while(stack.Count>0){
                        int file=stack.Pop();if(!below.Add(file)||!includes.ContainsKey(file))continue;
                        if(file!=f){contexts[file].Add(ctx);roots[file].Add(f);}
                        foreach(var u in includes[file].Where(x=>x.ids.Count==1&&useState[x]>=0&&(file!=f||includeBlock[x]=="shared"||includeBlock[x]==blockOf[p.id])))
                            stack.Push(db.parts[u.ids[0]].file);
                    }
                    foreach(int file in below)if(file!=f)extScope[file].UnionWith(below);
                }
            }
            var declarations=db.parts.Where(x=>x.kind=="函数"||x.kind=="资源").ToLookup(x=>x.name);
            var cache=new Dictionary<(int,string),Dictionary<int,bool>>();
            Dictionary<int,bool> Scope(int f,string block){
                if(cache.TryGetValue((f,block),out var saved))return saved;
                var reachable=new Dictionary<int,bool>();
                var queue=new Queue<(int,bool)>();queue.Enqueue((f,true));
                while(queue.Count>0){
                    var (at,known)=queue.Dequeue();
                    if(reachable.TryGetValue(at,out var prior)&&(prior||!known))continue;
                    reachable[at]=known;
                    if(!includes.ContainsKey(at))continue;
                    foreach(var u in includes[at].Where(x=>x.ids.Count==1&&useState[x]>=0)){
                        if(at==f&&includeBlock[u]!="shared"&&includeBlock[u]!=block)continue;
                        queue.Enqueue((db.parts[u.ids[0]].file,known&&u.certain));
                    }
                }
                cache[(f,block)]=reachable;return reachable;
            }
            foreach(int f in includes.Keys){
                foreach(int i in members[f]){
                    var p=db.parts[i];
                    if(!blockOf.TryGetValue(i,out string block))continue;
                    var scope=Scope(f,block);
                    if(p.context=="")p.context=string.Join("\n",contexts[f].Concat(programs[f].Where(q=>block=="shared"||blockOf[q.id]==block).Select(q=>q.context)));
                    foreach(var u in p.links.Where(l=>l.kind!="Include")){
                        bool func=u.kind=="调用"||u.kind=="入口";
                        foreach(var q in declarations[u.name]) {
                            if(func!=(q.kind=="函数"))continue;
                            if(!scope.ContainsKey(q.file)&&!extScope[f].Contains(q.file))continue;
                            if(q.file==f&&blockOf[q.id]!="shared"&&block!=blockOf[q.id]&&block!="shared")continue;
                            if(callArgs.TryGetValue(u,out int count)&&argc[q.id]!=count)continue;
                            if(active[q.id]<0)continue;
                            u.ids.Add(q.id);
                        }
                        if(u.ids.Count==0){u.reason="未知 · 未找到可用声明（可能为内置函数、宏、局部值或缺包）";continue;}
                        if(u.ids.Count>1){u.reason="歧义 · 多个声明，需核对条件或重载";continue;}
                        var chosen=db.parts[u.ids[0]];
                        bool known=scope.TryGetValue(chosen.file,out bool ok)&&ok;
                        if(useState[u]!=1||active[chosen.id]!=1||!known||active[p.id]!=1){
                            u.reason=useState[u]<0?"未启用的分支":"候选 · 条件、上层 Include 或上下文待确认";continue;
                        }
                        if(chosen.file==f&&block=="shared"&&blockOf[chosen.id]!="shared"){u.reason="候选 · 需选择 Pass";continue;}
                        u.certain=true;u.key=chosen.key;
                        if(u.kind=="入口"){chosen.stage=p.stage;p.threads=chosen.threads;}
                    }
                }
            }
        }
    }
}
