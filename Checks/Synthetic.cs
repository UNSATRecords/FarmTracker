using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using OpenCvSharp;
using Unsat;
using Rect=OpenCvSharp.Rect;
using Size=OpenCvSharp.Size;

// Counts drawn with the game's own digit samples (StackDigits.png) over real cell corners,
// read by the same code the tracker uses. The corners come from the frames in a folder,
// with their printed counts removed by a per-pixel median: different counts cover
// different pixels, so the caviar ring behind them is recovered, not invented.
// A wrong number is the failure. A rejection costs only a rescan, so it is reported.
static class Synthetic
{
    const int W=82,H=30,Pitch=11,Suffix=10,Base=33;
    const double Sure=StackDigits.Sure;
    sealed record Background(int Item,Mat Gray,int X,int Y);
    sealed record Glyph(Mat Raw,Mat White,Mat Dark);
    readonly record struct Case(int Shift,double Dx,double Dy,double Scale)
    {
        public override string ToString() => $"shift {Shift:+0;-0;0} sub {Dx:0.##},{Dy:0.##} scale {Scale}";
    }
    sealed record Failure(int Item,int Number,int? Read,double Score,Case Case,Mat Image);

    public static void Run(string dir,string folder,string output)
    {
        // By default it yields to a running game: idle priority, half the cores.
        // SYN_FAST=1 takes every core at high priority.
        bool fast=Environment.GetEnvironmentVariable("SYN_FAST")=="1";
        using var self=Process.GetCurrentProcess();
        self.PriorityClass=fast ? ProcessPriorityClass.High : ProcessPriorityClass.Idle;
        int threads=fast ? Environment.ProcessorCount : Math.Max(1,Environment.ProcessorCount/2);
        var cv=new Vision(dir);
        using var atlas=Calibration.Gray("StackDigits");
        var glyphs=Glyphs(atlas);
        var backgrounds=Backgrounds(cv,folder,glyphs[Suffix]);
        Directory.CreateDirectory(output);
        foreach(var bg in backgrounds)
        {
            Console.WriteLine($"Фон {Catalog.Names[bg.Item]}: суффикс в ({bg.X},{bg.Y})");
            Save(bg.Gray,Path.Combine(output,$"bg-{bg.Item}.png"));
        }
        int step=int.TryParse(Environment.GetEnvironmentVariable("SYN_STEP"),out int s) ? s : 1;
        int[] numbers=[..Enumerable.Range(1,999).Where(n=>n%step==0),..Enumerable.Range(0,300).Where(n=>n%step==0).Select(i=>1000+i*30)];
        Case[] cases=[..from shift in new[]{-1,0,1}
                        from sub in new[]{(0d,0d),(.5,0d),(0d,.5),(.5,.5)}
                        from scale in new[]{1,.9965,.99}
                        select new Case(shift,sub.Item1,sub.Item2,scale)];
        int items=Catalog.Names.Length;
        long[] total=new long[items],correct=new long[items],rejected=new long[items],wrong=new long[items];
        int[] kept=new int[items];
        long[,] lengthTotal=new long[items,5],lengthRejected=new long[items,5];
        var failures=new ConcurrentBag<Failure>();
        var rejectedNumbers=new ConcurrentDictionary<(int Item,int Number),int>();
        var reasons=new ConcurrentDictionary<(int Item,string Reason),int>();
        // Best digit score of the cell that stopped a reading: past the number (art behind a
        // blank cell) or inside it (a printed digit that matched poorly).
        var stops=new ConcurrentBag<(int Item,bool Blank,double Best)>();
        var clock=Stopwatch.StartNew();
        var jobs=(from bg in backgrounds from n in numbers select (bg,n)).ToArray();
        Parallel.ForEach(jobs,new ParallelOptions{MaxDegreeOfParallelism=threads},
            ()=>(Digits:new StackDigits(),Alphabet:(List<(char,byte[])>?)null),
            (job,_,local)=>
            {
                var (bg,n)=job;
                int seed=0;
                foreach(var c in cases)
                {
                    using var image=Render(bg,n,seed++,c,glyphs);
                    var alphabet=local.Alphabet;
                    var (read,score)=cv.Count(image,1.34,local.Digits,ref alphabet);
                    local.Alphabet=alphabet;
                    Interlocked.Increment(ref total[bg.Item]);
                    int length=n.ToString().Length;
                    Interlocked.Increment(ref lengthTotal[bg.Item,length]);
                    if(read==n && score>=Sure) { Interlocked.Increment(ref correct[bg.Item]); continue; }
                    bool silent=read is int r && r!=n && score>=Sure;
                    if(silent) Interlocked.Increment(ref wrong[bg.Item]);
                    else
                    {
                        Interlocked.Increment(ref rejected[bg.Item]);
                        Interlocked.Increment(ref lengthRejected[bg.Item,length]);
                        rejectedNumbers.AddOrUpdate((bg.Item,n),1,(_,v)=>v+1);
                        var low=System.Text.RegularExpressions.Regex.Match(local.Digits.Reason,@"^low \d\((\d[,.]\d\d)\).* place (\d+)");
                        if(low.Success)
                            stops.Add((bg.Item,int.Parse(low.Groups[2].Value)>n,double.Parse(low.Groups[1].Value.Replace(',','.'),System.Globalization.CultureInfo.InvariantCulture)));
                        string why=System.Text.RegularExpressions.Regex.Replace(local.Digits.Reason,@"\(\d[,.]\d\d\)","");
                        reasons.AddOrUpdate((bg.Item,why+(c.Dx!=0&&c.Dy!=0?" diag":"")),1,(_,v)=>v+1);
                    }
                    if(silent || Interlocked.Increment(ref kept[bg.Item])<=12)
                        failures.Add(new(bg.Item,n,silent ? read : null,score,c,image.Clone()));
                }
                return local;
            },
            local=>local.Digits.Dispose());
        Console.WriteLine($"Синтетика: {total.Sum()} чисел за {clock.Elapsed.TotalSeconds:F1} с");
        for(int i=0;i<items;i++)
        {
            if(total[i]==0) continue;
            Console.WriteLine($"  {Catalog.Names[i],-10} верно {correct[i],7}  отказ {rejected[i],6} ({100d*rejected[i]/total[i]:F2} %)  НЕВЕРНО {wrong[i]}  по длине: "
                +string.Join("  ",Enumerable.Range(1,4).Where(l=>lengthTotal[i,l]>0).Select(l=>$"{l}зн {100d*lengthRejected[i,l]/lengthTotal[i,l]:F1} %")));
        }
        foreach(var group in failures.Where(f=>f.Read!=null).GroupBy(f=>(f.Number,f.Read)).OrderByDescending(g=>g.Count()).Take(20))
            Console.WriteLine($"  НЕВЕРНО {group.Key.Number} → {group.Key.Read}: {group.Count()} раз, напр. {Catalog.Names[group.First().Item]}, {group.First().Case}");
        foreach(var group in stops.GroupBy(s=>(s.Item,s.Blank)).OrderBy(g=>g.Key.Item))
        {
            var best=group.Select(s=>s.Best).Order().ToList();
            Console.WriteLine($"  Остановка {Catalog.Names[group.Key.Item]} {(group.Key.Blank?"пустая клетка":"цифра")}: {best.Count} шт., оценка мин {best[0]:F2} медиана {best[best.Count/2]:F2} макс {best[^1]:F2}");
        }
        foreach(var item in reasons.GroupBy(p=>p.Key.Item))
            Console.WriteLine($"  Причины {Catalog.Names[item.Key]}: "+string.Join(", ",item.OrderByDescending(p=>p.Value).Take(14).Select(p=>$"[{p.Key.Reason}]×{p.Value}")));
        foreach(var item in rejectedNumbers.GroupBy(p=>p.Key.Item))
            Console.WriteLine($"  Отказы {Catalog.Names[item.Key]}: "+string.Join(", ",item.OrderByDescending(p=>p.Value).ThenBy(p=>p.Key.Number).Take(25).Select(p=>$"{p.Key.Number}×{p.Value}")));
        int saved=0;
        foreach(var f in failures.OrderBy(f=>f.Read==null).ThenBy(f=>f.Item).ThenBy(f=>f.Number))
        {
            if(saved++<80)
                Save(f.Image,Path.Combine(output,$"{(f.Read==null?"reject":"wrong")}-{f.Item}-{f.Number}-{f.Read?.ToString() ?? "x"}-{f.Case.Shift}-{f.Case.Dx}-{f.Case.Dy}-{f.Case.Scale}.png"));
            f.Image.Dispose();
        }
        foreach(var bg in backgrounds) bg.Gray.Dispose();
        foreach(var row in glyphs) foreach(var g in row) { g.Raw.Dispose(); g.White.Dispose(); g.Dark.Dispose(); }
        if(wrong.Sum()>0) throw new Exception($"Синтетика: неверно прочитано {wrong.Sum()} чисел");
    }

