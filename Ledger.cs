using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Unsat;

public sealed class Store(string name, string location)
{
    public string Name { get; set; } = name;
    public string Location { get; set; } = location;
    public bool Active { get; set; } = true;
    public int[] Stock { get; set; } = new int[6];
    public DateTimeOffset? Scanned { get; set; }
}
public sealed class Run
{
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset? Since { get; set; }
    public TimeSpan Saved { get; set; }
    public TimeSpan TripStart { get; set; }
    public int Trip { get; set; } = 1;
    public int[] Total { get; set; } = new int[6];
    public int[] Current { get; set; } = new int[6];
    public long Revenue { get; set; }
    public long TripRevenue { get; set; }
    public TimeSpan Elapsed(DateTimeOffset now) => Saved + (Since is {} s && now>s ? now-s : TimeSpan.Zero);
}
public sealed class State
{
    public Store[] Stores { get; set; } = [new("Схрон №1",""),new("Схрон №2",""),new("Персональный склад","База"),new("Инвентарь","Персонаж")];
    public long[] Prices { get; set; } = new long[6];
    public Run? Session { get; set; }
    // Caviar is a barter item, not a gift: every total shows it separately.
    public const int Caviar = 5;
    public static string Amount(long gifts,long caviar) => caviar==0 ? $"{gifts:N0} подарков" : $"{gifts:N0} подарков · {caviar:N0} икры";
    public static string Amount(int[] counts) => Amount(counts.Take(Caviar).Sum(n=>(long)n),counts[Caviar]);
    public long Value(int[] counts) => counts.Select((n,i)=>checked(n*Prices[i])).Sum();
    public long Balance => Stores.Sum(s=>Value(s.Stock));
    public Store Get(int id) => Stores[id].Active ? Stores[id] : throw new InvalidOperationException("Сначала создайте схрон");
    public void Stash(int id,string name,string location,bool remove)
    {
        if (id is not (0 or 1)) throw new InvalidOperationException("Это не схрон");
        if (remove) Stores[id]=new($"Схрон №{id+1}",""){Active=false};
        else
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            Stores[id].Name=name.Trim(); Stores[id].Location=location.Trim(); Stores[id].Active=true;
        }
    }
    public void Start(DateTimeOffset now)
    {
        if (Session!=null) throw new InvalidOperationException("Сессия уже идёт");
        Session=new(){Start=now,Since=now};
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public Run Running => Session ?? throw new InvalidOperationException("Нет активной сессии");
    public void Toggle(DateTimeOffset now)
    {
        var r=Running; r.Saved=r.Elapsed(now); r.Since=r.Since==null ? now : null;
    }
    public Entry CloseTrip(DateTimeOffset now)
    {
        var r=Running; var elapsed=r.Elapsed(now);
        var e=new Entry("Ходка",$"{r.Start.LocalDateTime:g} · №{r.Trip}",r.Current,r.TripRevenue,elapsed-r.TripStart);
        r.Trip++; r.TripStart=elapsed; r.Current=new int[6]; r.TripRevenue=0; return e;
    }
    public Entry[] Finish(DateTimeOffset now)
    {
        var r=Running;
        var trip=CloseTrip(now); Session=null;
        return [trip,new("Сессия",$"С {r.Start.LocalDateTime:g} · ходок: {r.Trip-1}",r.Total,r.Revenue,r.Elapsed(now))];
    }
    void Earn(int i,int amount)
    {
        var r=Running;
        if (r.Since==null) throw new InvalidOperationException("Сессия на паузе");
        checked { r.Total[i]+=amount; r.Current[i]+=amount; r.Revenue+=Prices[i]*amount; r.TripRevenue+=Prices[i]*amount; }
    }
    public Entry Operate(int id,int item,int n,ActionKind kind,int other)
    {
        int[] counts=new int[Catalog.Names.Length]; counts[item]=n;
        return Batch(id,counts,kind,other);
    }
    public Entry Batch(int id,int[] counts,ActionKind kind,int other,long[]? salePrices=null)
    {
        var source=Get(id);
        var target=kind==ActionKind.Transfer ? Get(other) : null;
        if(target==source) throw new ArgumentException("Выберите другое хранилище");
        if(counts.Length!=source.Stock.Length || counts.All(n=>n==0) || counts.Any(n=>n<0))
            throw new ArgumentException("Проверьте количество");
        var prices=kind==ActionKind.Sale && salePrices!=null ? salePrices : Prices;
        long value=0;
        for(int i=0;i<counts.Length;i++)
        {
            if(prices[i]<0) throw new ArgumentException("Отрицательная цена");
            if(kind!=ActionKind.Farm && counts[i]>source.Stock[i])
                throw new InvalidOperationException("Недостаточно предметов: "+Catalog.Names[i]);
            value=checked(value+counts[i]*prices[i]);
        }
        for(int i=0;i<counts.Length;i++)
        {
            int n=counts[i];
            if(n==0) continue;
            if(kind==ActionKind.Farm)
            {
                Earn(i,n);
                source.Stock[i]=checked(source.Stock[i]+n);
            }
            else
            {
                if(target!=null) target.Stock[i]=checked(target.Stock[i]+n);
                source.Stock[i]-=n;
            }
        }
        string label=kind switch
        {
            ActionKind.Farm=>"Фарм",ActionKind.Sale=>"Продажа",ActionKind.Loss=>"Потеря",
            ActionKind.Transfer=>"Перенос",ActionKind.WriteOff=>"Списание",_=>throw new ArgumentOutOfRangeException(nameof(kind))
        };
        string detail=target==null ? source.Name : source.Name+" → "+target.Name;
        if(kind==ActionKind.Sale)
            detail+=" · "+string.Join(", ",counts.Select((n,i)=>n==0?null:$"{Catalog.Names[i]} по {prices[i]:N0} ₽").Where(s=>s!=null));
        return new(label,detail,counts,value);
    }
    public Entry Scan(int id,int[] totals,bool full,Origin origin,int source,DateTimeOffset captured)
    {
        var s=Get(id); var delta=new int[6];
        bool baseline=s.Scanned==null;
        for (int i=0;i<6;i++)
        {
            if (totals[i]<0) throw new ArgumentException("Отрицательный остаток");
            delta[i]=totals[i]-s.Stock[i];
            if (!full) delta[i]=Math.Max(0,delta[i]);
            if (delta[i]>0)
            {
                if (origin==Origin.Farm) Earn(i,delta[i]);
                if (origin==Origin.Transfer)
                {
                    if (source==id || Get(source).Stock[i]<delta[i]) throw new InvalidOperationException($"Проверьте источник: {Catalog.Names[i]}");
                    Stores[source].Stock[i]-=delta[i];
                }
            }
            s.Stock[i]+=delta[i];
        }
        s.Scanned=captured;
        string reason=origin switch {Origin.Farm=>"прирост: фарм",Origin.Transfer=>"из «"+Stores[source].Name+"»",_=>"сверка"};
        return new(baseline?"Начальный остаток":full?"Полный скан":"Частичный скан",$"{s.Name} · {reason}",delta,Value(delta));
    }
}
public enum ActionKind { Farm,Sale,Loss,Transfer,WriteOff }
public enum Origin { Reconcile,Farm,Transfer }
public record Entry(string Kind,string Detail,int[]? Counts=null,long? Money=null,TimeSpan? Duration=null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Redundant => Kind is "Автоскан" or "Полный скан" or "Частичный скан" && Counts!=null && Counts.All(n=>n==0);
    public string Summary => Counts==null ? "" : string.Join(" · ",Counts.Select((n,i)=>n==0 ? null : $"{Catalog.Names[i]} {n}").Where(x=>x!=null));
}
public record Row(DateTimeOffset At,Entry Event,long Id=0,int Index=0)
{
    public string Key => $"forget:{Id}:{Index}";
}

