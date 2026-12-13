using OpenCvSharp;

namespace Unsat;

// The 1440p UI prints tabular digits every 11 pixels. Rows 0–9 and the suffix
// in StackDigits.png contain independent, grayscale samples of individual glyphs.
internal sealed class StackDigits : IDisposable
{
    const int Pitch=11, Width=10, Height=12, Suffix=10;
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
            }
            glyphs[row]=variants.ToArray();
        }
    }

    double Match(Mat area,int symbol,out Point position)
    {
        double best=-1;
        position=default;
        foreach(var sample in glyphs[symbol])
        {
            Cv2.MatchTemplate(area,sample,scores,TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(scores,out _,out double score,out _,out Point p);
            if(score>best) { best=score; position=p; }
        }
        return best;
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
        if(confidence<.83) return false;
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
            int digit=-1;
            for(int d=0;d<10;d++)
            {
                double score=Match(cell,d,out _);
                if(score>best) { second=best; best=score; digit=d; }
                else if(score>second) second=score;
            }
            if(best<.83 || best-second<.07) return leading>=0;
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