    // Each sample is a real crop: background near Base, dark outline below it, ink above it.
    static List<Glyph>[] Glyphs(Mat atlas)
    {
        var rows=new List<Glyph>[Suffix+1];
        for(int row=0;row<rows.Length;row++)
        {
            rows[row]=[];
            for(int col=0,width=atlas.Width;col+10<=width;col+=10)
            {
                var raw=new Mat(atlas,new Rect(col,row*12,row==Suffix?7:10,12)).Clone();
                if(Cv2.CountNonZero(raw)==0) { raw.Dispose(); break; }
                var white=new Mat(); var dark=new Mat();
                raw.ConvertTo(white,MatType.CV_32F,1d/(255-Base),-(double)Base/(255-Base));
                raw.ConvertTo(dark,MatType.CV_32F,-1d/Base,1);
                Cv2.Max(white,0,white); Cv2.Max(dark,0,dark);
                rows[row].Add(new(raw,white,dark));
            }
        }
        return rows;
    }

    static Point? Locate(Mat gray,List<Glyph> suffix)
    {
        using var end=new Mat(gray,new Rect(W-20,5,20,24));
        using var scores=new Mat();
        double best=-1; Point at=default;
        foreach(var g in suffix)
        {
            Cv2.MatchTemplate(end,g.Raw,scores,TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores,out _,out double s,out _,out Point p);
            if(s>best) { best=s; at=p; }
        }
        return best>=Sure ? new Point(W-20+at.X,5+at.Y) : null;
    }

