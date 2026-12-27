using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace VibeBlueprint.Source
{
    internal partial class Indexer {
        static string Identity(ISymbol sym) {
            if(sym==null)return "";
            if(sym is IMethodSymbol m)sym=m.ReducedFrom??m;
            sym=sym.OriginalDefinition;
            return (sym.ContainingAssembly?.Identity.Name??"?")+"|"+(sym.GetDocumentationCommentId()??sym.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
        }
        static string SymbolName(ISymbol s)=>s?.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)??"?";
        static string CsType(SyntaxNode d)=>d switch {
            StructDeclarationSyntax=>"结构体", BaseTypeDeclarationSyntax=>"类型",
            BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax=>"函数",
            PropertyDeclarationSyntax or VariableDeclaratorSyntax or EnumMemberDeclarationSyntax=>"变量",
            _=>"其他"
        };
        static string Guard(SyntaxNode n) {
            var path=new List<string>();
            foreach(var a in n.Ancestors()) {
                if(a is IfStatementSyntax cond)path.Add((cond.Else!=null&&cond.Else.Span.Contains(n.Span)?"!":"")+"("+cond.Condition+")");
                else if(a is ForStatementSyntax loop)path.Add("for("+loop.Condition+")");
                else if(a is WhileStatementSyntax w)path.Add("while("+w.Condition+")");
            }
            path.Reverse();return string.Join(" && ",path);
        }
        static string CsName(SyntaxNode node) => node switch {
            InvocationExpressionSyntax i=>i.Expression.ToString(), ObjectCreationExpressionSyntax x=>"new "+x.Type,
            _=>node.ToString()
        };
        static string Compact(string s)=>s.Length>240?s.Substring(0,240)+"…":s;
        void Analyze(SemanticModel model,int f,CompilationGroup g) {
            var z=db.files[f];
            z.group=g.name;z.scope=Hash(string.Join(";",g.symbols)+g.options+g.name);
            var root=model.SyntaxTree.GetRoot();
            var owner=new Dictionary<SyntaxNode,Part>();
            var file=db.parts[members[f][0]];
            file.context=g.name;
            foreach(var t in root.DescendantTrivia(descendIntoTrivia:true)) {
                if(t.IsKind(SyntaxKind.DisabledTextTrivia)||t.IsDirective){
                    var q=Add(f,t.SpanStart,t.Span.End,"宏",t.IsDirective?Compact(t.ToString()):"未启用的 C# 分支","cs-directive:"+Compact(t.ToString()));
                    q.context=g.name;if(!t.IsDirective)q.issue="当前程序集条件未启用，保留原文";
                }
            }
            foreach(var n in root.DescendantNodes()) {
                var kind=CsType(n);
                if(kind=="其他"||n is VariableDeclaratorSyntax&&!(n.Parent?.Parent is BaseFieldDeclarationSyntax))continue;
                var sym=model.GetDeclaredSymbol(n);if(sym==null) continue;
                var d=n is VariableDeclaratorSyntax?n.Parent.Parent:n;
                var p=Add(f,d.SpanStart,d.Span.End,kind,sym.Name,Identity(sym),SymbolName(sym));
                p.stage="CPU";p.context=g.name;p.condition=Guard(d);
                if(sym is IMethodSymbol ms&&ms.MethodKind==MethodKind.LocalFunction)p.key+="|"+d.Parent?.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
                if(sym is IFieldSymbol fs)p.signature=fs.Type.ToDisplayString()+" "+p.signature;
                owner[n]=p;
            }
            Part Host(SyntaxNode n) {
                foreach(var x in n.AncestorsAndSelf())if(owner.TryGetValue(x,out var pc))return pc;
                return file;
            }
            foreach(var n in root.DescendantNodes()) {
                bool call=n is InvocationExpressionSyntax||n is BaseObjectCreationExpressionSyntax;
                if(!call&&!(n is IdentifierNameSyntax))continue;
                var info=model.GetSymbolInfo(n);
                var sym=info.Symbol;
                if(!call&&!(sym is IFieldSymbol or IPropertySymbol or INamedTypeSymbol))continue;
                if(!call&&sym.ContainingAssembly?.Identity.Name!=g.name&&!req.groups.Any(a=>a.name==sym.ContainingAssembly?.Identity.Name))continue;
                var host=Host(n);
                var u=Link(host,n.SpanStart,n.Span.Length,Compact(CsName(n)),call?"调用":sym is INamedTypeSymbol?"引用":
                    n.Ancestors().OfType<AssignmentExpressionSyntax>().Any(a=>a.Left.Span.Contains(n.Span))?"写":"读",Guard(n));
                u.key=Identity(sym);u.info=SymbolName(sym);
                if(sym==null) {
                    u.reason="未知 · "+(info.CandidateReason==CandidateReason.None?"动态调用或缺少引用":info.CandidateReason.ToString());
                    if(info.CandidateSymbols.Length>0)u.info=string.Join(" / ",info.CandidateSymbols.Take(8).Select(SymbolName));
                    continue;
                }
                if(call&&model.GetOperation(n) is IInvocationOperation op){
                    u.info+=" ["+string.Join(", ",op.Arguments.Select(a=>(a.Parameter?.Name??"?")+"="+
                        (a.Value.ConstantValue.HasValue?(a.Value.ConstantValue.Value?.ToString()??"null"):Compact(a.Value.Syntax.ToString()))))+"]";
                    if(op.IsVirtual)u.info+=" · 静态声明，运行时分派未确定";
                }
            }
            Gather(model,f,owner,Host);
            var errors=model.GetDiagnostics().Where(e=>e.Severity==DiagnosticSeverity.Error).ToList();
            foreach(var e in errors.Take(100)) {
                var a=e.Location.SourceSpan;int line=Line(f,a.Start);
                var p=Add(f,a.Start,a.End,"未知",e.Id+" · "+line,"diagnostic:"+e.Id+":"+line);
                p.issue=Compact(e.GetMessage());
            }
            if(errors.Count>0)file.issue+=" 编译诊断 "+errors.Count+" 项（列出前 100 项）";
        }
        void Roslyn() {
            var metadata=new Dictionary<string,MetadataReference>(StringComparer.OrdinalIgnoreCase);
            var libs=new Dictionary<string,Compilation>(StringComparer.OrdinalIgnoreCase);
            var remaining=req.groups.Where(g=>g.files.Any(x=>byPath.ContainsKey(x))).ToList();
            while(remaining.Count>0) {
                var g=remaining.FirstOrDefault(group=>!group.refs.Any(x=>remaining.Any(other=>other.name==Path.GetFileNameWithoutExtension(x))))??remaining[0];
                remaining.Remove(g);
                Progress("C# 语义 · "+g.name+" · 余 "+remaining.Count);
                var parse=new CSharpParseOptions(LanguageVersion.CSharp9,preprocessorSymbols:g.symbols.Where(s=>SyntaxFacts.IsValidIdentifier(s)));
                var trees=new List<SyntaxTree>();
                foreach(string path in g.files.Distinct(StringComparer.OrdinalIgnoreCase)){
                    try {
                        string disk=inventory.TryGetValue(path,out var u)?u.disk:path;
                        string raw=byPath.TryGetValue(path,out int f)?db.files[f].raw:File.ReadAllText(disk);
                        trees.Add(CSharpSyntaxTree.ParseText(raw,parse,path));
                    }catch(Exception ex){db.warnings.Add(g.name+" 源文件缺失 · "+Path.GetFileName(path)+" · "+ex.GetType().Name);}
                }
                var refs=new List<MetadataReference>();
                foreach(string path in g.refs.Distinct(StringComparer.OrdinalIgnoreCase)) {
                    string id=Path.GetFileNameWithoutExtension(path);
                    if(libs.TryGetValue(id,out var lib)){refs.Add(lib.ToMetadataReference());continue;}
                    try {
                        if(!metadata.TryGetValue(path,out var r))metadata[path]=r=MetadataReference.CreateFromFile(path);
                        refs.Add(r);
                    }catch(Exception ex){db.warnings.Add(g.name+" 引用缺失 · "+id+" · "+ex.GetType().Name);}
                }
                var comp=CSharpCompilation.Create(g.name,trees,refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:g.options=="unsafe"));
                libs[g.name]=comp;
                foreach(var tree in trees)if(byPath.TryGetValue(tree.FilePath,out int f)) {
                    try { Analyze(comp.GetSemanticModel(tree),f,g); }
                    catch(Exception ex) {db.parts[members[f][0]].issue="语义不完整 · "+ex.GetType().Name;db.warnings.Add(tree.FilePath+" · "+ex.GetType().Name);}
                }
            }
            var defs=db.parts.Where(p=>p.stage=="CPU").ToLookup(p=>p.key);
            foreach(var p in db.parts.Where(x=>CS(db.files[x.file].path))) {
                if(p.kind=="文件"&&p.context=="")p.issue+=" 未进入当前 Unity 程序集，只有原文";
                foreach(var u in p.links) {
                    if(u.key=="")continue;
                    var decls=defs[u.key].ToArray();
                    u.ids.AddRange(decls.Select(v=>v.id));
                    u.certain=decls.Length==1;
                    if(!u.certain)u.reason=decls.Length==0?"已解析符号 · 声明在库或范围外":"分部或多处定义 · 待定位";
                }
            }
        }
    }
}