public sealed class Ledger : IDisposable
{
    readonly SqliteConnection db;
    public State Data { get; private set; }
    public Ledger(string path)
    {
        db=new(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false}.ToString()); db.Open();
        using var c=db.CreateCommand();
        c.CommandText="CREATE TABLE IF NOT EXISTS journal(id INTEGER PRIMARY KEY, at TEXT NOT NULL, events TEXT NOT NULL, state TEXT NOT NULL); CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY,value TEXT NOT NULL)";
        c.ExecuteNonQuery(); Data=Read();
    }
    State Read(SqliteTransaction? transaction=null)
    {
        using var c=db.CreateCommand(); c.Transaction=transaction; c.CommandText="SELECT state FROM journal ORDER BY id DESC LIMIT 1";
        return c.ExecuteScalar() is string json ? JsonSerializer.Deserialize<State>(json)! : new();
    }
    public void Apply(Func<State,Entry[]> change)
    {
        using var t=db.BeginTransaction(); var next=Read(t); var events=change(next);
        _=next.Balance;
        using var c=db.CreateCommand(); c.Transaction=t;
        if(events.All(e=>e.Redundant))
        {
            // Keep the new scan timestamps on the current snapshot, not a new undo step.
            c.CommandText="UPDATE journal SET state=$state WHERE id=(SELECT MAX(id) FROM journal)";
        }
        else
        {
            c.CommandText="INSERT INTO journal(at,events,state) VALUES($at,$events,$state)";
            c.Parameters.AddWithValue("$at",DateTimeOffset.Now.ToString("O"));
            c.Parameters.AddWithValue("$events",JsonSerializer.Serialize(events.Where(e=>!e.Redundant)));
        }
        c.Parameters.AddWithValue("$state",JsonSerializer.Serialize(next)); c.ExecuteNonQuery(); t.Commit(); Data=next;
    }
    public void Undo()
    {
        using var t=db.BeginTransaction();
        using var c=db.CreateCommand(); c.Transaction=t;
        c.CommandText="SELECT id,events FROM journal ORDER BY id DESC";
        long? id=null;
        bool barrier=false;
        using(var reader=c.ExecuteReader())
        {
            while(reader.Read())
            {
                var events=JsonSerializer.Deserialize<Entry[]>(reader.GetString(1))!;
                // Rolling back past a history edit would bring back what was removed.
                if(events.Length==0) { barrier=true; break; }
                // Older databases may end with many unchanged scans.
                if(events.All(e=>e.Redundant)) continue;
                id=reader.GetInt64(0); break;
            }
        }
        if(id==null) throw new InvalidOperationException(barrier ? "Отмена недоступна: история изменена после этой операции" : "Нет операций");
        c.CommandText="DELETE FROM journal WHERE id >= $id";
        c.Parameters.AddWithValue("$id",id.Value); c.ExecuteNonQuery(); t.Commit(); Data=Read();
    }
    public IEnumerable<Row> History()
    {
        using var c=db.CreateCommand(); c.CommandText="SELECT id,at,events FROM journal ORDER BY id DESC";
        using var r=c.ExecuteReader();
        while(r.Read())
        {
            var events=JsonSerializer.Deserialize<Entry[]>(r.GetString(2))!;
            for(int i=0;i<events.Length;i++)
                if(!events[i].Redundant) yield return new(DateTimeOffset.Parse(r.GetString(1)),events[i],r.GetInt64(0),i);
        }
    }

    // Removes entries from the history; stock snapshots stay as they are. A trip also
    // leaves its session's totals, and a session takes its trips along. The edit is
    // stored as a snapshot without events, which Undo does not step over.
    public int Forget(IEnumerable<(long Id,int Index)> picked)
    {
        using var t=db.BeginTransaction();
        var state=Read(t);
        var rows=new Dictionary<long,Entry[]>();
        using(var c=db.CreateCommand())
        {
            c.Transaction=t; c.CommandText="SELECT id,events FROM journal";
            using var r=c.ExecuteReader();
            while(r.Read()) rows[r.GetInt64(0)]=JsonSerializer.Deserialize<Entry[]>(r.GetString(1))!;
        }
        var removed=picked.Where(p=>rows.TryGetValue(p.Id,out var e) && p.Index>=0 && p.Index<e.Length).ToHashSet();
        if(removed.Count==0) return 0;
        foreach(var (id,i) in removed.ToArray())
            if(rows[id][i] is {Kind:"Сессия"} session && SessionLabel(session) is {} label)
                foreach(var (other,events) in rows)
                    for(int k=0;k<events.Length;k++)
                        if(events[k] is {Kind:"Ходка"} trip && TripLabel(trip)==label) removed.Add((other,k));
        var changed=removed.Select(p=>p.Id).ToHashSet();
        foreach(var (id,i) in removed)
        {
            var trip=rows[id][i];
            if(trip.Kind!="Ходка" || TripLabel(trip) is not {} label) continue;
            var counts=trip.Counts??new int[6];
            var duration=trip.Duration??TimeSpan.Zero;
            if(state.Session is {} run && $"{run.Start.LocalDateTime:g}"==label)
            {
                for(int k=0;k<counts.Length;k++) run.Total[k]=Math.Max(0,run.Total[k]-counts[k]);
                run.Revenue=Math.Max(0,run.Revenue-(trip.Money??0));
                // While running, the time since the last resume is counted from Since.
                var fromSaved=run.Saved<duration ? run.Saved : duration;
                run.Saved-=fromSaved;
                if(run.Since is {} since) run.Since=since+(duration-fromSaved);
                run.TripStart=Less(run.TripStart,duration);
                run.Trip=Math.Max(1,run.Trip-1);
                continue;
            }
            foreach(var (other,events) in rows)
                for(int k=0;k<events.Length;k++)
                    if(events[k] is {Kind:"Сессия"} session && SessionLabel(session)==label && !removed.Contains((other,k)))
                    {
                        int trips=int.TryParse(session.Detail[(session.Detail.LastIndexOf(' ')+1)..],out int n) ? Math.Max(0,n-1) : 0;
                        events[k]=session with
                        {
                            Detail=$"С {label} · ходок: {trips}",
                            Counts=session.Counts?.Select((x,j)=>Math.Max(0,x-(j<counts.Length?counts[j]:0))).ToArray(),
                            Money=session.Money is long money ? Math.Max(0,money-(trip.Money??0)) : null,
                            Duration=session.Duration is TimeSpan d ? Less(d,duration) : null
                        };
                        changed.Add(other);
                    }
        }
        using(var c=db.CreateCommand())
        {
            c.Transaction=t;
            c.CommandText="UPDATE journal SET events=$events WHERE id=$id";
            var events=c.Parameters.Add("$events",SqliteType.Text);
            var key=c.Parameters.Add("$id",SqliteType.Integer);
            foreach(var id in changed)
            {
                events.Value=JsonSerializer.Serialize(rows[id].Where((_,k)=>!removed.Contains((id,k))));
                key.Value=id;
                c.ExecuteNonQuery();
            }
            c.Parameters.Clear();
            c.CommandText="INSERT INTO journal(at,events,state) VALUES($at,'[]',$state)";
            c.Parameters.AddWithValue("$at",DateTimeOffset.Now.ToString("O"));
            c.Parameters.AddWithValue("$state",JsonSerializer.Serialize(state));
            c.ExecuteNonQuery();
        }
        t.Commit(); Data=state;
        return removed.Count;
    }
    static TimeSpan Less(TimeSpan a,TimeSpan b) => a>b ? a-b : TimeSpan.Zero;
    // Trips and sessions carry their session's start time: "<start> · №2", "С <start> · ходок: 3".
    static string? TripLabel(Entry e) => e.Detail.LastIndexOf(" · №") is int at and >0 ? e.Detail[..at] : null;
    static string? SessionLabel(Entry e) => e.Detail.StartsWith("С ") && e.Detail.LastIndexOf(" · ходок: ") is int at and >2 ? e.Detail[2..at] : null;
    public string? Setting(string key,string? value=null)
    {
        using var c=db.CreateCommand(); c.Parameters.AddWithValue("$k",key);
        if(value==null) { c.CommandText="SELECT value FROM settings WHERE key=$k"; return c.ExecuteScalar() as string; }
        c.CommandText="INSERT OR REPLACE INTO settings VALUES($k,$v)"; c.Parameters.AddWithValue("$v",value); c.ExecuteNonQuery(); return value;
    }
    public void Dispose()=>db.Dispose();
}