    static List<Background> Backgrounds(Vision cv,string folder,List<Glyph> suffix)
    {
        var corners=new Dictionary<int,List<(Mat Gray,Rect Text,Point At)>>();
        foreach(var path in Directory.EnumerateFiles(folder,"*.png"))
        {
            using var frame=Vision.Load(path);
            var (stash,warehouse,inventory)=Calibration.Visible(frame);
            foreach(var plan in new[]{stash,warehouse,inventory})
            {
                if(plan is not {} p) continue;
                foreach(var hit in cv.Search(frame,p.Area,p.Scale))
                {
                    if(hit.Count is not int n || hit.DigitScore<Sure) continue;
                    double ratio=p.Scale/1.34;
                    int w=(int)Math.Round(W*ratio),h=(int)Math.Round(H*ratio);
                    using var tile=new Mat(frame,hit.Box);
                    using var corner=new Mat(tile,new Rect(tile.Width-w,0,w,h));
                    var gray=corner.CvtColor(ColorConversionCodes.BGR2GRAY);
                    if(ratio!=1) { var r=gray.Resize(new Size(W,H)); gray.Dispose(); gray=r; }
                    if(Locate(gray,suffix) is not {} at) { gray.Dispose(); continue; }
                    int digits=n.ToString().Length;
                    var text=new Rect(at.X-Pitch*digits-2,at.Y-2,Pitch*digits+7+4,12+4) & new Rect(0,0,W,H);
                    (corners.TryGetValue(hit.Item,out var list) ? list : corners[hit.Item]=[]).Add((gray,text,at));
                }
            }
        }
        List<Background> result=[];
        foreach(var (item,list) in corners.OrderBy(p=>p.Key))
        {
            var clean=new Mat(H,W,MatType.CV_8UC1,Scalar.All(0));
            using var missing=new Mat(H,W,MatType.CV_8UC1,Scalar.All(0));
            var values=new List<byte>();
            for(int y=0;y<H;y++)
            for(int x=0;x<W;x++)
            {
                values.Clear();
                foreach(var (gray,text,_) in list)
                    if(!text.Contains(new Point(x,y))) values.Add(gray.At<byte>(y,x));
                if(values.Count==0) { missing.Set(y,x,(byte)255); continue; }
                values.Sort(); clean.Set(y,x,values[values.Count/2]);
            }
            if(Cv2.CountNonZero(missing)>0) Cv2.Inpaint(clean,missing,clean,3,InpaintTypes.Telea);
            var xs=list.Select(c=>c.At.X).Order().ToList(); var ys=list.Select(c=>c.At.Y).Order().ToList();
            result.Add(new(item,clean,xs[xs.Count/2],ys[ys.Count/2]));
            Console.WriteLine($"  {Catalog.Names[item]}: {list.Count} углов, без данных {Cv2.CountNonZero(missing)} пикс.");
            foreach(var (gray,_,_) in list) gray.Dispose();
        }
        return result;
    }

