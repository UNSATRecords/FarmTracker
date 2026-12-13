using System.IO;
using OpenCvSharp;

namespace Unsat;

public readonly record struct ScanPlan(Rect Area, double Scale, string Panel);

public static class Calibration
{
    // Measured on 2559×1439 captures; the one-pixel difference from 1440p is rounding.
    const int ReferenceHeight = 1440;
    const double ReferenceScale = 1.34;
    record Anchor(string File, int X, int Y);
    record Panel(string Name, Rect Grid, params Anchor[] Anchors);
    static readonly Panel Inventory = new("Инвентарь", new(1360,290,810,860), new Anchor("Inventory",1640,134));
    static readonly Panel Warehouse = new("Персональный склад", new(450,290,810,860), new Anchor("Warehouse",901,1173));
    // The banner under the grid is replaced while the stash is masking; the squad
    // checkbox caption is always shown, so it comes first.
    static readonly Panel Stash = new("Схрон", new(450,290,810,315), new Anchor("StashSquad",1043,224), new Anchor("Stash",491,637));

    internal static Mat Gray(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory,"Calibration",name+".png");
        return Cv2.ImDecode(File.ReadAllBytes(path),ImreadModes.Grayscale);
    }

    static double Ratio(Mat frame) => Math.Abs(frame.Height-ReferenceHeight)<=1 ? 1 : (double)frame.Height/ReferenceHeight;
    public static ScanPlan Resolve(Mat frame,int store,Rect? manual=null,double? scale=null)
    {
        double factor = scale ?? Math.Round(ReferenceScale*Ratio(frame),2);
        if (manual is {} area) return new(area,factor,"Ручная область");
        var panel = store switch { 0 or 1 => Stash, 2 => Warehouse, 3 => Inventory, _ => throw new ArgumentOutOfRangeException(nameof(store)) };
        return Locate(frame,panel,factor) ?? throw Missing(panel);
    }

    public static (ScanPlan? Stash,ScanPlan? Warehouse,ScanPlan? Inventory) Visible(Mat frame)
    {
        double factor=Math.Round(ReferenceScale*Ratio(frame),2);
        return (Locate(frame,Stash,factor),Locate(frame,Warehouse,factor),Locate(frame,Inventory,factor));
    }

    static ScanPlan? Locate(Mat frame,Panel panel,double factor)
    {
        foreach(var anchor in panel.Anchors)
            if(Locate(frame,panel,anchor,factor) is {} plan) return plan;
        return null;
    }

    static ScanPlan? Locate(Mat frame,Panel panel,Anchor anchor,double factor)
    {
        double ratio=Ratio(frame);
        if (ratio is < .4 or > 2.2) return null;
        int Px(int n) => (int)Math.Round(n*ratio);
        int centerOffset = (frame.Width-Px(2560))/2;
        using var sample=Gray(anchor.File);
        int margin=Px(40);
        var search=new Rect(centerOffset+Px(anchor.X)-margin,Px(anchor.Y)-margin,
            Px(sample.Width)+2*margin,Px(sample.Height)+2*margin);
        var bounds=new Rect(0,0,frame.Width,frame.Height);
        if ((search & bounds)!=search) return null;
        using var patch=new Mat(frame,search);
        using var mono=patch.CvtColor(ColorConversionCodes.BGR2GRAY);
        using var template=ratio==1 ? new Mat(sample,new Rect(0,0,sample.Width,sample.Height)) : sample.Resize(new Size(Px(sample.Width),Px(sample.Height)),0,0,InterpolationFlags.Area);
        using var scores=new Mat();
        Cv2.MatchTemplate(mono,template,scores,TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(scores,out _,out double confidence,out _,out Point peak);
        if (!(confidence>=.78)) return null;
        var grid=new Rect(centerOffset+Px(panel.Grid.X)+peak.X-margin,Px(panel.Grid.Y)+peak.Y-margin,
            Px(panel.Grid.Width),Px(panel.Grid.Height));
        if ((grid & bounds)!=grid) return null;
        return new(grid,factor,panel.Name);
    }

    static InvalidOperationException Missing(Panel panel) => new(
        $"Не подтверждена панель «{panel.Name}». Запись заблокирована. Проверьте хранилище или выделите область вручную.");
}
