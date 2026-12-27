using System.Linq;

namespace VibeBlueprint
{
    public static class LogicExample{
        static Place Add(Document d,int x,int y,string name,string symbol,string summary,string kind,string file,string stage,string role,string step){
            var n=Node.Create(kind,name,symbol);
            n.file=file;n.stage=stage;n.summary=summary;
            if(stage=="Compute"){n.passName="MarchClouds";n.threads="8 × 8 × 1";}
            if(stage=="Fragment")n.passName="CloudResolve";
            var p=d.Add(n,x,y);p.step=step;p.role=role;return p;
        }
        static Wire Link(Document d,Place a,Place b,string type,string condition="",string why="",int dest=0){
            bool loose=type=="自由";var c=d.Active;
            var w=c.Connect(a,loose?null:d.Of(a).ports.First(p=>p.output),b,loose?null:d.Of(b).ports.Where(p=>!p.output).ElementAt(dest),type,why);
            w.condition=condition;return w;
        }
        public static Document Create(){
            var d=Examples.Clouds();d.title="体积云 · 时序采样";
            var edge=d.nodes.First(n=>n.symbol=="ApplyErosion");
            edge.file="CloudDensity.hlsl";edge.stage="Compute";edge.signature="float ApplyErosion(float d, float r, float k)";
            var main=d.Page("两次采样与跨帧");
            var start=Add(d,0,128,"提交云参数","Dispatch","CPU 提交覆盖率、噪声强度与帧编号。","函数","CloudPass.cs","CPU","调度","01");
            start.args="帧 t";d.Of(start).art="1";d.Of(start).Add("代码","示意 · 主机端","cmd.DispatchCompute(cs, kernel, groupsX, groupsY, 1);");
            var a=main.Put(edge,312,0);a.role="调用";a.args="云边 · d = 0.25";a.step="02a";a.before="0.25";a.after="0.0625";a.note="两次调用共享同一份函数。此处取 k = r = 0.5。";
            var b=main.Put(edge,312,304);b.role="调用";b.args="云芯 · d = 0.75";b.step="02b";b.before="0.75";b.after="0.6875";b.note="这里使用相同的噪声与侵蚀系数，只改变基础密度。";
            var march=Add(d,625,130,"沿视线累积","MarchClouds","按步长积分两处采样值，累积散射与透射。","循环","MarchClouds.compute","Compute","循环入口","03");
            var m=d.Of(march);m.ports[0].name="云边";m.ports[1].name="当前帧";m.AddPort(false,"云芯","float");march.args="步数 ≤ 64";
            m.Add("公式","单步透射率","T' = T × exp(−σₜ ρ Δs)");m.Add("文字","假设","分段常密度示意。相对密度通过消光系数换算为单位长度的衰减。教学例子没有采集实际 GPU 值。");
            var history=Add(d,935,0,"历史缓冲","History[t−1]","检查重投影是否越界，避免沿用失效历史。","资源","CloudResolve.hlsl","Fragment","读","04");
            history.args="上一帧";d.Of(history).art="0";
            var resolve=Add(d,935,305,"时序合成","ResolveCloud","历史有效时与当前帧混合，否则只用当前帧。","Pass","CloudResolve.hlsl","Fragment","写","05");
            var outNode=d.Of(resolve);outNode.art="cloud";outNode.ports[0].name="当前帧";outNode.ports[1].name="输出";outNode.AddPort(false,"历史","float4");
            outNode.Add("代码","示例 · 帧间混合","float4 result = valid ? lerp(now, history, 0.85) : now;");
            Link(d,start,a,"调用","","以稀薄区域的相对密度作为实参。");
            Link(d,start,b,"调用","","以核心区域的相对密度作为实参。");
            Link(d,a,march,"数据","","云边密度降低到 0.0625。");
            Link(d,b,march,"数据","","云芯密度仍为 0.6875。",1);
            Link(d,march,resolve,"写","","当前帧的积分结果。");
            Link(d,history,resolve,"读","valid","历史缓冲有效且像素没有越界才读取。",1);
            Link(d,resolve,history,"跨帧","t → t+1","当前输出写入下一帧的只读历史，使用交替缓冲。");
            var loop=d.Page("步进 · 分支与循环");m.child=loop.id;
            var gate=Add(d,0,170,"细节变体","CLOUD_DETAIL","编译时选择细节噪声路径。","宏","MarchClouds.compute","Compute","条件编译","01");
            d.Of(gate).macro="#if defined(CLOUD_DETAIL)";
            var sample=Add(d,290,0,"三维密度","SampleDensity","采样世界坐标上的体积纹理。","函数","CloudDensity.hlsl","Compute","调用","02a");
            d.Of(sample).signature="float SampleDensity(float3 worldPos)";sample.args="float3 p";d.Of(sample).art="0";
            var alt=Add(d,290,325,"二维密度","SampleDensity","低成本变体只采样天气图。","函数","Weather.hlsl","Compute","调用","02b");
            d.Of(alt).signature="float SampleDensity(float2 uv)";alt.args="float2 uv";d.Of(alt).art="1";
            var update=Add(d,610,165,"更新透射率","T","乘上当前小段的透射率，记录更新前后的值。","变量","MarchClouds.compute","Compute","更新","03");
            update.before="Tᵢ";update.after="Tᵢ₊₁";update.args="T *= exp(−τ)";d.Of(update).Add("公式","单步更新","Tᵢ₊₁ = Tᵢ × exp(−σₜ ρ Δs)");
            var test=Add(d,910,165,"是否继续","ShouldMarch","剩余能量足够且没有达到步数上限时前进。","分支","MarchClouds.compute","Compute","判断","04");
            test.condition="T > 0.01 && i < 63";
            var step=Add(d,910,-95,"前进一步","i++","沿射线前进 Δs 后重新选择当前采样点。","循环","MarchClouds.compute","Compute","迭代","05");
            step.before="i";step.after="i + 1";
            var stop=Add(d,910,435,"退出循环","break","输出最后一次累积的结果。","跳转","MarchClouds.compute","Compute","退出","06");
            var lesson=Add(d,610,446,"为什么能早停","Early exit","剩余贡献通常更小。这是近似，需结合亮度上界判断。","知识","","","说明","");lesson.role="";
            Link(d,gate,sample,"宏","DETAIL");Link(d,gate,alt,"宏","!DETAIL");
            Link(d,sample,update,"数据");Link(d,alt,update,"数据");
            Link(d,update,test,"写");Link(d,test,step,"分支","继续");Link(d,step,gate,"迭代","i + 1");
            Link(d,test,stop,"跳转","退出");Link(d,lesson,stop,"自由","","解释线，不进入计算路径。").label="原理";
            d.sheets.Remove(main);d.sheets.Remove(loop);d.sheets.Insert(0,main);d.sheets.Insert(1,loop);
            d.current=main.id;d.migration="V0.3 手工教学示例 · 路径、代码名与数值来自设计推演，不代表已读取工程或 GPU。";
            d.Validate();return d;
        }
    }
}
