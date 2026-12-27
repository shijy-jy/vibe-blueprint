using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Reflection;
using VibeBlueprint.Source;
using UnityEngine;

namespace VibeBlueprint.Managed {
    public class FieldLayout {
        public MemberFact field;
        public int offset=-1,size=-1;
        public string type="",origin="";
        public string Offset=>offset<0?"未知":offset.ToString();
    }
    public class Layout {
        public Part part;public int stride=-1;
        public List<FieldLayout> fields=new List<FieldLayout>();
        public string kind="",note="";
        public static string Canon(string name){
            switch(name){
                case "UnityEngine.Vector2":return "float2";
                case "UnityEngine.Vector3":return "float3";
                case "UnityEngine.Vector4":return "float4";
                case "UnityEngine.Vector2Int":return "int2";
                case "UnityEngine.Vector3Int":return "int3";
                default:return name;
            }
        }
        public static Layout Measure(SourceMap map,Part p,string assembly="",string cpu=""){
            var l=new Layout{part=p,kind=p.stage=="CPU"?"CPU · 顺序布局实测":"HLSL · 结构化缓冲区声明推算"};
            var members=map.db.fields.Where(x=>x.owner==p.id).OrderBy(x=>x.start).ToList();
            int offset=0;
            foreach(var f in members){
                var field=new FieldLayout{field=f,type=Canon(f.type),origin="未验证"};
                l.fields.Add(field);
                if(f.qualifier!=""||!Regex.IsMatch(field.type,@"^(float|u?int)[234]?$")){offset=-1;continue;}
                field.size=4*(char.IsDigit(field.type.Last())?field.type.Last()-'0':1);
                if(offset>=0){field.offset=offset;offset+=field.size;field.origin="声明推算";}
            }
            if(l.fields.Count==0||offset<0){l.note="含不支持类型、嵌套、条件、数组、矩阵或缺失字段，不能确认布局";return l;}
            if(p.stage=="CPU"){
                try{
                    var name=cpu==""?p.key.Split('|').Last().Substring(2):cpu;
                    var asm=assembly==""?p.key.Split('|').First():assembly;
                    var type=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name==asm)?.GetType(name);
                    if(type==null||!type.IsLayoutSequential||!type.IsValueType||type.IsGenericType)throw new ArgumentException();
                    var fields=type.GetFields(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).OrderBy(v=>v.MetadataToken).ToArray();
                    if(fields.Length!=l.fields.Count)throw new ArgumentException();
                    for(int i=0;i<fields.Length;i++){
                        var expected=l.fields[i];
                        string actual=fields[i].FieldType.FullName;
                        if(fields[i].Name!=expected.field.name||Canon(actual=="System.Single"?"float":actual=="System.Int32"?"int":actual=="System.UInt32"?"uint":actual)!=expected.type)
                            throw new ArgumentException();
                    }
                    l.stride=Marshal.SizeOf(type);
                    foreach(var field in l.fields){field.offset=Marshal.OffsetOf(type,field.field.name).ToInt32();field.origin="Marshal 实测";}
                }catch(Exception){l.note="没有匹配当前声明的已加载顺序类型，仅展示推算，须重编译复核";l.kind="CPU · 未实测";}
            }else if(p.kind=="结构体"&&!map.File(p).path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))l.stride=offset;
            return l;
        }
    }
    public class BindingPath {
        public BindingFact fact;
        public Part host,resource,kernel;
        public Layout left,right;
        public List<(Part body,Use use)> uses=new List<(Part,Use)>();
        public List<Part> route=new List<Part>();
        public string reason="",key="";
        public bool Confirmed=>string.IsNullOrEmpty(reason)&&resource!=null;
        public bool Mismatch=>left!=null&&right!=null&&left.stride>0&&right.stride>0&&
            (left.stride!=right.stride||fact.stride>0&&left.stride!=fact.stride||left.fields.Count!=right.fields.Count||
            left.fields.Any(x=>!right.fields.Any(y=>x.field.name==y.field.name&&x.offset==y.offset&&x.type==y.type)));
        public string Status=>!Confirmed?"待核对 · "+reason:Mismatch?"字段或步长错位":left!=null&&left.stride>0&&right?.stride>0&&fact.stride==left.stride?
            "字段与步长一致":"静态绑定已定位 · 布局未核实";
        public IEnumerable<Part> Related(){
            return new[]{host,resource,kernel,left?.part,right?.part}.Concat(route).Where(x=>x!=null).Distinct();
        }
        public string Description=>fact.target+" / "+fact.scope+(fact.kernel==""?"":" · "+fact.kernel)+" / "+
            (fact.property!=""?fact.property:fact.argument)+"  "+fact.op;
    }
    public class ResourceIndex {
        public readonly List<BindingPath> all=new List<BindingPath>();
        public readonly SourceMap map;
        public ResourceIndex(SourceMap m){
            map=m;
            foreach(var x in m.db.bindings)all.Add(Resolve(x));
        }
        BindingPath Resolve(BindingFact x){
            var h=map.db.parts[x.host];
            var path=new BindingPath{fact=x,host=h,reason=x.reason,key=map.File(h).guid+"/"+x.shader+"/"+x.identity};
            if(x.cpu!=""){
                var cpu=map.db.parts.Where(p=>p.kind=="结构体"&&p.key==x.assembly+"|T:"+x.cpu).ToArray();
                if(cpu.Length==1)path.left=Layout.Measure(map,cpu[0],x.assembly,x.cpu);
            }
            if(x.reason!="")return path;
            var file=map.File(x.shader);
            if(file==null){path.reason="Shader 不在扫描范围内";return path;}
            var scope=new HashSet<int>();var pending=new Queue<int>();pending.Enqueue(map.db.files.IndexOf(file));
            while(pending.Count>0){
                int f=pending.Dequeue();if(!scope.Add(f))continue;
                foreach(var inc in map.db.parts.Where(p=>p.file==f&&p.kind=="Include").SelectMany(p=>p.links)){
                    if(!inc.certain){path.reason="Include 路径或条件不确定";return path;}
                    foreach(int id in inc.ids)pending.Enqueue(map.db.parts[id].file);
                }
            }
            var defs=map.db.parts.Where(p=>scope.Contains(p.file)&&!p.issue.Contains("当前条件未启用")).ToList();
            if(x.scope=="Kernel"){
                var entries=defs.Where(p=>p.kind=="Kernel"&&p.name==x.kernel&&p.links.Count==1&&p.links[0].certain).ToArray();
                if(entries.Length!=1){path.reason="Kernel 入口不唯一";return path;}
                path.kernel=entries[0];
            }
            var resources=defs.Where(p=>(p.kind=="资源"||p.kind=="变量")&&p.name==x.property).ToArray();
            if(resources.Length!=1||resources[0].issue!=""){path.reason="资源声明不唯一或存在未知条件";return path;}
            var res=resources[0];
            if(path.kernel!=null){
                var q=new Queue<Part>();q.Enqueue(path.kernel);
                var seen=new HashSet<int>();
                while(q.Count>0){
                    var at=q.Dequeue();if(!seen.Add(at.id))continue;
                    path.route.Add(at);
                    foreach(var u in at.links.Where(l=>l.certain&&l.ids.Count==1)){
                        var target=map.db.parts[u.ids[0]];
                        if(target.id==res.id)path.uses.Add((at,u));
                        if(target.kind=="函数")q.Enqueue(target);
                    }
                }
            }
            var decl=Regex.Match(res.signature,@"^(?:RW)?StructuredBuffer\s*<\s*(\w+)\s*>");
            if(decl.Success){
                var structs=defs.Where(p=>p.kind=="结构体"&&p.name==decl.Groups[1].Value&&p.issue=="").ToList();
                if(structs.Count==1)path.right=Layout.Measure(map,structs[0]);
                if(path.uses.Count==0){path.reason="当前入口未证实使用此缓冲区";return path;}
            }
            path.resource=res;return path;
        }
        public IEnumerable<BindingPath> Affected(Part part)=>all.Where(x=>x.Related().Any(p=>p==part||p.file==part.file&&p.start<=part.start&&part.start<p.start+p.length));
        public string Report(BindingPath p){
            var x=p.fact;
            string Site(int line)=>line<=0?"未记录":map.File(p.host).path+":"+line;
            var rows=new List<string>{p.Description,p.Status,"创建 "+Site(x.created)+" · stride "+(x.stride==-1?"待实测":x.stride.ToString()),"上传 "+Site(x.upload),
                "属性 "+x.argument+" · "+Site(x.propertyLine),"绑定 "+Site(x.line),"派发 "+Site(x.dispatch),"读回 "+Site(x.readback)};
            foreach(var use in p.uses)rows.Add(use.use.kind+" "+map.File(use.body).path+":"+use.use.line);
            foreach(var l in new[]{p.left,p.right})if(l!=null)rows.Add(l.kind+" "+string.Join(", ",l.fields.Select(f=>f.field.name+" @ "+f.Offset)));
            return string.Join("\n",rows);
        }
    }

    [Serializable] public class Readback {
        public string key="",time="",platform="",stamp="",run="",description="";
        public string[] records;
        public static string Version(BindingPath path,SourceMap m)=>SourceMap.Digest(m.db.platform+"|"+m.db.keywords+"|"+string.Join("|",path.Related().Select(p=>m.File(p).stamp+p.dependency)));
        public static void Record(SourceMap m,BindingPath path,string[] values,string description){
            Item.Require(path.Confirmed&&values!=null&&values.Length>0,"没有确定绑定或运行值");
            foreach(var p in path.Related())SourceAccess.Fresh(m,p);
            var r=new Readback{key=path.key,time=DateTime.UtcNow.ToString("o"),platform=m.db.platform,stamp=Version(path,m),run=Item.Key(),description=description,records=values};
            Shelf.WriteFile(Path.Combine(Shelf.DefaultRoot,"Readbacks",SourceMap.Digest(path.key)+".json"),JsonUtility.ToJson(r,true));
        }
        public static Readback Open(BindingPath p){
            var path=Path.Combine(Shelf.DefaultRoot,"Readbacks",SourceMap.Digest(p.key)+".json");
            return File.Exists(path)?JsonUtility.FromJson<Readback>(File.ReadAllText(path)):null;
        }
    }
}
