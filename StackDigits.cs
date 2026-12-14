using OpenCvSharp;

namespace Unsat;

// The 1440p UI prints tabular digits every 11 pixels. Rows 0–9 and the suffix
// in StackDigits.png contain independent, grayscale samples of individual glyphs.
internal sealed class StackDigits : IDisposable
{
    const int Pitch=11, Width=10, Height=12, Suffix=10;
    // Per sample: the original, four half-pixel shifts along an axis, four diagonal ones.
    static readonly (double X,double Y)[] Shifts=[(.5,0),(-.5,0),(0,.5),(0,-.5),(.5,.5),(.5,-.5),(-.5,.5),(-.5,-.5)];
    const int Variants=9, Axial=5;
    public const double Sure=.83;
    // No digit fits a blank cell over item art (the caviar chain left of four digits, the
    // white bag left of three) better than .39. Printed digits over that bag can score as
    // low as .37, so a number ends at such a cell only once three digits are read: a
    // lower bound would truncate it silently. Over the chain digits never score that low.
    const double Blank=.36;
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
                // The game antialiases each counter at its own subpixel offset, on both axes.
                foreach(var (dx,dy) in Shifts)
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

    // Scores every variant. The glyph returned for stroke evidence is the best one that is
    // not shifted diagonally: blurred on both axes, its stroke cores thin out and move.
    double Match(Mat area,int symbol,out Point position,out (Mat Glyph,Point At) strokes)
    {
        double best=-1,axial=-1;
        position=default;
        strokes=(glyphs[symbol][0],default);
        var samples=glyphs[symbol];
        for(int i=0;i<samples.Length;i++)
        {
            Cv2.MatchTemplate(area,samples[i],scores,TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores,out _,out double score,out _,out Point p);
            if(score>best) { best=score; position=p; }
            if(i%Variants<Axial && score>axial) { axial=score; strokes=(samples[i],p); }
        }
        return best;
    }

    // Item art behind a counter (the caviar badge ring) is mid-gray, so a digit drawn
    // over it ties with a digit that has more strokes there. Stroke cores are bright:
    // the strokes only one of the two digits has show which one is printed. The
    // rival's strokes are widened by a pixel so that the same stroke drawn a pixel
    // apart (the round ends of 3 and 8) doesn't count as evidence.
    // +1: its own strokes are there, 0: it has none of its own, -1: they are missing.
    // Ink is how bright the strokes both digits share are in this very cell: a blurred
    // or downscaled counter is dimmer everywhere. A 3's curled ends leave the 8 as few as
    // two pixels of its own on the ring, and a 6 found a pixel apart from the 8 leaves it
    // one. A stroke core is never background-dark, so one such pixel proves the stroke is
    // missing; mid-gray (the ring) takes two. Two bright pixels can be the edge of a
    // neighbouring stroke, so presence needs three.
    static int Evidence(Mat cell,(Mat Glyph,Point At) own,(Mat Glyph,Point At) rival)
    {
        using var mine=Core(cell,own);
        using var theirs=Core(cell,rival);
        using var shared=new Mat();
        Cv2.BitwiseAnd(mine,theirs,shared);
        double ink=Cv2.Mean(cell,Cv2.CountNonZero(shared)>0 ? shared : mine).Val0;
        using var near=theirs.Dilate(null);
        using var only=new Mat();
        Cv2.Subtract(mine,near,only);
        int count=Cv2.CountNonZero(only);
        if(count==0) return 0;
        double mean=Cv2.Mean(cell,only).Val0;
        if(mean<ink-40) return count>=2 || mean<110 ? -1 : 0;
        if(mean<ink-25) return 0;
        return count<3 ? 0 : 1;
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
        Reason="";
        if(confidence<Sure) { Reason=$"suffix {confidence:F2}"; return false; }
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
            var found=new (Mat Glyph,Point At)[10];
            for(int d=0;d<10;d++)
            {
                double score=Match(cell,d,out _,out found[d]);
                if(score>best) { second=best; runnerUp=digit; best=score; digit=d; }
                else if(score>second) { second=score; runnerUp=d; }
            }
            if(best<Sure)
            {
                if(leading>0 && place>=1000 && best<Blank) result=(value,confidence);
                else Reason=$"low {digit}({best:F2})/{runnerUp}({second:F2}) place {place}";
                return leading>=0;
            }
            if(best-second<.07)
            {
                // One digit is printed in one place: compare both where the leader matched.
                var rival=(found[runnerUp].Glyph,found[digit].At);
                int lead=Evidence(cell,found[digit],rival), other=Evidence(cell,rival,found[digit]);
                if(lead<=other) { Reason=$"tie {digit}/{runnerUp} {lead}:{other} place {place}"; return leading>=0; }
            }
            confidence=Math.Min(confidence,best);
            value+=digit*place;
            leading=digit;
            place*=10;
        }
        Reason="no room left of the number";
        return true;
    }

    // Why the last reading was refused, for the synthetic check; empty after a success.
    internal string Reason { get; private set; }="";
    public void Dispose()
    {
        foreach(var row in glyphs) foreach(var glyph in row) glyph.Dispose();
        scores.Dispose(); atlas.Dispose();
    }
}
