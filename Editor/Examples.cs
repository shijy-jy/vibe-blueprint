using System.Linq;
namespace VibeBlueprint
{
    public static class Examples
    {
        static Place Make(Document d, float x,float y,string cn,string en,string hint,string img="",string kind="函数")
        {
            var n=Node.Create(kind,cn,en);n.summary=hint;n.art=img;
            return d.Add(n,x,y);
        }
        static Wire Join(Document d,Place a,Place b,string explain,string kind="数据",int i=0)
        {
            return d.Active.Connect(a,d.Of(a).ports.First(p=>p.output),b,d.Of(b).ports.Where(p=>!p.output).ElementAt(i),kind,explain);
        }
        public static Document Clouds(){
            var d=new Document{title="体积云 Shader",sampleArt=Document.CloudLesson};
            var main=d.Page("云的形状");
            var n=Make(d,0,25,"基础噪声","SampleBaseNoise","控制云团的大致轮廓。","0");
            var w=Make(d,0,280,"天气图","SampleWeather","决定哪些区域有云。","1");
            var b=Make(d,280,132,"基础密度","BaseDensity","根据覆盖率裁剪云团。");
            var r=Make(d,280,398,"细节噪声","SampleDetail","增加小尺度的凹凸变化。","2");
            var e=Make(d,565,245,"边缘侵蚀","ApplyErosion","削弱云边缘的稀薄区域，保留浓密的云芯。");
            var l=Make(d,850,35,"云层光照","LightMarch","沿光照方向累计光学厚度。");
            var f=Make(d,850,325,"画面合成","Composite","将散射光与背景混合。","cloud");
            d.Of(n).Add("代码","采样示例","float n = SampleBaseNoise(p);");
            d.Of(w).Add("代码","XZ 平面采样","float w = SampleWeather(p.xz);");
            d.Of(b).Add("公式","覆盖率重映射","d = saturate(n + w − 1)");
            d.Of(b).AddPort(false,"覆盖率","float");
            d.Of(b).ports[0].name="基础噪声";
            d.Of(b).ports[1].name="密度 d";
            d.Of(r).Add("公式","细节频率","r = R(8p)");
            var edge=d.Of(e);
            edge.ports[0].name="基础密度 d"; edge.ports[0].data="float";
            edge.ports[1].name="侵蚀后密度";edge.ports[1].data="float";
            edge.AddPort(false,"噪声 r","float");
            edge.Add("公式","云边缘侵蚀","ρ = saturate(d − k · r · (1 − d))");
            edge.Add("Markdown","为什么保留云芯","**d** 是基础密度，**r** 是细节噪声，**k** 是侵蚀强度。三者在 0 到 1 之间。\n\n密度越低，边缘权重 1 − d 越大。同样的噪声会从云边缘减去更多密度。");
            edge.Add("表格","数值推演","d | k | r | 结果 ρ\n0.25 | 0.5 | 0.5 | 0.0625\n0.75 | 0.5 | 0.5 | 0.6875");
            edge.Add("代码","HLSL · 示例","float ApplyErosion(float d, float r, float k)\n{\n    float edge = 1.0 - d;\n    return saturate(d - k * r * edge);\n}");
            d.Of(l).Add("公式","光学厚度与透射率",@"T = e^{-τ}");
            d.Of(l).Add("文字","物理含义","τ 为沿光线累计的光学厚度。若密度为零且没有其他介质，τ 为零，透射率为 1。");
            d.Of(f).AddPort(false,"光照","float3");
            d.Of(f).Add("公式","背景合成","C = L + T · sky");
            Join(d,n,b,"采样位置的基础形状值。");
            Join(d,w,b,"根据天气图的覆盖率调节阈值。","数据",1);
            Join(d,b,e,"输入基础相对密度 d，范围 0 到 1。");
            Join(d,r,e,"细节噪声参与边缘侵蚀。","数据",1);
            Join(d,e,l,"沿光线累计介质密度。");
            Join(d,e,f,"视线积分后的透射率决定背景贡献。");
            Join(d,l,f,"累积的散射光。","数据",1);
            var step=d.Page("侵蚀公式推演");
            edge.child=step.id;
            var q=d.Active.Put(d.Of(b),0,80);
            var s=Make(d,290,15,"边缘权重","1 − d","高密度时权重趋近于零。","","数学运算");
            var m=Make(d,580,105,"侵蚀量","k × r × (1 − d)","对边缘施加细节。","","数学运算");
            var outp=Make(d,865,240,"限制结果","saturate","将结果限制到 0 和 1 之间。","","数学运算");
            var rr=d.Active.Put(d.Of(r),290,300);
            d.Of(m).AddPort(false,"细节 r");d.Of(outp).AddPort(false,"基础密度");
            Join(d,q,s,"密度越低，权重越大。");Join(d,s,m,"权重乘以侵蚀强度和噪声。");
            Join(d,rr,m,"复用主画布的细节噪声定义。","数据",1);
            Join(d,m,outp,"先从基础密度中减去侵蚀量。");Join(d,q,outp,"基础密度。","数据",1);
            var proof=d.Page("共享参数 · 字段错位");
            var a=Make(d,0,65,"CPU 写入","Swapped","密度 4，风速 8。两个标量在 C# 中交换了位置。","","结构体");
            var g=Make(d,382,65,"GPU 读取","CloudData","密度读成了 8。请对照两个标量的偏移。","","结构体");
            var test=Make(d,747,100,"读回记录","CSMain","两边步长均为 32 字节，字段含义仍然颠倒。","","知识");
            a.w=293;g.w=293;test.w=258;
            d.Of(a).Add("表格","顺序布局 · 字节偏移","字段 | 偏移\nposition | 0\nspeed | 12\nwind | 16\ndensity | 28",true);
            d.Of(g).Add("表格","声明与读回对照","字段 | 偏移\nposition | 0\ndensity | 12\nwind | 16\nspeed | 28",true);
            d.Of(a).Add("代码","C# · 节选","Vector3 position;\nfloat speed;\nVector3 wind;\nfloat density;");
            d.Of(g).Add("代码","HLSL · 节选","float3 position;\nfloat density;\nfloat3 wind;\nfloat speed;");
            d.Of(test).AddPort(false,"读回");d.Of(test).Add("表格","实验 E1 · 第 1 条","字段 | CPU | GPU\ndensity | 4 | 8\nspeed | 8 | 4",true);
            d.Of(test).Add("文字","来源","独立 Unity 2022.3.62f1c1 实验，Direct3D 11。这里是保存的教学记录，不是实时检测。");
            var link=Join(d,a,g,"GPU 按第 12 字节读取密度，而 CPU 在此写入了风速。","绑定");link.label="32 B";link.note="为什么步长相同还会读错？";
            Join(d,g,test,"第一条读回数据中的两个浮点数颠倒。");
            d.current=main.id;
            d.Validate();return d;
        }
    }
}
