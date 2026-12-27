using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace VibeBlueprint.Source {
    internal partial class Indexer {
        static string TypeOf(ISymbol s)=>s?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)??"";
        static string Num(object val)=>Convert.ToString(val,CultureInfo.InvariantCulture);
        void Gather(SemanticModel model,int f,Dictionary<SyntaxNode,Part> owner,Func<SyntaxNode,Part> host) {
            var root=model.SyntaxTree.GetRoot();
            int LineAt(SyntaxNode s)=>s==null?0:Line(f,s.SpanStart);
            ISymbol Symbol(SyntaxNode s)=>s==null?null:model.GetSymbolInfo(s).Symbol;
            var writes=root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Select(x=>Symbol(x.Left))
                .Concat(root.DescendantNodes().OfType<ArgumentSyntax>().Where(x=>x.RefKindKeyword.Text!="").Select(x=>Symbol(x.Expression)))
                .Concat(root.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>().Select(x=>Symbol(x.Operand)))
                .Concat(root.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>().Where(x=>x.OperatorToken.Text=="++"||x.OperatorToken.Text=="--").Select(x=>Symbol(x.Operand)))
                .Where(x=>x!=null).ToHashSet(SymbolEqualityComparer.Default);
            ExpressionSyntax Origin(ExpressionSyntax x,int depth=0){
                if(x==null||depth>10)return null;
                var sym=Symbol(x);
                if(sym==null)return x;
                if(writes.Contains(sym))return null;
                if(sym is ILocalSymbol||sym is IFieldSymbol fld&&(fld.IsReadOnly||fld.IsConst)){
                    var spec=sym.DeclaringSyntaxReferences.FirstOrDefault();
                    if(spec?.SyntaxTree==model.SyntaxTree&&spec.GetSyntax() is VariableDeclaratorSyntax v&&v.Initializer!=null)
                        return Origin(v.Initializer.Value,depth+1);
                }
                return x;
            }
            string Const(ExpressionSyntax x){
                if(x==null)return "";
                var val=model.GetConstantValue(x);
                if(val.HasValue)return Num(val.Value);
                var value=Origin(x);
                if(value!=null&&value!=x){
                    val=model.GetConstantValue(value);
                    if(val.HasValue)return Num(val.Value);
                }
                return "";
            }
            static ExpressionSyntax Arg(IInvocationOperation op,int ordinal)=>op.Arguments.FirstOrDefault(x=>x.Parameter?.Ordinal==ordinal)?.Value.Syntax as ExpressionSyntax;
            static ExpressionSyntax Receiver(InvocationExpressionSyntax call)=>(call.Expression as MemberAccessExpressionSyntax)?.Expression;

            string ShaderAsset(ExpressionSyntax x){
                if(x is InvocationExpressionSyntax inv&&model.GetOperation(inv) is IInvocationOperation get&&get.TargetMethod.Name=="LoadAssetAtPath"&&TypeOf(get.TargetMethod.ContainingType)=="UnityEditor.AssetDatabase")
                    return Const(Arg(get,0));
                return "";
            }
            foreach(var entry in owner){
                var p=entry.Value;
                if(!(entry.Key is VariableDeclaratorSyntax v)||!(model.GetDeclaredSymbol(v) is IFieldSymbol fld))continue;
                var structNode=v.Ancestors().OfType<StructDeclarationSyntax>().FirstOrDefault();
                if(structNode!=null&&!fld.IsStatic&&owner.TryGetValue(structNode,out var structure))
                    db.fields.Add(new MemberFact{owner=structure.id,type=TypeOf(fld.Type),name=fld.Name,start=v.SpanStart,line=LineAt(v)});
                if(v.Initializer==null||!new[]{"float","double","int","uint"}.Contains(TypeOf(fld.Type)))continue;
                var expr=v.Initializer.Value;var num=new NumberFact{owner=p.id,start=expr.SpanStart,length=expr.Span.Length,token=expr.ToString(),type=TypeOf(fld.Type)};
                if(!fld.IsStatic||((VariableDeclarationSyntax)v.Parent).Variables.Count!=1||writes.Contains(fld))num.reason="实例、多重声明或存在其他赋值";
                else if(!expr.IsKind(SyntaxKind.NumericLiteralExpression)||!Regex.IsMatch(num.token,@"^\d+(?:\.\d+)?[fFdDuU]?$"))num.reason="表达式不是单个十进制字面量";
                else if(fld.ContainingType.DeclaringSyntaxReferences.Length!=1||v.SyntaxTree.GetRoot().DescendantTrivia().Any(t=>t.IsDirective&&t.SpanStart<v.SpanStart&&t.ToString().TrimStart().StartsWith("#if")))
                    num.reason="分部定义或条件编译，需人工预览";
                foreach(var attr in fld.GetAttributes().Where(k=>TypeOf(k.AttributeClass)=="UnityEngine.RangeAttribute"&&k.ConstructorArguments.Length==2)){
                    num.min=Num(attr.ConstructorArguments[0].Value);num.max=Num(attr.ConstructorArguments[1].Value);
                }
                db.numbers.Add(num);
            }
            var calls=root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Select(call=>(call,op:model.GetOperation(call) as IInvocationOperation)).Where(x=>x.op!=null).ToArray();
            foreach(var (call,op) in calls){
                var method=op.TargetMethod;
                string ownerType=TypeOf(method.ContainingType),action=method.Name;
                bool cmd=ownerType=="UnityEngine.Rendering.CommandBuffer";
                bool compute=ownerType=="UnityEngine.ComputeShader"||cmd&&action.StartsWith("SetCompute");
                if(!compute&&!new[]{"UnityEngine.Shader","UnityEngine.Material","UnityEngine.MaterialPropertyBlock"}.Contains(ownerType)&&!cmd)continue;
                if(!action.StartsWith("Set")||action=="SetPass"||op.Arguments.Length<2)continue;
                bool perKernel=compute&&(action.Contains("Buffer")||action.Contains("Texture"))&&!action.Contains("ConstantBuffer");
                int skip=compute&&cmd?1:0;
                var recv=compute&&cmd?Arg(op,0):Receiver(call);
                var loaded=Origin(recv);
                string path=ShaderAsset(loaded);
                var selector=perKernel?Origin(Arg(op,skip)):null;
                var prop=Arg(op,skip+(perKernel?1:0));var value=Arg(op,skip+(perKernel?2:1));
                if(prop==null||value==null)continue;
                string key=Const(prop);
                var from=Origin(prop);
                if(from is InvocationExpressionSyntax id&&model.GetOperation(id) is IInvocationOperation property&&property.TargetMethod.Name=="PropertyToID"&&TypeOf(property.TargetMethod.ContainingType)=="UnityEngine.Shader")
                    key=Const(Arg(property,0));
                else if(model.GetTypeInfo(prop).Type?.SpecialType!=SpecialType.System_String)key="";
                var u=new BindingFact{host=host(call).id,site=call.SpanStart,line=LineAt(call),op=action,target=recv?.ToString()??ownerType,
                    shader=path,resource=TypeOf(model.GetTypeInfo(value).Type),property=key,argument=prop.ToString(),propertyLine=LineAt(from),
                    scope=perKernel?"Kernel":compute?"Compute 共享常量":action.StartsWith("SetGlobal")?"全局":ownerType,
                    variable=Compact(value.ToString()),source=Compact(call.ToString()),variant=Guard(call)};
                var reasons=new List<string>();
                if(key=="")reasons.Add("动态名称或属性 ID 未知");
                if(path=="")reasons.Add("未确定 Shader 实例");
                if(perKernel){
                    if(selector is InvocationExpressionSyntax find&&model.GetOperation(find) is IInvocationOperation k&&k.TargetMethod.Name=="FindKernel"&&
                        Origin(Receiver(find))?.SpanStart==loaded?.SpanStart&&loaded!=null){
                        u.kernel=Const(Arg(k,0));u.kernelLine=LineAt(find);
                    }
                    if(u.kernel=="")reasons.Add("Kernel 或接收对象未知");
                }
                var alloc=Origin(value);
                if(alloc is BaseObjectCreationExpressionSyntax create&&model.GetOperation(create) is IObjectCreationOperation ctor){
                    u.created=LineAt(create);
                    var stride=ctor.Arguments.FirstOrDefault(x=>x.Parameter?.Name=="stride");
                    if(stride?.Value.ConstantValue.HasValue==true)u.stride=Convert.ToInt32(stride.Value.ConstantValue.Value);
                }
                var transfers=calls.Where(x=>host(x.call)==host(call)&&alloc!=null&&Origin(Receiver(x.call))?.SpanStart==alloc.SpanStart).ToList();
                var uploads=transfers.Where(x=>x.op.TargetMethod.Name=="SetData"&&x.call.SpanStart<call.SpanStart).ToList();
                if(uploads.Count==1){
                    var upload=uploads[0];u.upload=LineAt(upload.call);
                    var data=Arg(upload.op,0);
                    var type=data==null?null:model.GetTypeInfo(data).Type;
                    var element=(type as IArrayTypeSymbol)?.ElementType??(type as INamedTypeSymbol)?.TypeArguments.FirstOrDefault();
                    if(element!=null){u.cpu=TypeOf(element);u.assembly=element.ContainingAssembly?.Name??"";}
                    if(Guard(upload.call)!="")reasons.Add("有条件上传");
                }else if(uploads.Count>1)reasons.Add("多次上传需核对");
                var readback=transfers.FirstOrDefault(x=>x.op.TargetMethod.Name=="GetData"&&x.call.SpanStart>call.SpanStart);
                u.readback=LineAt(readback.call);
                var dispatch=calls.FirstOrDefault(x=>host(x.call)==host(call)&&x.call.SpanStart>call.SpanStart&&
                    (x.op.TargetMethod.Name=="Dispatch"||x.op.TargetMethod.Name=="DispatchCompute")&&loaded!=null&&
                    Origin(x.op.TargetMethod.Name=="Dispatch"?Receiver(x.call):Arg(x.op,0))?.SpanStart==loaded.SpanStart&&
                    (!perKernel||selector!=null&&Origin(Arg(x.op,x.op.TargetMethod.Name=="Dispatch"?0:1))?.SpanStart==selector.SpanStart));
                u.dispatch=LineAt(dispatch.call);
                if(u.variant!="")reasons.Add("绑定有运行条件");
                u.identity=host(call).key+"@"+call.SpanStart+"/"+(loaded?.SpanStart.ToString()??"?")+"/"+u.kernel+"/"+u.property;
                u.reason=string.Join(" · ",reasons);db.bindings.Add(u);
            }
        }

        void ShaderDetails(int f,List<Token> t){
            string text=db.files[f].raw;

            foreach(int id in members[f].ToArray()){
                var p=db.parts[id];if(p.kind!="结构体")continue;
                int from=p.start,to=from+p.length;
                var inside=t.Where(x=>x.a>=from&&x.b<=to).ToArray();
                var statement=new List<Token>();
                foreach(var x in inside.SkipWhile(x=>x.text!="{").Skip(1)){
                    if(x.text=="}")break;
                    if(x.text!=";"){statement.Add(x);continue;}
                    if(statement.Count>=2){
                        bool basic=statement.Count==2;
                        var name=statement[1];
                        db.fields.Add(new MemberFact{owner=p.id,type=statement[0].text,name=name.text,line=Line(f,name.a),start=name.a,
                            qualifier=basic&&active[p.id]==name.state?"":"复合声明、条件、矩阵、数组或绑定语义须核对"});
                    }
                    statement.Clear();
                }
            }
            int braces=0;
            for(int i=0;i<t.Count-2;i++){
                if(t[i].text=="{"){braces++;continue;}
                if(t[i].text=="}"){braces--;continue;}
                if(braces>0||t[i].block=="")continue;
                var k=t[i];int start=i;
                bool isStatic=k.text=="static";if(isStatic)start++;
                bool isConst=start<t.Count&&t[start].text=="const";if(isConst)start++;
                if(start+2>=t.Count||!Regex.IsMatch(t[start].text,@"^(?:float|int|uint|bool|half|double)(?:[234](?:x[234])?)?$")||!identifier.IsMatch(t[start+1].text))continue;
                if(t[start+2].text!="="&&t[start+2].text!=";")continue;
                int end=start+2;
                while(end<t.Count&&t[end].text!=";"&&end-start<100)end++;
                if(end>=t.Count||t[end].text!=";")continue;
                string name=t[start+1].text;
                var p=Add(f,k.a,t[end].b,"变量",name,t[start].text+" "+name,t[start].text+" "+name);
                p.condition=k.guard;p.pass=k.pass;blockOf[p.id]=k.block;active[p.id]=k.state;
                if(t[start+2].text=="="&&end>start+3){
                    int a=t[start+3].a,b=t[end-1].b;
                    var n=new NumberFact{owner=p.id,start=a,length=b-a,token=text.Substring(a,b-a),type=t[start].text};
                    if(!isStatic||!isConst||k.guard!=""||!Regex.IsMatch(n.token,@"^\d+(?:\.\d+)?[fFuU]?$")||
                       !Regex.IsMatch(n.type,@"^(float|int|uint)$")||Regex.IsMatch(text,@"(?m)^\s*#\s*(?:define|include|if)"))
                        n.reason="宏、条件、外部依赖、非常量或复杂初始化";
                    db.numbers.Add(n);
                }
                i=end;
            }
        }
    }
}
