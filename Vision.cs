using System.IO;
using OpenCvSharp;

namespace Unsat;

public record Hit(int Item, Rect Box, double Score, int? Count, double DigitScore)
{
    public string Name => Catalog.Names[Item];
    public string Quantity => Count?.ToString() ?? "?";
}
public static class Catalog
{
    public static readonly string[] Names = ["Огромный", "Большой", "Средний", "Маленький", "Скромный", "Икра"];
    public static readonly string[] Files = ["Ogromnii.png", "bolshoi.png", "srednii.png", "malenikii.png", "skromnii.png", "ikra.png"];
}

public sealed class Vision(string folder)
{
    public string Template(int i) => File.Exists(Path.Combine(folder, Catalog.Files[i])) ? Path.Combine(folder, Catalog.Files[i]) : Path.Combine(AppContext.BaseDirectory, Catalog.Files[i]);
    public static Mat Load(string path)
    {
        var image = Cv2.ImDecode(File.ReadAllBytes(path), ImreadModes.Color);
        if (!image.Empty()) return image;
        image.Dispose(); throw new InvalidDataException("Не удалось прочитать изображение");
    }
    public static void Save(Mat image, string path) => File.WriteAllBytes(path, image.ImEncode(".png"));
    static Rect Label(Mat tile, double scale)
    {
        int w = Math.Min(tile.Width, (int)Math.Round(52 * scale));
        return new(tile.Width-w, 1, w, Math.Min(tile.Height-1, (int)Math.Round(18 * scale)));
    }
    // White glyphs, left to right. Preserve the aspect ratio to distinguish narrow ones.
    static List<byte[]> Glyphs(Mat crop)
    {
        using var gray = crop.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var bw = gray.Threshold(159, 255, ThresholdTypes.Binary);
        Cv2.FindContours(bw, out Point[][] contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        var result = new List<byte[]>();
        foreach (var r in contours.Select(c => Cv2.BoundingRect(c)).OrderBy(r => r.X))
        {
            if (r.Height < Math.Max(3, crop.Height * .28) || r.Width > r.Height * 1.4) continue;
            using var glyph = new Mat(bw, r);
            using var norm = glyph.Resize(new Size(Math.Clamp((int)Math.Round(16d*r.Width/r.Height), 1, 20), 16));
            using var canvas = new Mat(16, 20, MatType.CV_8UC1, Scalar.Black);
            using var dst = new Mat(canvas, new Rect(0,0,norm.Width,16));
            norm.CopyTo(dst); canvas.GetArray(out byte[] bytes); result.Add(bytes);
        }
        return result;
    }
    public void Teach(Mat crop, string text)
    {
        var parts = Glyphs(crop);
        if (parts.Count != text.Length || text.Length == 0 || text.Any(c => !"0123456789x".Contains(c)))
            throw new InvalidDataException($"Выделите только цифры и x. Найдено знаков: {parts.Count}");
        for (int i=0; i<parts.Count; i++) File.WriteAllBytes(Path.Combine(folder, text[i]+".glyph"), parts[i]);
    }
    List<(char Key, byte[] Data)> Alphabet()
    {
        List<(char,byte[])> samples = [];
        foreach (var f in Catalog.Files.Take(5))
        {
            using var original = Load(Path.Combine(AppContext.BaseDirectory,f));
            using var crop = new Mat(original, Label(original,1));
            var g = Glyphs(crop);
            if (g.Count >= 2) { samples.Add(('1',g[^2])); samples.Add(('x',g[^1])); }
        }
        foreach (var path in Directory.EnumerateFiles(folder,"?.glyph"))
        {
            var data = File.ReadAllBytes(path);
            if (data.Length == 320) samples.Add((Path.GetFileName(path)[0],data));
        }
        return samples;
    }
    static (int?,double) ReadNumber(Mat tile, double scale, List<(char Key,byte[] Data)> alphabet)
    {
        using var crop = new Mat(tile,Label(tile,scale));
        string text = ""; double score = 1;
        foreach (var g in Glyphs(crop))
        {
            var best = ('?',0d);
            foreach (var (key,data) in alphabet)
            {
                int diff=0, sum=0;
                for(int i=0;i<g.Length;i++) { diff+=Math.Abs(g[i]-data[i]); sum+=g[i]+data[i]; }
                double s=1-(double)diff/Math.Max(1,sum);
                if (s>best.Item2) best=(key,s);
            }
            text+=best.Item1; score=Math.Min(score,best.Item2);
        }
        if (score>=.83 && text.EndsWith('x') && int.TryParse(text[..^1],out int n) && n>0) return (n,score);
        return (null, text.Length==0 ? 0 : score);
    }
    // The game's digit font first; trained glyphs only if even the suffix doesn't match it.
    internal (int?,double) Count(Mat found,double scale,StackDigits digits,ref List<(char Key,byte[] Data)>? alphabet)
        => digits.TryRead(found,scale,out var printed) ? printed : ReadNumber(found,scale,alphabet??=Alphabet());
    public List<Hit> Search(Mat image, Rect area, double scale)
    {
        if (scale is < .5 or > 3 || !double.IsFinite(scale)) throw new ArgumentException("Масштаб: 50–300 %");
        using var region = new Mat(image,area);
        using var gray = region.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var small = gray.Resize(default, .5/scale, .5/scale, InterpolationFlags.Area);
        List<(char Key,byte[] Data)>? alphabet=null;
        using var digits=new StackDigits();
        List<Hit> hits = [];
        for(int i=0;i<Catalog.Files.Length;i++)
        {
            string path=Template(i); if (!File.Exists(path)) continue;
            using var raw=Load(path);
            if (raw.Width<20 || raw.Height<20) continue;
            using var tile=raw.Resize(default,scale,scale,InterpolationFlags.Cubic);
            if (tile.Width>area.Width || tile.Height>area.Height) continue;
            // Each cell column lands on its own subpixel offset (see StackDigits).
            using var shifts=new Owned([..new[]{(.5,0d),(-.5,0d),(0d,.5),(0d,-.5)}.Select(s=>
            {
                var shifted=new Mat();
                using var move=Mat.FromArray(new double[,]{{1,0,s.Item1},{0,1,s.Item2}});
                Cv2.WarpAffine(tile,shifted,move,tile.Size(),InterpolationFlags.Linear,BorderTypes.Replicate);
                return shifted;
            })]);
            using var mono=raw.CvtColor(ColorConversionCodes.BGR2GRAY);
            using var thumb=mono.Resize(default,.5,.5,InterpolationFlags.Area);
            int x=thumb.Width/7, y=thumb.Height/4;
            using var core=new Mat(thumb,new Rect(x,y,thumb.Width-2*x,thumb.Height-y-thumb.Height/5));
            using var scores=new Mat();
            Cv2.MatchTemplate(small,core,scores,TemplateMatchModes.CCoeffNormed);
            using var mask=new Mat(tile.Size(),MatType.CV_8UC1,Scalar.Black);
            Cv2.Rectangle(mask,new Rect(tile.Width/10,tile.Height/4,tile.Width*8/10,tile.Height*55/100),Scalar.White,-1);
            int channels=3*Cv2.CountNonZero(mask);
            for(int k=0;k<200;k++)
            {
                Cv2.MinMaxLoc(scores,out _,out double peak,out _,out Point p);
                if (peak<.54) break;
                Cv2.Rectangle(scores,new Rect(p.X-thumb.Width/3,p.Y-thumb.Height/3,2*thumb.Width/3,2*thumb.Height/3),Scalar.Black,-1);
                int left=(int)Math.Round((p.X-x)*2*scale), top=(int)Math.Round((p.Y-y)*2*scale);
                int pad=(int)Math.Ceiling(3*scale);
                var near=new Rect(left-pad,top-pad,tile.Width+2*pad,tile.Height+2*pad) & new Rect(0,0,region.Width,region.Height);
                if (near.Width<tile.Width || near.Height<tile.Height) continue;
                using var patch=new Mat(region,near);
                using var fine=new Mat();
                Cv2.MatchTemplate(patch,tile,fine,TemplateMatchModes.SqDiff,mask);
                Cv2.MinMaxLoc(fine,out double error,out _,out Point offset,out _);
                double Confidence(double e) => .45*peak+.55*Math.Max(0,1-Math.Sqrt(Math.Max(0,e)/channels)/85);
                // A half-pixel shift gains a few hundredths at most: worth it only near the threshold.
                if (Confidence(error) is >=.75 and <.90)
                {
                    var around=new Rect(offset.X-1,offset.Y-1,tile.Width+2,tile.Height+2) & new Rect(0,0,patch.Width,patch.Height);
                    using var spot=new Mat(patch,around);
                    foreach(var shifted in shifts.Items)
                    {
                        Cv2.MatchTemplate(spot,shifted,fine,TemplateMatchModes.SqDiff,mask);
                        Cv2.MinMaxLoc(fine,out double e,out _,out Point o,out _);
                        if(e<error) { error=e; offset=new(around.X+o.X,around.Y+o.Y); }
                    }
                }
                double confidence=Confidence(error);
                if (!(confidence>=.80)) continue;
                var box=new Rect(area.X+near.X+offset.X,area.Y+near.Y+offset.Y,tile.Width,tile.Height);
                using var found=new Mat(image,box);
                var (count,digitScore)=Count(found,scale,digits,ref alphabet);
                hits.Add(new(i,box,confidence,count,digitScore));
            }
        }
        List<Hit> selected=[];
        static int Area(Rect r)=>r.Width*r.Height;
        foreach(var hit in hits.OrderByDescending(h=>h.Score))
            if (!selected.Any(h=>Area(h.Box & hit.Box) > .45*Math.Min(Area(h.Box),Area(hit.Box)))) selected.Add(hit);
        return selected.OrderBy(h=>h.Box.Y).ThenBy(h=>h.Box.X).ToList();
    }

    sealed class Owned(Mat[] items) : IDisposable
    {
        public Mat[] Items => items;
        public void Dispose() { foreach(var m in items) m.Dispose(); }
    }
}
