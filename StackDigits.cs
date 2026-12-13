using OpenCvSharp;

namespace Unsat;

// The 1440p UI prints tabular digits every 11 pixels. Rows 0–9 and the suffix
// in StackDigits.png contain independent, grayscale samples of individual glyphs.
internal sealed class StackDigits : IDisposable
{
    const int Pitch=11, Width=10, Height=12, Suffix=10;
    public const double Sure=.83;
    const double ReferenceScale=1.34;
    readonly Mat atlas=Calibration.Gray("StackDigits");
    readonly Mat scores=new();
    readonly Mat[][] glyphs=new Mat[Suffix+1][];

    public StackDigits()
    {
        int atlasWidth=atlas.Width;
        for(int row=0;row<glyphs.Length;row++)
        {
            List<Mat> variants=[];
            for(int col=0;col<atlasWidth;col+=Width)
            {
                var glyph=new Mat(atlas,new Rect(col,row*Height,row==Suffix?7:Width,Height));
                if(Cv2.CountNonZero(glyph)==0) { glyph.Dispose(); break; }
                variants.Add(glyph);
                // The game antialiases each counter at its own subpixel offset.
                foreach(var (dx,dy) in new[]{(.5,0d),(-.5,0d),(0d,.5),(0d,-.5)})
                {
                    var shifted=new Mat();
                    using var shift=Mat.FromArray(new double[,]{{1,0,dx},{0,1,dy}});
                    Cv2.WarpAffine(glyph,shifted,shift,glyph.Size(),InterpolationFlags.Linear,BorderTypes.Replicate);
                    variants.Add(shifted);
                }
            }
            glyphs[row]=variants.ToArray();
        }
    }

    double Match(Mat area,int symbol,out Point position) => Match(area,symbol,out position,out _);

    double Match(Mat area,int symbol,out Point position,out Mat glyph)
    {
        double best=-1;
        position=default;
        glyph=glyphs[symbol][0];
        foreach(var sample in glyphs[symbol])
        {
            Cv2.MatchTemplate(area,sample,scores,TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores,out _,out double score,out _,out Point p);
            if(score>best) { best=score; position=p; glyph=sample; }
        }
        return best;
    }

    // Item art behind a counter (the caviar badge ring) is mid-gray, so a digit drawn
    // over it ties with a digit that has more strokes there. Stroke cores are bright:
    // the strokes only one of the two digits has show which one is printed. The
    // rival's strokes are widened by a pixel so that the same stroke drawn a pixel
    // apart (the round ends of 3 and 8) doesn't count as evidence.
    // +1: its own strokes are there, 0: it has none of its own, -1: they are missing.
    static int Evidence(Mat cell,(Mat Glyph,Point At) own,(Mat Glyph,Point At) rival)
    {
        using var mine=Core(cell,own);
        using var theirs=Core(cell,rival);
        using var near=theirs.Dilate(null);
        using var only=new Mat();
        Cv2.Subtract(mine,near,only);
        if(Cv2.CountNonZero(only)<3) return 0;
        return Cv2.Mean(cell,only).Val0>=170 ? 1 : -1;
    }

    static Mat Core(Mat cell,(Mat Glyph,Point At) digit)
    {
        var mask=new Mat(cell.Size(),MatType.CV_8UC1,Scalar.Black);
        using var place=new Mat(mask,new Rect(digit.At,digit.Glyph.Size()));
        Cv2.Threshold(digit.Glyph,place,190,255,ThresholdTypes.Binary);
        return mask;
    }

    // If even the units don't match this font, defer to trained glyphs. After the
    // first digit, an ambiguous or truncated prefix invalidates the entire number.
    public bool TryRead(Mat tile,double scale,out (int?,double) result)
    {
        result=(null,0);
        double ratio=scale/ReferenceScale;
        int w=(int)Math.Round(82*ratio), h=(int)Math.Round(30*ratio);
        if(tile.Width<w || tile.Height<h) return false;
        using var corner=new Mat(tile,new Rect(tile.Width-w,0,w,h));
        using var gray=corner.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var resized=ratio==1 ? null : gray.Resize(new Size(82,30));
        var strip=resized??gray;
        using var end=new Mat(strip,new Rect(strip.Width-20,5,20,24));
        double confidence=Match(end,Suffix,out var p);
        if(confidence<Sure) return false;
        int y=5+p.Y;
        int value=0,place=1,leading=-1;
        for(int x=strip.Width-20+p.X-Pitch;x>=1;x-=Pitch)
        {
            // The bag graphic can cover the bottom half of the blank preceding cell.
            using var top=new Mat(strip,new Rect(x,y,Width,5));
            using var ink=top.Threshold(110,255,ThresholdTypes.Binary);
            if(Cv2.CountNonZero(ink)<3)
            {
                if(leading>0) result=(value,confidence);
                return true;
            }
            using var cell=new Mat(strip,new Rect(x-1,y-1,Width+2,Height+2));
            double best=-1,second=-1;
            int digit=-1,runnerUp=-1;
            var found=new (Mat,Point)[10];
            for(int d=0;d<10;d++)
            {
                double score=Match(cell,d,out var at,out var glyph);
                found[d]=(glyph,at);
                if(score>best) { second=best; runnerUp=digit; best=score; digit=d; }
                else if(score>second) { second=score; runnerUp=d; }
            }
            if(best<Sure) return leading>=0;
            if(best-second<.07)
            {
                int lead=Evidence(cell,found[digit],found[runnerUp]), other=Evidence(cell,found[runnerUp],found[digit]);
                if(lead<=other) return leading>=0;
            }
            confidence=Math.Min(confidence,best);
            value+=digit*place;
            leading=digit;
            place*=10;
        }
        return true;
    }

    public void Dispose()
    {
        foreach(var row in glyphs) foreach(var glyph in row) glyph.Dispose();
        scores.Dispose(); atlas.Dispose();
    }
}
