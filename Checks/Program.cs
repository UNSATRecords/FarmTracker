using System.IO;
using Windows.Graphics.Capture;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OpenCvSharp;
using Unsat;
using Rect=OpenCvSharp.Rect;
using Tracker=Unsat.Tracker;
using Key=System.Windows.Input.Key;
using Mods=System.Windows.Input.ModifierKeys;

static class Program
{
    static void Check(bool ok,string message){if(!ok) throw new Exception(message);}
    [STAThread] static void Main(string[] args)
    {
        var dir=Directory.CreateTempSubdirectory("unsat-").FullName;
        try
        {
            Cv2.SetNumThreads(2);
            if(args is ["--synthetic",var backgrounds,..])
            {
                Synthetic.Run(dir,backgrounds,args.Length>2 ? args[2] : Path.Combine("artifacts","synthetic"));
                return;
            }
            Database(Path.Combine(dir,"check.db"));
            AutoAccounting(Path.Combine(dir,"automatic.db"));
            HistoryEdits(Path.Combine(dir,"history.db"));
            if(args is ["--frames",var folder,..]) RealFrames(dir,folder);
            int stacks=Array.IndexOf(args,"--stacks");
            if(stacks>=0) Stacks(dir,args[stacks+1]);
            using var scene=Recognition(dir);
            Surface(dir,scene,args.Contains("--monitor"),args is ["--frames",var frames,..]?frames:null,stacks<0 ? null : args[stacks+1]);
        }
        finally {Directory.Delete(dir,true);}
    }
    static void Database(string file)
    {
        var t=DateTimeOffset.Now;
        using(var db=new Ledger(file))
        {
            db.Apply(s=>{s.Start(t);s.Prices[0]=100;s.Stash(0,"A","B",false);return [s.Operate(3,0,10,ActionKind.Farm,0)];});
            db.Apply(s=>[s.Scan(0,[6,2,0,0,0,0],false,Origin.Reconcile,3,t)]);
            db.Undo();
            db.Apply(s=>[s.Scan(0,[6,0,0,0,0,0],false,Origin.Transfer,3,t)]);
            db.Apply(s=>[s.Scan(0,[2,0,0,0,0,0],false,Origin.Farm,3,t)]);
            Check(db.Data.Balance==1000 && db.Data.Stores[3].Stock[0]==4 && db.Data.Running.Total[0]==10,"partial/transfer");
            try{db.Apply(s=>[s.Scan(1,[1,5,0,0,0,0],true,Origin.Transfer,3,t)]);throw new Exception("overspend");}catch(InvalidOperationException){}
            db.Apply(s=>{s.Prices[0]=200;s.Toggle(t.AddMinutes(10));s.Toggle(t.AddMinutes(20));return [s.CloseTrip(t.AddMinutes(24))];});
            Check(db.Data.Balance==2000 && db.Data.Running.Revenue==1000 && db.History().First().Event.Duration==TimeSpan.FromMinutes(14),"pause/pricing/rollback");
            db.Apply(s=>[s.Operate(0,0,2,ActionKind.Sale,0),s.Operate(0,0,1,ActionKind.Loss,0),s.Operate(0,0,1,ActionKind.Transfer,2)]);
            db.Apply(s=>[s.Scan(1,[2,0,0,0,0,3],true,Origin.Farm,3,t)]);
            db.Apply(s=>s.Finish(t.AddMinutes(40)));
            Check(db.Data.Balance==1800 && db.History().Skip(1).First().Event is {Money:1400,Counts:[12,0,0,0,0,3]},"sale,loss,farm");
        }
        using var store=new Ledger(file);
        Check(store.Data.Stores[0] is {Name:"A",Location:"B",Scanned:not null} && store.Data.Session==null,"restart");
        store.Apply(s=>{s.Stash(0,"","",true);return [new("remove","")];});
        store.Apply(s=>{s.Stash(0,"New","C",false);return [new("new","")];});
        Check(store.Data.Stores.Length==4 && store.Data.Stores[0].Stock.Sum()==0,"replace");
        store.Apply(s=>[s.Scan(1,new int[6],true,Origin.Reconcile,3,t)]);
        Check(store.Data.Stores[1].Stock.Sum()==0 && store.Data.Stores[3].Stock[0]==4,"full replacement");
        try{store.Apply(s=>{s.Stash(2,"3","",false);return [];});throw new Exception("third stash");}catch(InvalidOperationException){}
        Check(State.Amount([17,6,0,0,0,124])=="23 подарков · 124 икры" && State.Amount([1,0,0,0,2,0])=="3 подарков","caviar is not counted as gifts");
        Console.WriteLine("SQLite, undo, inventory, sessions OK");
    }
    static void HistoryEdits(string file)
    {
        var t=new DateTimeOffset(2026,12,13,10,0,0,TimeSpan.Zero);
        using var db=new Ledger(file);
        db.Apply(s=>{s.Prices=[100,0,0,0,0,0];s.Start(t);return [new("Старт","Сессия")];});
        db.Apply(s=>[s.Batch(0,[2,0,0,0,0,5],ActionKind.Farm,0)]);
        db.Apply(s=>[s.CloseTrip(t.AddMinutes(10))]);
        db.Apply(s=>[s.Batch(0,[3,0,0,0,0,0],ActionKind.Farm,0)]);
        db.Apply(s=>s.Finish(t.AddMinutes(25)));
        var stock=db.Data.Stores[0].Stock.ToArray();
        var first=db.History().Single(r=>r.Event.Kind=="Ходка" && r.Event.Detail.EndsWith("№1"));
        Check(db.Forget([(first.Id,first.Index)])==1 && !db.History().Any(r=>r.Id==first.Id && r.Index==first.Index && r.Event.Kind=="Ходка"),"trip removed");
        var session=db.History().Single(r=>r.Event.Kind=="Сессия").Event;
        Check(session is {Money:300,Counts:[3,0,0,0,0,0]} && session.Duration==TimeSpan.FromMinutes(15) && session.Detail.EndsWith("ходок: 1"),"trip leaves finished session: "+session);
        Check(db.Data.Stores[0].Stock.SequenceEqual(stock),"history edit keeps stock");
        try{db.Undo();throw new Exception("undo crossed a history edit");}catch(InvalidOperationException e){Check(e.Message.Contains("история"),e.Message);}

        // A trip of the running session: its time and loot leave the live totals.
        var start=t.AddHours(1);
        db.Apply(s=>{s.Start(start);return [new("Старт","Сессия")];});
        db.Apply(s=>[s.Batch(1,[0,4,0,0,0,0],ActionKind.Farm,0)]);
        db.Apply(s=>[s.CloseTrip(start.AddMinutes(20))]);
        db.Apply(s=>[s.Batch(1,[0,1,0,0,0,0],ActionKind.Farm,0)]);
        db.Undo();
        Check(db.Data.Stores[1].Stock[1]==4,"undo after a history edit");
        var live=db.History().First(r=>r.Event.Kind=="Ходка");
        db.Forget([(live.Id,live.Index)]);
        var run=db.Data.Running;
        Check(run.Total[1]==0 && run.Trip==1 && run.TripStart==TimeSpan.Zero && run.Elapsed(start.AddMinutes(30))==TimeSpan.FromMinutes(10) && db.Data.Stores[1].Stock[1]==4,"trip leaves running session");

        // A session takes its trips; any other operation only leaves the history.
        db.Apply(s=>s.Finish(start.AddMinutes(30)));
        var whole=db.History().First(r=>r.Event.Kind=="Сессия");
        Check(db.Forget([(whole.Id,whole.Index)])==2 && db.History().Count(r=>r.Event.Kind is "Сессия" or "Ходка")==2,"session takes its trips");
        var stocks=db.Data.Stores.Select(s=>s.Stock.ToArray()).ToArray();
        int farms=db.History().Count(r=>r.Event.Kind=="Фарм");
        var farm=db.History().First(r=>r.Event.Kind=="Фарм");
        db.Forget([(farm.Id,farm.Index)]);
        Check(db.History().Count(r=>r.Event.Kind=="Фарм")==farms-1 && db.Data.Stores.Select(s=>s.Stock).Zip(stocks).All(p=>p.First.SequenceEqual(p.Second)),"operation leaves history only");
        using(var reopened=new Ledger(file))
            Check(reopened.History().Select(r=>r.Event).SequenceEqual(db.History().Select(r=>r.Event),EqualityComparer<Entry>.Create((a,b)=>a!.Kind==b!.Kind && a.Detail==b.Detail)) && reopened.Data.Session==null,"history edits persist");
        Console.WriteLine("History edits: trips, sessions, operations, undo barrier OK");
    }
    static void AutoAccounting(string file)
    {
        using var ledger=new Ledger(file);
        var at=DateTimeOffset.Now;
        void Record(params Observation[] views)=>ledger.Apply(s=>AutoScan.Apply(s,views,at=at.AddSeconds(1)));
        static Observation View(int store,int n)=>new(store,[n,0,0,0,0,0]);
        ledger.Apply(s=>{s.Start(at);s.Prices[0]=50;return [new("Старт","")];});
        Record(View(3,5));
        Record(View(3,5));
        Check(ledger.Data.Running.Total[0]==0 && ledger.Data.Balance==250,"baseline and repeated frame");
        using(var persisted=new Ledger(file))
            Check(persisted.Data.Stores[3].Scanned==at && persisted.History().Count()==2,"repeat timestamps without history");
        Record(View(3,8));
        Record(View(2,6),View(3,2));
        Check(ledger.Data.Running.Total[0]==3 && ledger.Data.Balance==400,"transfer to new warehouse");
        Record(View(2,3),View(3,7));
        Check(ledger.Data.Running.Total[0]==5 && ledger.Data.Running.Revenue==250 && ledger.Data.Balance==500,"return plus new farm");
        int beforeRepeat=ledger.History().Count();
        Record(View(2,3),View(3,7));
        Check(ledger.History().Count()==beforeRepeat,"duplicate observations in history");
        ledger.Undo();
        Check(ledger.Data.Stores[2].Stock[0]==6 && ledger.Data.Stores[3].Stock[0]==2 && ledger.Data.Running.Total[0]==3,"undo both panels");
        try { Record(View(2,2),View(3,3));throw new Exception("incomplete frame accepted"); } catch(ReviewRequired) {}
        Check(ledger.Data.Balance==400 && ledger.Data.Running.Total[0]==3,"partial frame atomicity");
        ledger.Apply(s=>{s.Toggle(at);return [new("Пауза","")];});
        Record(View(3,4));
        Check(ledger.Data.Balance==500 && ledger.Data.Running.Total[0]==3,"paused reconciliation");
        Console.WriteLine("Automatic baseline, repeats, gains, transfers, partial, undo and pause OK");
        Caviar(file+"-caviar");
    }
    // Caviar counts only in stashes: carried out it leaves the books, elsewhere it is ignored.
    static void Caviar(string file)
    {
        using var ledger=new Ledger(file);
        var at=DateTimeOffset.Now;
        void Record(params Observation[] views)=>ledger.Apply(s=>AutoScan.Apply(s,views,at=at.AddSeconds(1)));
        ledger.Apply(s=>{s.Start(at);s.Stores[3].Stock[5]=12;s.Stores[3].Scanned=at;return [new("Старт","")];});
        Record(new(0,[2,0,0,0,0,30]),new(3,[0,0,0,0,0,7]));
        Check(ledger.Data.Stores[0].Stock is [2,0,0,0,0,30] && ledger.Data.Stores[3].Stock[5]==0 && ledger.Data.Running.Total.All(n=>n==0),"stash baseline, stale inventory caviar dropped");
        Record(new(0,[2,0,0,0,0,45]),new(3,[0,0,0,0,0,7]));
        Check(ledger.Data.Running.Total[5]==15 && ledger.Data.Stores[3].Stock[5]==0,"caviar farm in the stash, inventory caviar ignored");
        Record(new(0,[0,0,0,0,0,0]),new(3,[2,0,0,0,0,45]));
        Check(ledger.Data.Stores[0].Stock.All(n=>n==0) && ledger.Data.Stores[3].Stock is [2,0,0,0,0,0] && ledger.Data.Running.Total[5]==15,"carried out: gifts moved, caviar written off");
        Check(ledger.History().Take(3).Any(r=>r.Event is {Kind:"Списание",Counts:[0,0,0,0,0,45]} && r.Event.Detail.EndsWith("икра вынесена")),"caviar leaves with a record");
        Record(new(2,[2,0,0,0,0,9]),new(3,[0,0,0,0,0,0]));
        Check(ledger.Data.Stores[2].Stock is [2,0,0,0,0,0] && ledger.Data.Stores[3].Stock.All(n=>n==0),"warehouse ignores caviar");
        Console.WriteLine("Caviar: stash only, carried out, ignored elsewhere OK");
    }
    static void RealFrames(string dir,string folder)
    {
        var cv=new Vision(dir);
        foreach(var (name,loaded,empty,blocked) in new (string,int,int[],int[])[]
        {
            ("Инвентарь персонажа",3,[],[0,1,2]),
            ("Персональный склад + инвентарь",2,[3],[0,1]),
            ("Экран схрона",3,[0,1],[2])
        })
        {
            using var frame=Vision.Load(Path.Combine(folder,name+".png"));
            var state=new State();
            if(name=="Экран схрона")
            {
                try { AutoScan.Read(frame,cv,state,null,"Схрон 1: Alt+Q");throw new Exception("ambiguous stash"); }
                catch(InvalidOperationException e) when(e.Message.Contains("Alt+Q")) {}
                Check(AutoScan.Read(frame,cv,state,0,"F8")[0].Store==0,"explicit first stash");
                Check(AutoScan.Read(frame,cv,state,1,"F8")[0].Store==1,"explicit second stash");
                state.Stash(0,"","",true);
            }
            var detected=AutoScan.Read(frame,cv,state,null,"F8");
            Check(detected.Single(v=>v.Store==loaded).Counts.SequenceEqual(new[]{1,1,1,1,1,0}),"automatic counts "+name);
            Check(detected.Select(v=>v.Store).SequenceEqual(name switch
            {
                "Экран схрона"=>new[]{1,3},
                "Инвентарь персонажа"=>new[]{3},
                _=>new[]{2,3}
            }),"visible panels "+name);
            var plan=Calibration.Resolve(frame,loaded);
            var hits=cv.Search(frame,plan.Area,plan.Scale);
            Console.WriteLine($"{name}: {plan.Panel} {plan.Scale:P0} "+string.Join(", ",hits.Select(h=>$"{h.Name} {h.Quantity}x {h.Score:P0}/{h.DigitScore:P0}")));
            Check(hits.Select(h=>h.Item).Order().SequenceEqual(new[]{0,1,2,3,4}) && hits.All(h=>h.Count==1),name);
            foreach(int id in empty)
            {
                var other=Calibration.Resolve(frame,id);
                Check(!cv.Search(frame,other.Area,other.Scale).Any(),name+" leaked across panels");
            }
            foreach(int id in blocked)
            {
                try { Calibration.Resolve(frame,id); throw new Exception(name+" accepted wrong storage "+id); }
                catch(InvalidOperationException) {}
            }
            var all=cv.Search(frame,new Rect(0,0,frame.Width,frame.Height),plan.Scale);
            Check(all.Count==5 && all.All(h=>plan.Area.Contains(h.Box.TopLeft)),name+" background match");
            if(loaded!=2)continue;
            using var padded=new Mat();
            Cv2.CopyMakeBorder(frame,padded,0,1,0,1,BorderTypes.Replicate);
            var full=Calibration.Resolve(padded,loaded);
            Check(cv.Search(padded,full.Area,full.Scale).Count(h=>h.Count==1)==5,"2560x1440");
            // Prepend another real digit immediately before 1x, without modifying any file.
            var box=hits.Single(h=>h.Item==0).Box;
            using var src=new Mat(padded,new Rect(box.Right-24,box.Y+11,5,12));
            using var dst=new Mat(padded,new Rect(box.Right-33,box.Y+11,5,12));
            src.CopyTo(dst);
            var changed=cv.Search(padded,full.Area,full.Scale).Single(h=>h.Item==0);
            Check(changed.Count is null or 11,"11x read as "+changed.Quantity);
        }
        // The masking banner replaces the caption the stash used to be found by.
        string masking=Path.Combine(folder,"Схрон маскировка.png");
        if(File.Exists(masking))
        {
            using var frame=Vision.Load(masking);
            var state=new State();
            var views=AutoScan.Read(frame,cv,state,0,"F8");
            Console.WriteLine("Маскировка схрона: "+string.Join(" | ",views.Select(v=>$"{v.Store}: {string.Join(",",v.Counts)}")));
            Check(views.Single(v=>v.Store==0).Counts.SequenceEqual(new[]{10,2,0,0,0,35}),"stash while masking, caviar 35x");
            Check(views.Single(v=>v.Store==3).Counts.All(n=>n==0),"no gifts or caviar in that inventory");
            using var stale=Vision.Load(Path.Combine(folder,"Экран схрона.png"));
            var all=cv.Search(stale,new Rect(0,0,stale.Width,stale.Height),1.34);
            Check(all.All(h=>h.Item!=5),"caviar template matched another item");
        }
        string second=Path.Combine(folder,"Схрон 2 маскировка.png");
        if(File.Exists(second))
        {
            using var frame=Vision.Load(second);
            foreach(var h in cv.Search(frame,Calibration.Resolve(frame,1).Area,1.34))
                Console.WriteLine($"  {h.Name} {h.Quantity}x предмет {h.Score:P1} цифры {h.DigitScore:P1}");
            var views=AutoScan.Read(frame,cv,new State(),1,"F8");
            Console.WriteLine("Схрон №2: "+string.Join(" | ",views.Select(v=>$"{v.Store}: {string.Join(",",v.Counts)}")));
            Check(views.Single(v=>v.Store==1).Counts.SequenceEqual(new[]{19,22,0,1,0,107}),"second stash: 22 big, 19 huge, 1 small, 107 caviar");
            Check(views.Single(v=>v.Store==3).Counts.All(n=>n==0),"inventory without gifts");
        }
        // The caviar badge sits behind three-digit counters; the 8 below also has its own subpixel phase.
        foreach(var (name,expected) in new[]{("Схрон 1 икра 124.png",new[]{17,6,0,0,0,124}),("Схрон 1 икра 148.png",new[]{19,9,1,0,0,148})})
        {
            string caviar=Path.Combine(folder,name);
            if(!File.Exists(caviar)) continue;
            using var frame=Vision.Load(caviar);
            foreach(var h in cv.Search(frame,Calibration.Resolve(frame,0).Area,1.34))
                Console.WriteLine($"  {h.Name} {h.Quantity}x предмет {h.Score:P1} цифры {h.DigitScore:P1}");
            var views=AutoScan.Read(frame,cv,new State(),0,"F8");
            Console.WriteLine($"{name}: "+string.Join(" | ",views.Select(v=>$"{v.Store}: {string.Join(",",v.Counts)}")));
            Check(views.Single(v=>v.Store==0).Counts.SequenceEqual(expected),name);
        }
        // "31x" sits on the badge ring, where a 3 ties with an 8; the inventory cell is in another column.
        string ring=Path.Combine(folder,"Схрон 1 икра 279.png");
        if(File.Exists(ring))
        {
            using var frame=Vision.Load(ring);
            var (stashPlan,_,inventoryPlan)=Calibration.Visible(frame);
            foreach(var plan in new[]{stashPlan!.Value,inventoryPlan!.Value})
            foreach(var h in cv.Search(frame,plan.Area,plan.Scale).Where(h=>h.Item==5))
                Console.WriteLine($"  {plan.Panel}: {h.Name} {h.Quantity}x предмет {h.Score:P1} цифры {h.DigitScore:P1}");
            var views=AutoScan.Read(frame,cv,new State(),0,"F8");
            Console.WriteLine("Икра 279 + 31: "+string.Join(" | ",views.Select(v=>$"{v.Store}: {string.Join(",",v.Counts)}")));
            Check(views.Single(v=>v.Store==0).Counts.SequenceEqual(new[]{36,24,2,1,0,279}),"stash with 279 caviar");
            Check(views.Single(v=>v.Store==3).Counts.All(n=>n==0),"inventory ignores its 31 caviar");
        }
        // "38x": the 3's curled ends cover all but two pixels of the 8's own strokes on the ring.
        string small=Path.Combine(folder,"Схрон икра 38.png");
        if(File.Exists(small))
        {
            using var frame=Vision.Load(small);
            var views=AutoScan.Read(frame,cv,new State(),0,"F8");
            Console.WriteLine("Икра 38: "+string.Join(" | ",views.Select(v=>$"{v.Store}: {string.Join(",",v.Counts)}")));
            Check(views.Single(v=>v.Store==0).Counts.SequenceEqual(new[]{2,4,0,0,0,38}),"stash with 38 caviar");
            Check(views.Single(v=>v.Store==3).Counts.All(n=>n==0),"inventory without gifts");
        }
        // A 2551x1437 screenshot: "6x" ties with 8, and the 8 found a pixel apart keeps one dark pixel of its own.
        string big=Path.Combine(folder,"Схрон 2 большой 6.png");
        if(File.Exists(big))
        {
            using var frame=Vision.Load(big);
            var views=AutoScan.Read(frame,cv,new State(),1,"F8");
            Console.WriteLine("Схрон 2 большой 6: "+string.Join(" | ",views.Select(v=>$"{v.Store}: {string.Join(",",v.Counts)}")));
            Check(views.Single(v=>v.Store==1).Counts.SequenceEqual(new[]{1,6,0,0,0,56}),"second stash: 1 huge, 6 big, 56 caviar");
            Check(views.Single(v=>v.Store==3).Counts.All(n=>n==0),"inventory without gifts");
        }
        // Everything taken from the stash: the caviar icon in this inventory column matched the stash-only template under the threshold.
        string carry=Path.Combine(folder,"Вынос икра 369.png");
        if(File.Exists(carry))
        {
            using var frame=Vision.Load(carry);
            var views=AutoScan.Read(frame,cv,new State(),1,"F8");
            Console.WriteLine("Вынос: "+string.Join(" | ",views.Select(v=>$"{v.Store}: {string.Join(",",v.Counts)}")));
            Check(views.Single(v=>v.Store==1).Counts.All(n=>n==0),"emptied stash");
            Check(views.Single(v=>v.Store==3).Counts.SequenceEqual(new[]{53,56,4,5,1,0}),"carried gifts in inventory, caviar ignored");
        }
        Console.WriteLine("Real frames, empty and wrong panels, full frame, 2560x1440, leading digit OK");
    }
    static void Stacks(string dir,string path)
    {
        using var frame=Vision.Load(path);
        var cv=new Vision(dir);
        int[] warehouse=[16,19,10,27,1,0], inventory=[0,0,0,0,12,0];
        foreach(int id in new[]{2,3})
        {
            var plan=Calibration.Resolve(frame,id);
            var hits=cv.Search(frame,plan.Area,plan.Scale);
            Console.WriteLine($"{plan.Panel}: "+string.Join(", ",hits.Select(h=>$"{h.Name} {h.Quantity}x ({h.DigitScore:P1})")));
        }
        using var db=new Ledger(Path.Combine(dir,"stacks.sqlite"));
        var at=DateTimeOffset.Now;
        db.Apply(s=>{s.Start(at);return [s.Scan(2,new int[6],false,Origin.Reconcile,0,at),s.Scan(3,new int[6],false,Origin.Reconcile,0,at)];});
        var views=AutoScan.Read(frame,cv,db.Data,null,"F8");
        db.Apply(s=>AutoScan.Apply(s,views,at.AddSeconds(1)));
        db.Apply(s=>AutoScan.Apply(s,views,at.AddSeconds(2)));
        Check(db.Data.Stores[2].Stock.SequenceEqual(warehouse) && db.Data.Stores[3].Stock.SequenceEqual(inventory),"separate multi-digit stocks");
        Check(db.Data.Running.Total.SequenceEqual(new[]{16,19,10,27,13,0}),"repeat counted twice");
        // Obscure the leading digit without touching the suffix or the item icon.
        using var damaged=frame.Clone();
        Cv2.Rectangle(damaged,new Rect(824,532,10,12),Scalar.White,-1);
        try { AutoScan.Read(damaged,cv,db.Data,null,"F8"); throw new Exception("accepted only the tail of a damaged number"); }
        catch(ReviewRequired e) when(e.Store==2) {}
        Console.WriteLine("Stack totals, duplicate scan, damaged leading digit OK");
    }
    static Mat Recognition(string dir)
    {
        var cv=new Vision(dir);
        var scene=new Mat(1440,2560,MatType.CV_8UC3,Scalar.All(24));
        for(int i=0;i<6;i++)
        {
            using var raw=Vision.Load(cv.Template(i%5));
            using var dst=new Mat(scene,new Rect(41+i*223,83+i*67,raw.Width,raw.Height));raw.CopyTo(dst);
        }
        var hits=cv.Search(scene,new Rect(0,0,2560,1440),1);
        Console.WriteLine(string.Join("; ",hits.Select(h=>$"{h.Name} {h.Quantity} {h.Score:P0}")));
        Check(hits.Select(h=>h.Item).SequenceEqual(new[]{0,1,2,3,4,0}) && hits.All(h=>h.Count==1),"multiple stacks/1x");
        using var part=new Mat(scene,new Rect(0,0,500,300));
        using var big=part.Resize(default,1.5,1.5);
        Check(cv.Search(big,new Rect(0,0,750,450),1.5).Count==2,"scale");
        using var hidden=part.Clone(); Cv2.Rectangle(hidden,new Rect(0,0,236,300),Scalar.Black,-1);
        Check(cv.Search(hidden,new Rect(0,0,500,300),1).Single().Item==1,"occlusion");
        using var custom=new Mat(80,100,MatType.CV_8UC3,Scalar.Black);
        Cv2.Circle(custom,new OpenCvSharp.Point(50,45),18,new Scalar(60,70,220),-1);
        Cv2.PutText(custom,"23x",new OpenCvSharp.Point(65,14),HersheyFonts.HersheySimplex,.44,Scalar.White,1);
        using var label=new Mat(custom,new Rect(48,1,52,18));cv.Teach(label,"23x");Vision.Save(custom,Path.Combine(dir,"ikra.png"));
        Check(cv.Search(custom,new Rect(0,0,100,80),1).Single() is {Item:5,Count:23},"custom reference and digits");
        Console.WriteLine("CPU matching, scale, cover, synthetic custom template and digits OK");
        return scene;
    }
    static IEnumerable<T> Children<T>(DependencyObject node) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
        {
            var child=VisualTreeHelper.GetChild(node,i); if(child is T t)yield return t;
            foreach(var next in Children<T>(child)) yield return next;
        }
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint SendMessage(nint hwnd,int message,nint wParam,nint lParam);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool RegisterHotKey(nint hwnd,int id,uint modifiers,int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool UnregisterHotKey(nint hwnd,int id);
    static void CheckKeys(MainWindow window,Tracker vm,string directory)
    {
        var handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var rows=vm.Bindings;
        var box=Children<TextBox>(window).First(t=>t.DataContext==rows[0]);
        var keyEvent=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.NumPad5)
            {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
        box.RaiseEvent(keyEvent);
        Check(rows[0].Value?.Key==Key.NumPad5,"record numpad");
        rows[1].Set(new(Key.J,Mods.Control|Mods.Shift));
        rows[2].Set(new(Key.K,Mods.Alt|Mods.Shift));
        rows[3].Set(new(Key.F17));
        rows[4].Set(new(Key.F18,Mods.Control));
        rows[5].Set(new(Key.F19,Mods.Alt));
        vm.Act.Execute("bind");
        Check(vm.Status.Contains("сохранены"),"register: "+vm.Status);
        rows[1].Set(new(Key.K,Mods.Alt|Mods.Shift));
        rows[2].Set(new(Key.J,Mods.Control|Mods.Shift));
        vm.Act.Execute("bind");
        Check(vm.Status.Contains("сохранены") && vm.ShortcutHelp.Contains("Ctrl+Shift+J"),"swap");
        rows[1].Set(rows[2].Value);vm.Act.Execute("bind");
        Check(vm.Status.Contains("дважды"),"duplicate");
        rows[1].Set(new(Key.K,Mods.Alt|Mods.Shift));
        const int occupied=12000;
        Check(RegisterHotKey(handle,occupied,0,0x83),"reserve F20");
        try
        {
            rows[3].Set(new(Key.F20));vm.Act.Execute("bind");
            Check(vm.Status.Contains("занято"),"collision");
        }
        finally { UnregisterHotKey(handle,occupied); }
        rows[3].Set(new(Key.F17));
        using(var restored=new Tracker(directory))
            Check(restored.Bindings[3].Value==new Shortcut(Key.F17) && restored.Bindings[1].Value==rows[1].Value,"restore after collision");
        // Dispatch only to this test window. No system input is generated.
        void Press(int vk,int mod)=>SendMessage(handle,0x312,(mod<<8)|vk,(vk<<16)|mod);
        Press(0x80,0);
        Check(vm.SessionLabel.Contains("Ходка 1"),"start shortcut");
        Press(0x81,2);Check(vm.SessionLabel.Contains("Пауза"),"pause shortcut");
        Press(0x81,2);Check(vm.SessionLabel.Contains("Идёт"),"resume shortcut");
        Press(0x82,1);Check(vm.SessionLabel.Contains("Ходка 2"),"trip shortcut");
        vm.Act.Execute("finish");
        rows[5].Set(null);vm.Act.Execute("bind");
        Check(RegisterHotKey(handle,occupied,1,0x82),"remove shortcut");
        UnregisterHotKey(handle,occupied);
        rows[5].Set(new(Key.F19,Mods.Alt));vm.Act.Execute("bind");
        Console.WriteLine("Hotkeys: keyboard, modifiers, swap, duplicate, conflict, restore, session controls OK");
    }
    static void Surface(string dir,Mat scene,bool monitor,string? frames,string? stackFile)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        // This smoke test pumps the dispatcher without Application.Run().
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        string id;
        using(var setup=new Tracker(dir))
        {
            Check(setup.IsMonitor && setup.Screen?.Primary==true,"default display");
            setup.Screen=setup.Screens.Last();
            id=setup.Screen!.Id;
            setup.SourceMode=1;
            setup.SoundEnabled=false;
        }
        using(var restored=new Tracker(dir))
        {
            Check(restored.IsWindow && restored.Screen?.Id==id,"restore window mode and saved monitor");
            restored.SourceMode=0;
            Check(!restored.SoundEnabled,"mute not restored");
            restored.SoundEnabled=true;
        }
        string database=Path.Combine(dir,"records.sqlite");
        using(var settings=new Ledger(database)) settings.Setting("display","disconnected");
        using(var disconnected=new Tracker(dir))
        {
            disconnected.Act.Execute("scan");
            Check(disconnected.IsMonitor && disconnected.Screen==null && disconnected.Status.Contains("недоступен") && !disconnected.Ready,"disconnected display fallback");
        }
        using(var settings=new Ledger(database)) settings.Setting("display",id);
        var vm=new Tracker(dir){Confirm=_=>true};var window=new MainWindow(vm);
        window.Show();
        void Pump()=>window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        void CheckPng(Tracker tracker,Mat expected)
        {
            string path=Path.Combine(dir,"original.png");
            tracker.SaveOriginal(path);
            using var exported=Vision.Load(path);
            Check(exported.Size()==expected.Size() && Cv2.Norm(exported,expected,NormTypes.L1)==0,"export changed frame pixels");
        }
        if(frames!=null)
        {
            using var auto=new Tracker(Path.Combine(dir,"autoscan")){Confirm=_=>throw new Exception("unexpected prompt")};
            List<ScanOutcome> signals=[];
            auto.ScanSignal+=signals.Add;
            void Feed(Mat frame)
            {
                var job=auto.ProcessCapture(frame);
                while(!job.IsCompleted) Pump();
                job.GetAwaiter().GetResult();
            }
            string inventory=Path.Combine(frames,"Инвентарь персонажа.png");
            string warehouse=Path.Combine(frames,"Персональный склад + инвентарь.png");
            auto.Act.Execute("start");
            auto.Open(scene.Clone());auto.Area="0 0 2560 1440";auto.Scale="100";
            auto.Act.Execute("detect");while(!auto.Idle) Pump();
            Check(auto.Ready,"previous unconfirmed draft");
            Feed(Vision.Load(inventory));
            using(var original=Vision.Load(inventory)) CheckPng(auto,original);
            auto.SoundEnabled=false;
            Feed(Vision.Load(inventory));
            auto.SoundEnabled=true;
            Check(signals.SequenceEqual(new[]{ScanOutcome.Saved}),"saved or muted signal");
            Check(!auto.Ready && !auto.HasReview && auto.Cards[3].Inventory.Contains("Огромный 1"),"automatic inventory after draft");
            using var hidden=Vision.Load(inventory);
            Cv2.Rectangle(hidden,new Rect(1850,690,210,220),Scalar.Black,-1);
            Feed(hidden.Clone());
            Check(auto.HasReview && auto.Cards[3].Inventory.Contains("Огромный 1"),"hidden item review");
            using var unreadable=Vision.Load(warehouse);
            Cv2.Rectangle(unreadable,new Rect(831,658,27,19),new Scalar(28,28,28),-1);
            Feed(unreadable.Clone());
            Check(auto.HasReview && auto.Status.Contains("Огромный") && signals.SequenceEqual(new[]{ScanOutcome.Saved,ScanOutcome.Rejected,ScanOutcome.Rejected}),"unreadable quantity notification");
            CheckPng(auto,unreadable);
            Feed(Vision.Load(warehouse));
            Check(!auto.HasReview && auto.Cards[3].Inventory=="" && auto.Cards[2].Inventory.Contains("Огромный 1") && auto.Breakdown=="","follow-up without confirmation");
            Feed(Vision.Load(warehouse));
            Check(!auto.HasReview && auto.Breakdown=="" && auto.Cards[3].Inventory=="","repeat after transfer");
            Check(signals[^2]==ScanOutcome.Transfer && signals[^1]==ScanOutcome.Unchanged,"transfer and repeat sounds");
            using var gain=Vision.Load(warehouse);
            using var inv=Vision.Load(inventory);
            using var src=new Mat(inv,new Rect(1360,290,810,860));
            using var dst=new Mat(gain,new Rect(1360,290,810,860));
            src.CopyTo(dst);Feed(gain.Clone());
            Check(signals[^1]==ScanOutcome.Farm && auto.History[0].Event.Counts?.Sum()==5,"zero-priced gain sound");
            Console.WriteLine("Saved/rejected/muted signals, original PNG, unreadable stack and retry OK");
            Console.WriteLine("WPF automatic capture: previous draft, repeat, ambiguity, transfer and next capture OK");
        }
        Pump();var tabs=Children<TabControl>(window).First();
        tabs.SelectedIndex=4;Pump();
        var stores=Children<ComboBox>(window).First(c=>c.Items.Count==4);
        stores.IsDropDownOpen=true;Pump();stores.SelectedIndex=1;stores.IsDropDownOpen=false;Pump();
        Check(vm.Selected==1,"store selection");
        stores.SelectedIndex=0;Pump();
        for(int i=0;i<6;i++){tabs.SelectedIndex=i;Pump();Check(vm.Tab==i && tabs.SelectedContent!=null,"tab "+i);}
        window.UpdateLayout();
        var source=Children<ComboBox>(window).Single(c=>c.Items.Count==2 && c.Items[0] is ComboBoxItem {Content:"Монитор"});
        var displays=Children<ComboBox>(window).Single(c=>c.ItemsSource==vm.Screens);
        var pick=Children<Button>(window).Single(b=>b.CommandParameter as string=="pick");
        Check(displays.IsVisible && vm.IsMonitor && vm.Screen?.Id==id && Equals(displays.SelectedItem,vm.Screen),"monitor selector");
        source.SelectedIndex=1;Pump();
        Check(pick.IsVisible && !displays.IsVisible && vm.IsWindow,"window selector");
        vm.Act.Execute("scan");Pump();
        Check(!vm.Ready && vm.Status.Contains("Выберите окно"),"window must be selected");
        source.SelectedIndex=0;Pump();
        displays.SelectedIndex=0;Pump();
        vm.Act.Execute("screens");Pump();
        Check(!pick.IsVisible && displays.IsVisible && displays.SelectedIndex==0 && vm.Screen==vm.Screens[0],"display refresh");
        if(monitor)
        {
            vm.Area="0 0 200 200";
            vm.Act.Execute("scan");while(!vm.Idle) Pump();
            Check(vm.Status.Contains("отклонён") && vm.Preview==null && !vm.Ready && vm.History.Count==0,"unrelated desktop: "+vm.Status);
            vm.Area="";
            Console.WriteLine($"WGC monitor, no game rejected, {vm.Screens.Length} display(s) OK");
        }
        void Preview(string variable)
        {
            if(Environment.GetEnvironmentVariable(variable) is not {} path) return;
            var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(window);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var f=File.Create(path);png.Save(f);
        }
        CheckKeys(window,vm,dir);Pump();
        Preview("UNSAT_SETTINGS_PREVIEW");
        tabs.SelectedIndex=0;Pump();
        var start=Children<Button>(window).First(b=>b.CommandParameter as string=="start");start.Command.Execute(start.CommandParameter);Pump();
        Check(vm.SessionLabel.Contains("Ходка"),"start binding: "+vm.Status);
        vm.Open(scene.Clone());vm.Act.Execute("detect");while(!vm.Idle) Pump();
        vm.Act.Execute("count");
        Check(!vm.Ready && vm.Preview!=null && vm.Status.Contains("заблокирована"),"unrecognized panel must not be writable");
        vm.Scale="100";vm.Area="0 0 2560 1440";
        vm.Act.Execute("detect");while(!vm.Idle) Pump();
        Check(vm.Lines[0].Found=="2" && tabs.SelectedIndex==4,"debugger");
        Pump();
        Check(Children<Button>(window).Single(b=>b.CommandParameter as string=="export").IsEnabled,"export unavailable");
        Check(Children<TextBlock>(window).Any(t=>t.Text=="Огромный") && vm.Status.StartsWith("Проверьте стаки"),"missing visible result: "+vm.Status);
        CheckPng(vm,scene);
        Preview("UNSAT_DEBUG_PREVIEW");
        Pump();var zoom=(Slider)window.FindName("Zoom");var image=(Image)window.FindName("Photo");
        var before=image.PointToScreen(new System.Windows.Point(100,50)).X-image.PointToScreen(default).X;
        zoom.Value=3;Pump();
        Check(image.PointToScreen(new System.Windows.Point(100,50)).X-image.PointToScreen(default).X>before*2,"zoom");
        vm.Act.Execute("page");vm.Open(scene.Clone());vm.Act.Execute("detect");while(!vm.Idle) Pump();
        Check(vm.Lines[0].Found=="2" && vm.Hits.All(h=>!h.Include),"scroll overlap");
        vm.Hits[0].Include=true;vm.Hits[0].Amount="5";vm.Act.Execute("count");vm.Reason=1;vm.Act.Execute("save");Pump();
        Check(vm.Cards[0].Inventory.Contains("Огромный 7") && vm.Status=="Сохранено в SQLite","corrected page and audio: "+vm.Status);
        tabs.SelectedIndex=1; Pump();
        if(GraphicsCaptureSession.IsSupported())
        {
            var shot=vm.Camera!.Shot(CaptureItem.ForWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle));
            while(!shot.IsCompleted) Pump();
            using var frame=shot.GetAwaiter().GetResult();
            Cv2.MeanStdDev(frame,out _,out var deviation);
            Check(frame.Width>500 && deviation.Val1>5,"WGC frame");
            Console.WriteLine($"WGC own window OK: {frame.Width}x{frame.Height}");
        }
        var cards=Children<ListBox>(window).First(c=>c.ItemsSource==vm.Cards);
        cards.SelectedIndex=3;Pump();
        Check(vm.Selected==3 && vm.StockLines.All(l=>l.Available==0),"select by card");
        cards.SelectedIndex=0;Pump();
        vm.Operation=(int)ActionKind.Farm;
        vm.StockLines[5].Amount="4";vm.Act.Execute("op");Pump();
        vm.Operation=(int)ActionKind.Sale;
        vm.StockLines[0].Amount="8";vm.Act.Execute("op");
        Check(vm.Status.Contains("Недостаточно") && vm.StockLines[0].Available==7,"oversell");
        vm.StockLines[0].Amount="3";vm.StockLines[0].Price="120";
        vm.StockLines[1].Fill.Execute("fill");vm.StockLines[1].Price="70";Pump();
        Check(cards.SelectedIndex==0 && Equals(cards.SelectedItem,vm.Cards[0]),"store highlight lost after operation: "+cards.SelectedIndex);
        Preview("UNSAT_PREVIEW");
        vm.Act.Execute("op");Pump();
        Check(vm.History[0].Event is {Kind:"Продажа",Money:430} && vm.StockLines[0].Available==4 && vm.StockLines[1].Available==0 && vm.Prices[0].Amount=="0","batch sale: "+vm.Status);
        vm.Operation=(int)ActionKind.WriteOff;
        vm.Act.Execute("allGifts");vm.Act.Execute("op");Pump();
        Check(vm.StockLines.Take(5).All(l=>l.Available==0) && vm.StockLines[5].Available==4 && vm.History[0].Event.Kind=="Списание","write off gifts only");
        vm.Act.Execute("undo");vm.Act.Execute("undo");Pump();
        Check(vm.StockLines[0].Available==7 && vm.StockLines[1].Available==1 && vm.StockLines[5].Available==4,"undo both batches");
        Check(cards.SelectedIndex==vm.Selected && cards.SelectedIndex==0,"card after undo");
        vm.Act.Execute("compact");Pump();
        Check(window.Width<500 && Children<TextBlock>(window).Any(t=>t.IsVisible && t.Text==vm.CurrentTrip),"mini trip");
        Preview("UNSAT_MINI_PREVIEW");
        vm.Act.Execute("compact");Pump();
        tabs.SelectedIndex=2;Pump();
        vm.Category=2;Check(vm.Journal.Count>0 && vm.Journal.Cast<Row>().All(x=>x.Event.Kind=="Ходка"),"trip filter");
        vm.SearchText="нет такой ходки";Check(vm.Journal.IsEmpty,"search should exclude unrelated events");
        vm.SearchText="";vm.Category=0;
        Check(vm.Journal.Count==vm.History.Count && vm.GiftTotal==11 && vm.Distribution.Sum(x=>x.Count)==11,"journal reset and gift distribution");
        // The row button reaches the page command through the list; "Очистить" takes what the filter shows.
        int entries=vm.History.Count;Pump();
        var forget=Children<Button>(window).First(b=>b.CommandParameter is string key && key.StartsWith("forget:"));
        forget.Command.Execute(forget.CommandParameter);Pump();
        Check(vm.History.Count<entries && vm.GiftTotal==11 && vm.Status.StartsWith("Удалено из истории"),"forget from the journal: "+vm.Status);
        vm.Category=2;Pump();
        vm.Act.Execute("clearHistory");Pump();
        Check(vm.Journal.IsEmpty && !vm.History.Any(r=>r.Event.Kind=="Ходка") && vm.GiftTotal==11,"clear filtered trips");
        vm.Category=0;
        Check(vm.Prices.All(x=>x.Icon!=null) && vm.StockLines.All(x=>x.Icon!=null),"built-in and custom thumbnails");
        window.Width=830;window.Height=570;Pump();
        Check(vm.Narrow,"responsive navigation");
        for(int i=0;i<6;i++){tabs.SelectedIndex=i;Pump();Check(tabs.SelectedContent is FrameworkElement {IsVisible:true,ActualWidth:>600},"narrow screen "+i);}
        window.Close();
        if(Environment.GetEnvironmentVariable("UNSAT_GALLERY") is {} output) Gallery(Path.Combine(dir,"gallery"),output,stackFile);
        app.Shutdown();
        Console.WriteLine("Card selection, partial sale, price override, oversell, write-off, undo OK");
        Console.WriteLine("WPF tabs, commands, scroll review, compact OK");
    }
    static void Gallery(string dir,string output,string? stackFile)
    {
        Directory.CreateDirectory(dir);Directory.CreateDirectory(output);
        var now=DateTimeOffset.Now;
        using(var db=new Ledger(Path.Combine(dir,"records.sqlite")))
        {
            db.Apply(s=>{
                s.Prices=[65000,32000,17000,8200,3900,0];
                s.Stash(0,"Схрон №1","Кузня-11",false);s.Stash(1,"Схрон №2","Сады",false);
                return [s.Scan(2,[16,19,10,27,1,0],false,Origin.Reconcile,3,now.AddHours(-2))];
            });
            for(int i=0;i<7;i++)
            {
                var t=now.AddDays(i-7);
                db.Apply(s=>{
                    s.Start(t);
                    var farm=s.Batch(i%2,[i%3,1+i%4,1+i%2,3+i,2,20*i],ActionKind.Farm,0);
                    return [farm,..s.Finish(t.AddMinutes(40))];
                });
            }
            db.Apply(s=>{
                s.Start(now.AddMinutes(-42).AddSeconds(-15));
                return [s.Batch(3,[1,3,4,7,5,0],ActionKind.Farm,0),s.CloseTrip(now.AddMinutes(-14))];
            });
            db.Apply(s=>[s.Batch(3,[0,1,2,2,7,0],ActionKind.Farm,0)]);
            db.Apply(s=>[s.Batch(3,[1,1,3,4,0,0],ActionKind.Transfer,1)]);
            db.Apply(s=>[s.Operate(1,1,1,ActionKind.Sale,0)]);
        }
        var model=new Tracker(dir);
        var view=new MainWindow(model){Width=1340,Height=900};
        view.Show();
        void Pump()=>view.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        void Shot(string name,double scale=1)
        {
            Pump();
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(210)};
            var frame=new DispatcherFrame();
            timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
            timer.Start();Dispatcher.PushFrame(frame);view.UpdateLayout();
            var target=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth*scale),(int)Math.Ceiling(view.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            target.Render(view);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
            using var stream=File.Create(Path.Combine(output,name+".png"));encoder.Save(stream);
        }
        Pump();
        Check(model.Bars.Length==7 && model.Bars.Any(b=>b.Height==114) && model.Prices.All(p=>p.Icon!=null),"real chart and caviar icon");
        var nav=Children<TabControl>(view).Single();
        model.Act.Execute("screens");Pump();
        Shot("01-Dashboard");
        nav.SelectedIndex=1;model.Selected=2;Pump();
        model.StockLines[0].Amount="3";model.StockLines[1].Amount="2";Shot("02-Storage");
        nav.SelectedIndex=2;Shot("03-History");
        nav.SelectedIndex=3;Shot("04-Items");
        nav.SelectedIndex=4;
        if(stackFile!=null)
        {
            model.Open(Vision.Load(stackFile));model.Act.Execute("detect");while(!model.Idle) Pump();
            Check(model.Lines.Take(5).Sum(x=>int.Parse(x.Found))==73,"gallery frame totals");
            ((ComboBox)view.FindName("OriginPicker")).SelectedIndex=0;
        }
        Shot("05-Debugger");
        nav.SelectedIndex=5;model.Act.Execute("screens");Shot("06-Settings");
        model.Act.Execute("compact");Shot("07-Compact");model.Act.Execute("compact");
        nav.SelectedIndex=0;view.Width=960;view.Height=720;Shot("08-Narrow-150pct",1.5);
        foreach(var scroll in Children<ScrollViewer>(view)) scroll.ScrollToEnd();
        Shot("09-Narrow-stores-150pct",1.5);
        nav.SelectedIndex=1;Shot("10-Narrow-storage-150pct",1.5);
        view.Close();Console.WriteLine("Rendered all screens: "+output);
    }
}