    static Mat Render(Background bg,int number,int seed,Case c,List<Glyph>[] glyphs)
    {
        using var white=new Mat(H,W,MatType.CV_32F,Scalar.All(0));
        using var dark=new Mat(H,W,MatType.CV_32F,Scalar.All(0));
        void Paste(Glyph g,int x,int y)
        {
            var place=new Rect(x,y,g.White.Width,g.White.Height) & new Rect(0,0,W,H);
            if(place.Width<=0 || place.Height<=0) return;
            var from=new Rect(place.X-x,place.Y-y,place.Width,place.Height);
            using var w=new Mat(white,place); using var d=new Mat(dark,place);
            using var gw=new Mat(g.White,from); using var gd=new Mat(g.Dark,from);
            Cv2.Max(w,gw,w); Cv2.Max(d,gd,d);
        }
        int x0=bg.X+c.Shift,y0=bg.Y;
        string text=number.ToString();
        Paste(glyphs[Suffix][(number+seed)%glyphs[Suffix].Count],x0,y0);
        for(int k=0;k<text.Length;k++)
        {
            var options=glyphs[text[^(k+1)]-'0'];
            Paste(options[(number/7+seed+k)%options.Count],x0-Pitch*(k+1),y0);
        }
        using var movedWhite=new Mat(); using var movedDark=new Mat();
        using(var move=Mat.FromArray(new double[,]{{1,0,c.Dx},{0,1,c.Dy}}))
        {
            Cv2.WarpAffine(white,movedWhite,move,white.Size(),InterpolationFlags.Linear);
            Cv2.WarpAffine(dark,movedDark,move,dark.Size(),InterpolationFlags.Linear);
        }
        using var b=new Mat(); bg.Gray.ConvertTo(b,MatType.CV_32F);
        using var keep=new Mat(); movedDark.ConvertTo(keep,MatType.CV_32F,-1,1);
        using var shaded=new Mat(); Cv2.Multiply(b,keep,shaded);
        using var room=new Mat(); shaded.ConvertTo(room,MatType.CV_32F,-1,255);
        using var ink=new Mat(); Cv2.Multiply(room,movedWhite,ink);
        using var result=new Mat(); Cv2.Add(shaded,ink,result);
        using var bytes=new Mat(); result.ConvertTo(bytes,MatType.CV_8U);
        if(c.Scale==1) return bytes.CvtColor(ColorConversionCodes.GRAY2BGR);
        // A slightly downscaled screenshot, anchored at the top-right corner the reader uses.
        using var scale=Mat.FromArray(new double[,]{{c.Scale,0,W*(1-c.Scale)},{0,c.Scale,0}});
        using var scaled=new Mat();
        Cv2.WarpAffine(bytes,scaled,scale,bytes.Size(),InterpolationFlags.Linear,BorderTypes.Replicate);
        return scaled.CvtColor(ColorConversionCodes.GRAY2BGR);
    }

    static void Save(Mat image,string path)
    {
        using var big=image.Resize(default,6,6,InterpolationFlags.Nearest);
        Vision.Save(big,path);
    }
}
