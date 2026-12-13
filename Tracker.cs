using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenCvSharp;

namespace Unsat;

public sealed class Command(Action<string> run) : ICommand
{
    public bool CanExecute(object? parameter)=>true;
    public event EventHandler? CanExecuteChanged { add {} remove {} }
    public void Execute(object? parameter)=>run((string)parameter!);
}
public sealed class Card : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name {get;private set;}="";
    public string Location {get;private set;}="";
    public string Scan {get;private set;}="";
    public string Value {get;private set;}="";
    public string Inventory {get;private set;}="";
    public string Count {get;private set;}="";
    public string Caviar {get;private set;}="";
    // The compact list has one line per storage, so both counts share it.
    public string Total {get;private set;}="";
    public void Update(Store store,long value)
    {
        Name=store.Name;
        Location=store.Active ? store.Location : "Свободное место";
        Scan=store.Scanned?.LocalDateTime.ToString("dd.MM.yy HH:mm:ss")??"Не сканировалось";
        Value=$"{value:N0} ₽";
        Inventory=new Entry("","",store.Stock).Summary;
        Count=State.Amount(store.Stock.Take(State.Caviar).Sum(n=>(long)n),0);
        Caviar=store.Stock[State.Caviar] is >0 and var caviar ? $"{caviar:N0} икры" : "";
        Total=State.Amount(store.Stock);
        PropertyChanged?.Invoke(this,new(null));
    }
}
public record Bar(string Label,double Height,string Value);
public record Line(string Name,string Old,string Found) { public string Amount {get;set;}=Found; }
public record Price(string Name,string File,BitmapSource? Icon)
{
    public string Amount {get;set;}="";
    public string Status=>Icon==null ? "Нет эталона" : "Подключён";
}
public record StackRow(Hit Hit,int Index)
{
    public bool Include {get;set;}=true;
    public string Amount {get;set;}=Hit.Quantity;
    public string Label => $"{Index}   {Hit.Name}   {Hit.Score:P0}  /  {Hit.DigitScore:P0}";
}
public sealed partial class Tracker : INotifyPropertyChanged, IDisposable
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<ScanOutcome>? ScanSignal;
    bool soundEnabled;
    public bool SoundEnabled
    {
        get=>soundEnabled;
        set
        {
            if(value==soundEnabled) return;
            ledger.Setting("sound",value?"1":"0");
            soundEnabled=value;
            Notify(nameof(SoundEnabled));
        }
    }
    void Signal(ScanOutcome result)
    {
        if(soundEnabled) ScanSignal?.Invoke(result);
    }
    static ScanOutcome Classify(State before,State after)
    {
        if(before.Session is {} previous && after.Session is {} current && !previous.Total.AsSpan().SequenceEqual(current.Total))
            return ScanOutcome.Farm;
        bool changed=false;
        for(int item=0;item<Catalog.Names.Length;item++)
        {
            bool increased=false,decreased=false;
            for(int i=0;i<after.Stores.Length;i++)
            {
                var old=before.Stores[i]; var next=after.Stores[i];
                increased|=next.Stock[item]>old.Stock[item];
                decreased|=next.Stock[item]<old.Stock[item];
                changed|=old.Scanned==null && next.Scanned!=null;
            }
            if(increased && decreased) return ScanOutcome.Transfer;
            changed|=increased || decreased;
        }
        return changed ? ScanOutcome.Saved : ScanOutcome.Unchanged;
    }
    void Notify(string name="")=>PropertyChanged?.Invoke(this,new(name));
    readonly Ledger ledger;
    readonly Vision cv;
    readonly string templateFolder;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    State Data=>ledger.Data;
    public Capture? Camera {get;private set;}
    public ICommand Act {get;}
    public Func<string,bool> Confirm {get;init;} = message=>System.Windows.MessageBox.Show(message,"UNSAT Records",System.Windows.MessageBoxButton.YesNo,System.Windows.MessageBoxImage.Question,System.Windows.MessageBoxResult.No)==System.Windows.MessageBoxResult.Yes;
    public Action<string>? WindowAction {get;set;}
    public string Status {get;private set;}="Выберите хранилище и окно захвата в настройках";
    public int Tab {get;set;}
    public string[] Items=>Catalog.Names;
    public string[] Names {get;private set;}=[];
    public Card[] Cards {get;}=[new(),new(),new(),new()];
    public Price[] Prices {get;private set;}=[];
    public List<Row> History {get;private set;}=[];
    public Bar[] Bars {get;private set;}=[];
    public string Balance=>$"{Data.Balance:N0} ₽";
    public int Other {get;set;}=3;
    public int Item {get;set;}
    public string StoreName {get;set;}="";
    public string Location {get;set;}="";
    public bool IsStash=>selected<2;
    int selected;
    public int Selected
    {
        get=>selected;
        set
        {
            if(value<0 || value==selected) return;
            selected=value; ledger.Setting("selected",value.ToString()); ClearFrame(); LoadStore(); ResetOrder(); Notify();
        }
    }
    Hotkeys? hotkeys;
    Dictionary<string,Shortcut?> bindings;
    public BindingRow[] Bindings {get;}
    string KeyLabel(string action)=>bindings[action]?.ToString()??"нет клавиши";
    public string Scale {get;set;}="";
    public string CalibrationInfo {get;private set;}="";
    public string Area {get;set;}="";
    int sourceMode;
    string? displayId;
    public Display[] Screens {get;private set;}=[];
    public int SourceMode
    {
        get=>sourceMode;
        set
        {
            if(value is not (0 or 1) || sourceMode==value) return;
            sourceMode=value;
            ledger.Setting("source",value==0?"monitor":"window");
            if(value==0) RefreshScreens();
            Notify(nameof(SourceMode)); Notify(nameof(IsMonitor)); Notify(nameof(IsWindow)); Notify(nameof(Target));
            Report("Источник: "+Target);
        }
    }
    public bool IsMonitor=>sourceMode==0;
    public bool IsWindow=>sourceMode==1;
    public Display? Screen
    {
        get=>Screens.FirstOrDefault(d=>d.Id==displayId);
        set
        {
            if(value==null || value.Id==displayId) return;
            displayId=value.Id;
            ledger.Setting("display",displayId);
            Notify(nameof(Screen)); Notify(nameof(Target));
            Report("Для захвата выбран "+value.Label);
        }
    }
    public string Target=>IsMonitor ? Screen?.Label ?? "Монитор недоступен" : Camera?.Name ?? "Окно не выбрано";
    void RefreshScreens()
    {
        Screens=Displays.List();
        if(displayId==null) Screen=Screens.FirstOrDefault(d=>d.Primary) ?? Screens.FirstOrDefault();
        Notify(nameof(Screens)); Notify(nameof(Screen)); Notify(nameof(Target));
    }
    public string ScanText=>"Автоскан   ·   "+KeyLabel("scan");
    public string ShortcutHelp=>$"Авто: {KeyLabel("scan")}    /    Схрон 1: {KeyLabel("stash1")}    /    Схрон 2: {KeyLabel("stash2")}";
    public string SessionKeys=>$"Старт: {KeyLabel("start")}    /    Пауза: {KeyLabel("pause")}    /    Ходка: {KeyLabel("trip")}";
    Mat? lastAuto;
    int? reviewStore;
    DateTimeOffset autoTime;
    public bool HasReview=>reviewStore!=null;
    public bool CanExport=>lastAuto!=null || frame!=null;
    DateTimeOffset OriginalTime=>lastAuto!=null ? autoTime : captured;
    public string ExportLabel=>CanExport ? $"Сохранить PNG  ·  {OriginalTime.LocalDateTime:HH:mm:ss}" : "Сохранить PNG";
    public string GlyphText {get;set;}="1x";
    public string SelectionText=>Selection.Width==0 ? "Выделите прямоугольник мышью" : $"{Selection.X} {Selection.Y} {Selection.Width} {Selection.Height}";
    public Rect Selection {get;private set;}
    public BitmapSource? Preview {get;private set;}
    public StackRow[] Hits {get;private set;}=[];
    public Line[] Lines {get;private set;}=[];
    public bool Full {get;set;}
    public int Reason {get;set;}=-1;
    public bool Ready=>Lines.Length>0;
    public bool Idle=>!busy;
    bool busy;
    Mat? frame;
    DateTimeOffset captured;
    int[] pages=new int[6];
    int pageCount;
    bool pageSaved;
    public string PageLabel=>$"Страниц учтено: {pageCount}";
    public string SessionLabel=>Data.Session is {} r ? $"{(r.Since==null?"Пауза":"Идёт фарм")}   /   Ходка {r.Trip}" : "Нет активной сессии";
    static string Clock(TimeSpan t)=>$"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    public string Time=>Clock(Data.Session?.Elapsed(DateTimeOffset.Now)??TimeSpan.Zero);
    public string Totals=>Data.Session is {} r ? $"Подарки   {r.Total.Take(5).Sum(x=>(long)x):N0}     •     Икра   {r.Total[5]:N0}     •     {r.Revenue:N0} ₽" : "Подарки   0     •     Икра   0     •     0 ₽";
    public string Rates
    {
        get
        {
            var r=Data.Session; double h=r?.Elapsed(DateTimeOffset.Now).TotalHours??0;
            return r==null || h<1d/3600 ? "— / час" : $"{r.Total.Take(5).Sum(n=>(long)n)/h:N1} подарков/ч     ·     {r.Total[5]/h:N1} икры/ч     ·     {r.Revenue/h:N0} ₽/ч";
        }
    }
    public string Breakdown=>Data.Session is {} r ? new Entry("","",r.Total).Summary : "";
    public string CurrentTrip=>Data.Session is {} r ? $"За ходку: {r.Current.Take(5).Sum(x=>(long)x)} подарков  ·  {r.Current[5]} икры  ·  {r.TripRevenue:N0} ₽" : "Ходка не начата";
    public string LastScan=>Data.Stores.Max(s=>s.Scanned) is {} at ? $"Скан: {at.LocalDateTime:HH:mm:ss}" : "Нет сканов";
    public Tracker(string folder)
    {
        Directory.CreateDirectory(folder); ledger=new(Path.Combine(folder,"records.sqlite")); cv=new(folder); templateFolder=folder;
        selected=int.Parse(ledger.Setting("selected")??"0");
        var key=Enum.Parse<Key>(ledger.Setting("key")??"F8");
        const ModifierKeys sessionMods=ModifierKeys.Control|ModifierKeys.Alt;
        Bindings=[
            new("scan","Автоскан",new Shortcut(key)),
            new("stash1","Схрон №1",new Shortcut(key,ModifierKeys.Control)),
            new("stash2","Схрон №2",new Shortcut(key,ModifierKeys.Shift)),
            new("start","Старт сессии",new Shortcut(Key.F9,sessionMods)),
            new("pause","Пауза / продолжить",new Shortcut(Key.F10,sessionMods)),
            new("trip","Завершить ходку",new Shortcut(Key.F11,sessionMods))
        ];
        if(ledger.Setting("bindings") is {} json)
        {
            var stored=System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,Shortcut?>>(json)!;
            foreach(var row in Bindings) if(stored.TryGetValue(row.Action,out var chord)) row.Set(chord);
        }
        bindings=Bindings.ToDictionary(b=>b.Action,b=>b.Value);
        soundEnabled=ledger.Setting("sound")!="0";
        sourceMode=ledger.Setting("source")=="window" ? 1 : 0;
        displayId=ledger.Setting("display");
        RefreshScreens();
        Status=IsMonitor ? $"{Target}  ·  {ShortcutHelp}" : "Выберите окно захвата в настройках";
        for(int i=0;i<icons.Length;i++)LoadIcon(i);
        Act=new Command(RunAction); LoadStore(); Refresh();
        timer.Tick+=(_,_)=>{if(Data.Session?.Since!=null){Notify(nameof(Time)); Notify(nameof(Rates));Notify(nameof(Hourly));}}; timer.Start();
    }
    public void Attach(nint hwnd)
    {
        Camera=new(hwnd);
        hotkeys=new(hwnd,RunAction);
        try { hotkeys.Bind(bindings); }
        catch(InvalidOperationException e) { Report("Клавиши не подключены. "+e.Message); }
    }
    void BindKeys()
    {
        var next=Bindings.ToDictionary(b=>b.Action,b=>b.Value);
        hotkeys!.Bind(next);
        try { ledger.Setting("bindings",System.Text.Json.JsonSerializer.Serialize(next)); }
        catch(Microsoft.Data.Sqlite.SqliteException) { hotkeys.Bind(bindings); throw; }
        bindings=next;
        Notify(nameof(ScanText)); Notify(nameof(ShortcutHelp)); Notify(nameof(SessionKeys));
    }
    void LoadStore()
    {
        var s=Data.Stores[selected]; StoreName=s.Name; Location=s.Location;
        Area=ledger.Setting("area"+selected)??""; Scale=ledger.Setting("scale"+selected)??"";
    }
    void Refresh(bool timestampsOnly=false)
    {
        // Keep the four slot identities stable so WPF retains selection during updates.
        for(int i=0;i<Cards.Length;i++)
        {
            var store=Data.Stores[i];
            Cards[i].Update(store,Data.Value(store.Stock));
        }
        if(timestampsOnly){Notify();return;}
        ResetOrder();
        Names=Data.Stores.Select((s,i)=>$"{i+1}  /  {s.Name}"+(s.Active?"":" (свободно)")).ToArray();
        Prices=Items.Select((n,i)=>new Price(n,Catalog.Files[i],icons[i]){Amount=Data.Prices[i].ToString()}).ToArray();
        History=ledger.History().ToList();
        UpdateOverview();
        Notify();
    }
    void Forget(Row[] rows,string question)
    {
        string notes="";
        if(rows.Any(r=>r.Event.Kind=="Ходка")) notes+="\nХодка вычитается из итогов своей сессии.";
        if(rows.Any(r=>r.Event.Kind=="Сессия")) notes+="\nСессия удаляется вместе со своими ходками.";
        if(!Confirm(question+notes+"\nОстатки в хранилищах не изменятся. Вернуть записи и отменить операции до этого момента будет нельзя.")) return;
        int n=ledger.Forget(rows.Select(r=>(r.Id,r.Index)));
        LoadStore(); Refresh(); Report($"Удалено из истории: {n}");
    }
    void Report(string text){Status=text; Notify(nameof(Status));}
    void Change(Func<State,Entry[]> action)
    {
        ledger.Apply(action); ClearFrame(); ClearReview(); LoadStore(); Refresh(); Report("Сохранено в SQLite");
    }
    static int Number(string s)=>int.TryParse(s,out var n) && n>=0 ? n : throw new ArgumentException("Введите целое количество вместо «"+s+"»");
    double? Factor()=>string.IsNullOrWhiteSpace(Scale) ? null : int.TryParse(Scale,out var n) && n is >=50 and <=300 ? n/100d : throw new ArgumentException("Масштаб: 50–300 %");
    Rect? Region(Mat? source)
    {
        if(string.IsNullOrWhiteSpace(Area)) return null;
        var a=Area.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(Number).ToArray();
        if(a.Length!=4 || a[2]<10 || a[3]<10 || (source!=null && (a[0]>source.Width-a[2] || a[1]>source.Height-a[3]))) throw new ArgumentException("Проверьте область X Y Ширина Высота в пикселях кадра");
        return new Rect(a[0],a[1],a[2],a[3]);
    }
    public void Select(Rect rect){Selection=rect; Notify(nameof(SelectionText));}
    void ClearFrame()
    {
        frame?.Dispose(); frame=null; Preview=null; Selection=default; Hits=[]; Lines=[]; Full=false; Reason=-1; pageCount=0; Array.Clear(pages); pageSaved=false; CalibrationInfo="";
    }
    public void Open(Mat image)
    {
        ClearReview();
        frame?.Dispose(); frame=image; captured=DateTimeOffset.Now; Selection=default; pageSaved=false; Hits=[]; Lines=[]; Full=false; Reason=-1;
        CalibrationInfo=""; Preview=null; Tab=4; Notify();
    }
    static BitmapSource Render(Mat image,StackRow[] hits,Rect? area=null)
    {
        using var display=image.Clone();
        if(area is {} grid) Cv2.Rectangle(display,grid,new Scalar(238,175,72),3);
        foreach(var h in hits)
        {
            var color=h.Hit.Count==null || h.Hit.Score<.85 ? new Scalar(50,165,255) : new Scalar(110,225,0);
            Cv2.Rectangle(display,h.Hit.Box,color,2);
            Cv2.PutText(display,$"{h.Index}: {h.Hit.Quantity}",new Point(h.Hit.Box.X+3,h.Hit.Box.Y+32),HersheyFonts.HersheySimplex,.65,color,2);
        }
        int stride=(int)display.Step();
        var bitmap=BitmapSource.Create(display.Width,display.Height,96,96,System.Windows.Media.PixelFormats.Bgr24,null,display.Data,stride*display.Height,stride);
        bitmap.Freeze(); return bitmap;
    }
    Task<Mat> Snapshot()
    {
        if(IsWindow) return Camera!.Shot();
        RefreshScreens();
        var screen=Screen ?? throw new InvalidOperationException("Монитор недоступен. Выберите экран в настройках.");
        return Camera!.Shot(CaptureItem.ForMonitor(screen));
    }
    void ClearReview()
    {
        lastAuto?.Dispose(); lastAuto=null; reviewStore=null;
    }
    void KeepOriginal(Mat image,DateTimeOffset at,int? store)
    {
        ClearReview();
        lastAuto=image; autoTime=at; reviewStore=store;
        Notify(nameof(HasReview)); Notify(nameof(CanExport)); Notify(nameof(ExportLabel));
    }
    public void SaveOriginal(string path)
    {
        var original=lastAuto ?? frame ?? throw new InvalidOperationException("Сначала сделайте снимок");
        Vision.Save(original,path);
    }
    async Task ExportPng()
    {
        if(!CanExport) throw new InvalidOperationException("Сначала сделайте снимок");
        var dialog=new Microsoft.Win32.SaveFileDialog
        {
            Title="Сохранить исходный кадр без разметки",
            FileName=$"UNSAT-{OriginalTime.LocalDateTime:yyyy-MM-dd_HH-mm-ss-fff}.png",
            Filter="PNG без потерь|*.png",DefaultExt=".png",AddExtension=true,OverwritePrompt=true
        };
        if(dialog.ShowDialog()!=true) return;
        string path=dialog.FileName;
        await Task.Run(()=>SaveOriginal(path));
        Report("Исходный PNG сохранён: "+path);
    }
    // Ownership passes to the tracker, including when a frame is held for review.
    public async Task ProcessCapture(Mat image,int? stash=null)
    {
        var at=DateTimeOffset.Now;
        try
        {
            var views=await Task.Run(()=>AutoScan.Read(image,cv,Data,stash,ShortcutHelp));
            var before=Data;
            ledger.Apply(s=>AutoScan.Apply(s,views,at));
            var outcome=Classify(before,Data);
            KeepOriginal(image,at,null);
            ClearFrame();
            Refresh(outcome==ScanOutcome.Unchanged);
            string label=outcome switch
            {
                ScanOutcome.Farm=>$"Фарм +{State.Amount(Data.Running.Total.Select((n,i)=>n-before.Running.Total[i]).ToArray())} · +{Data.Running.Revenue-before.Running.Revenue:N0} ₽",
                ScanOutcome.Transfer=>"Перенос",ScanOutcome.Unchanged=>"Без изменений",_=>"Сохранено"
            };
            string summary=string.Join("   ·   ",views.Select(v=>$"{Data.Get(v.Store).Name}: {State.Amount(v.Counts)}"));
            Report($"{at.LocalDateTime:HH:mm:ss}   {label}   ·   {summary}");
            Signal(outcome);
        }
        catch(ReviewRequired e)
        {
            KeepOriginal(image,at,e.Store);
            Report(e.Message+". Повторите снимок или откройте разбор в CV Debugger.");
            Signal(ScanOutcome.Rejected);
        }
        finally
        {
            if(!ReferenceEquals(lastAuto,image)) image.Dispose();
        }
    }
    async Task ScanMonitor()
    {
        var image=await Snapshot();
        ScanPlan plan;
        try
        {
            // Validate even with a manual crop. An unrelated desktop is not a scan draft.
            plan=Calibration.Resolve(image,selected);
            Open(image);
        }
        catch(InvalidOperationException)
        {
            Report($"{Target}: нужная игровая панель не найдена. Снимок отклонён.");
            return;
        }
        finally
        {
            if(!ReferenceEquals(frame,image)) image.Dispose();
        }
        await Detect(plan);
    }
    async Task Detect(ScanPlan? confirmed=null)
    {
        var image=frame??throw new InvalidOperationException("Сначала откройте PNG или сделайте снимок");
        if(pageSaved) throw new InvalidOperationException("Эта страница уже учтена. Откройте следующий кадр.");
        Tab=4; Hits=[]; Lines=[]; CalibrationInfo=""; Full=false; Reason=-1;
        Report("Поиск на CPU…");
        try
        {
            var manual=Region(image);
            var scale=Factor();
            var plan=confirmed is {} verified && manual==null
                ? verified with {Scale=scale??verified.Scale}
                : Calibration.Resolve(image,selected,manual,scale);
            var result=await Task.Run(()=>
            {
                var rows=cv.Search(image,plan.Area,plan.Scale).Select((h,i)=>new StackRow(h,i+1){Include=pageCount==0}).ToArray();
                return (rows,bitmap:Render(image,rows,plan.Area));
            });
            Hits=result.rows; Preview=result.bitmap;
            CalibrationInfo=$"{plan.Panel}  ·  {plan.Scale:P0}  ·  {plan.Area.X} {plan.Area.Y} {plan.Area.Width} {plan.Area.Height}";
            Recount();
        }
        catch
        {
            Preview=Render(image,[]); Notify(); throw;
        }
        Report(pageCount>0?"После прокрутки отметьте только новые стаки и пересчитайте":"Проверьте стаки и итоги. Неизвестные количества отмечены знаком ?");
    }
    void Recount()
    {
        Lines=Items.Select((name,i)=>
        {
            var values=Hits.Where(h=>h.Include && h.Hit.Item==i && !pageSaved).Select(h=>h.Amount).ToArray();
            string found=values.Contains("?")?"?":checked(pages[i]+values.Sum(Number)).ToString();
            return new Line(name,Data.Stores[selected].Stock[i].ToString(),found);
        }).ToArray(); Notify();
    }
    int[] TotalsInput()=>Ready ? Lines.Select(l=>Number(l.Amount)).ToArray() : throw new InvalidOperationException("Сначала выполните поиск");
    void SaveScan()
    {
        var counts=TotalsInput();
        if(Reason<0) throw new InvalidOperationException("Укажите источник прироста. Для переноса выберите исходное хранилище.");
        string details=string.Join("\n",Items.Select((n,i)=>$"{n}: {Lines[i].Old} → {(Full?counts[i]:Math.Max(counts[i],Number(Lines[i].Old)))}"));
        string source=Reason switch{1=>"Прирост записать как фарм",2=>"Вычесть прирост из: "+Names[Other],_=>"Сверка без фарма и списания из других мест"};
        if(Confirm($"{Names[selected]}\n{source}\n{(Full?"Полная замена, включая уменьшения!":"Частичный кадр: только увеличение")}\n\n{details}"))
        {
            var before=Data;
            Change(s=>[s.Scan(selected,counts,Full,(Origin)Reason,Other,captured)]);
            Signal(Classify(before,Data));
        }
    }
    static string? PickFile()
    {
        var d=new Microsoft.Win32.OpenFileDialog{Filter="Изображения|*.png;*.jpg;*.bmp"}; return d.ShowDialog()==true?d.FileName:null;
    }
    async void RunAction(string action)
    {
        if(busy) return;
        busy=true; Notify(nameof(Idle));
        try
        {
            var now=DateTimeOffset.Now;
            switch(action)
            {
                case "start": Change(s=>{s.Start(now);return [new("Старт","Сессия")];}); break;
                case "pause": Change(s=>{s.Toggle(now);return [new(s.Running.Since==null?"Пауза":"Продолжение","Сессия")];}); break;
                case "trip": Change(s=>[s.CloseTrip(now)]); break;
                case "finish": Change(s=>s.Finish(now)); break;
                case "undo": if(History.Count>0 && Confirm("Отменить последнюю операцию: "+History[0].Event.Kind+"?")){ledger.Undo();ClearFrame();ClearReview();LoadStore();Refresh();Report("Операция отменена");} break;
                case string key when key.StartsWith("forget:"):
                    var parts=key.Split(':');
                    var row=History.First(r=>r.Id==long.Parse(parts[1]) && r.Index==int.Parse(parts[2]));
                    Forget([row],$"Удалить из истории «{row.Event.Kind}» · {row.Event.Detail}?");
                    break;
                case "clearHistory":
                    var shown=Journal.Cast<Row>().ToArray();
                    if(shown.Length>0) Forget(shown,$"Удалить из истории все показанные записи ({shown.Length}, фильтр «{Categories[Category]}»)?");
                    break;
                case "stash": Change(s=>{s.Stash(selected,StoreName,Location,false);return [new("Схрон",StoreName+" · "+Location)];}); break;
                case "remove": if(Confirm("Освободить слот вместе со всем содержимым?")) Change(s=>{var old=s.Get(selected);s.Stash(selected,"","",true);return [new("Удаление",old.Name,old.Stock)];}); break;
                case "op": SubmitOrder(); break;
                case "resetOrder": ResetOrder(); break;
                case "allGifts":
                    for(int i=0;i<StockLines.Length;i++) StockLines[i].Amount=i<5 ? StockLines[i].Available.ToString() : "0";
                    break;
                case "price": Change(s=>{s.Prices=Prices.Select(x=>(long)Number(x.Amount)).ToArray();return [new("Цены",string.Join(" · ",s.Prices))];}); break;
                case "template": if(PickFile() is {} file)
                {
                    using var png=Vision.Load(file);
                    if(png.Width<20||png.Height<20)throw new ArgumentException("Слишком маленький PNG");
                    Vision.Save(png,Path.Combine(templateFolder,Catalog.Files[Item]));
                    LoadIcon(Item);Refresh();Report("Эталон сохранён: "+Items[Item]);
                } break;
                case "screens": RefreshScreens(); Report(Screen==null ? "Выберите доступный монитор" : "Источник: "+Target); break;
                case "pick": await Camera!.Pick(); Notify(nameof(Target)); Report(Target); break;
                case "settings": Factor();Region(null);BindKeys();ledger.Setting("area"+selected,Area);ledger.Setting("scale"+selected,Scale);Report("Настройки сохранены");break;
                case "bind": BindKeys();Report("Горячие клавиши сохранены");break;
                case "scan": case "stash1": case "stash2":
                    await ProcessCapture(await Snapshot(),action switch { "stash1"=>0, "stash2"=>1, _=>(int?)null });
                    break;
                case "export": await ExportPng(); break;
                case "review":
                    if(lastAuto==null || reviewStore is not int store) break;
                    Selected=store;
                    ClearFrame();
                    var pending=lastAuto;lastAuto=null;Open(pending);captured=autoTime;
                    await Detect();
                    break;
                case "manual": case "file":
                    if(Ready && !pageSaved && !Confirm("Заменить неподтверждённый кадр? Для прокрутки сначала учтите страницу.")) break;
                    if(action=="file") { if(PickFile() is not {} path) break; Open(Vision.Load(path)); }
                    else if(IsMonitor) { await ScanMonitor(); break; }
                    else Open(await Camera!.Shot());
                    await Detect();break;
                case "detect": await Detect();break;
                case "region": if(Selection.Width>0){Area=SelectionText;Notify(nameof(Area));await Detect();} break;
                case "teach": if(frame==null || Selection.Width==0) throw new ArgumentException("Выделите надпись на кадре"); using(var crop=new Mat(frame,Selection))cv.Teach(crop,GlyphText.Trim());await Detect();break;
                case "count": if(Ready) Recount();break;
                case "auto": Area="";Scale="";Notify();Report("Автокалибровка выбрана. Сохраните настройки.");break;
                case "page": if(!pageSaved){pages=TotalsInput();pageCount++;pageSaved=true;Notify();Report("Откройте следующий кадр и отметьте только новые стаки");}break;
                case "clear": ClearFrame();ClearReview();Notify();Report("Черновик и исходный кадр сброшены");break;
                case "save": SaveScan();break;
                case "compact": WindowAction?.Invoke(action);break;
            }
        }
        catch(Exception e)
        {
            Report(e.Message);
            if(action is "scan" or "stash1" or "stash2" or "save") Signal(ScanOutcome.Rejected);
        }
        finally{busy=false;Notify(nameof(Idle));}
    }
    public void Dispose(){timer.Stop();hotkeys?.Dispose();Camera?.Dispose();frame?.Dispose();lastAuto?.Dispose();ledger.Dispose();}
}
