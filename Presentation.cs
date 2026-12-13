using System.IO;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Unsat;

public record GiftShare(string Name,long Count,Brush Color,Geometry? Arc);

public sealed partial class Tracker
{
    bool narrow;
    public bool Narrow { get=>narrow; set { if(narrow!=value){narrow=value; Notify(nameof(Narrow));} } }
    public bool Active=>Data.Session!=null;
    public bool CanStart=>!Active;
    public string RunState=>Data.Session==null ? "В ожидании" : Data.Session.Since==null ? "На паузе" : "Идёт фарм";
    public string PauseText=>Active && Data.Session!.Since==null ? "Продолжить" : "Пауза";
    public string SessionMoney=>$"{Data.Session?.Revenue??0:N0} ₽";
    public string SessionGifts=>$"{Data.Session?.Total.Take(5).Sum(x=>(long)x)??0:N0} подарков  ·  {Data.Session?.Total[5]??0:N0} икры";
    public string Hourly
    {
        get
        {
            var run=Data.Session;
            if(run==null) return "—";
            double hours=run.Elapsed(DateTimeOffset.Now).TotalHours;
            return hours<1d/3600 ? "—" : $"{run.Revenue/hours:N0} ₽";
        }
    }
    // Caviar is not loot for sale: it turns into tree points at the base, so stock lists gifts only.
    public string StockTotal=>$"{GiftTotal:N0} подарков";
    public long GiftTotal {get;private set;}
    public GiftShare[] Distribution {get;private set;}=[];
    static readonly Brush[] palette=[Paint(71,224,161),Paint(104,180,254),Paint(175,147,252),Paint(243,192,109),Paint(238,136,149)];
    static Brush Paint(byte r,byte g,byte b)
    {
        var paint=new SolidColorBrush(Color.FromRgb(r,g,b));paint.Freeze();return paint;
    }
    static Geometry? Segment(double start,double fraction)
    {
        if(fraction<=0) return null;
        if(fraction>=1) return new EllipseGeometry(new(80,80),69,69);
        static System.Windows.Point At(double f)=>new(80+69*Math.Sin(Math.Tau*f),80-69*Math.Cos(Math.Tau*f));
        double gap=Math.Min(.0025,fraction*.12);
        var path=new StreamGeometry();
        using(var c=path.Open())
        {
            c.BeginFigure(At(start+gap),false,false);
            c.ArcTo(At(start+fraction-gap),new(69,69),0,fraction-2*gap>.5,SweepDirection.Clockwise,true,false);
        }
        path.Freeze();return path;
    }
    readonly BitmapSource?[] icons=new BitmapSource?[Catalog.Files.Length];
    void LoadIcon(int i)
    {
        var path=cv.Template(i);
        if(!File.Exists(path))return;
        try
        {
            using var stream=File.OpenRead(path);
            var image=new BitmapImage();image.BeginInit();image.StreamSource=stream;
            image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=96;image.EndInit();image.Freeze();icons[i]=image;
        }
        catch(Exception ex) when(ex is IOException or NotSupportedException or FileFormatException) { icons[i]=null; }
    }
    public ListCollectionView Journal {get;private set;}=null!;
    public string[] Categories {get;}=["Все операции","Сессии","Ходки","Фарм и сканы","Продажи","Перемещения","Потери и списания"];
    public int Category {get=>category;set{if(value>=0 && category!=value){category=value;Journal.Refresh();Notify(nameof(Category));}}}
    public string SearchText {get=>search;set{if(value!=search){search=value;Journal.Refresh();Notify(nameof(SearchText));}}}
    int category;
    string search="";
    bool Matches(object item)
    {
        var e=((Row)item).Event;
        bool match=category switch
        {
            1=>e.Kind=="Сессия",2=>e.Kind=="Ходка",3=>e.Kind is "Фарм" or "Автоскан" or "Частичный скан" or "Полный скан" or "Начальный остаток",
            4=>e.Kind=="Продажа",5=>e.Kind=="Перенос",6=>e.Kind is "Потеря" or "Списание",_=>true
        };
        return match && (string.IsNullOrWhiteSpace(search) || e.Kind.Contains(search,StringComparison.OrdinalIgnoreCase) || e.Detail.Contains(search,StringComparison.OrdinalIgnoreCase) || e.Summary.Contains(search,StringComparison.OrdinalIgnoreCase));
    }
    void UpdateOverview()
    {
        Journal=new(History){Filter=Matches};
        var counts=new long[5];
        foreach(var s in Data.Stores)for(int i=0;i<counts.Length;i++)counts[i]+=s.Stock[i];
        GiftTotal=counts.Sum();double start=0;
        Distribution=new GiftShare[counts.Length];
        for(int i=0;i<counts.Length;i++)
        {
            double fraction=counts[i]/(double)Math.Max(1,GiftTotal);
            Distribution[i]=new(Items[i],counts[i],palette[i],Segment(start,fraction));start+=fraction;
        }
        var sessions=History.Where(x=>x.Event.Kind=="Сессия").Take(7).Reverse().ToArray();
        long max=Math.Max(1,sessions.Max(x=>x.Event.Money)??0);
        Bars=sessions.Select(x=>new Bar(x.At.LocalDateTime.ToString("dd.MM HH:mm"),114d*(x.Event.Money??0)/max,$"{x.Event.Money??0:N0} ₽")).ToArray();
    }
}
