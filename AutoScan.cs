using OpenCvSharp;

namespace Unsat;

public sealed record Observation(int Store, int[] Counts);
public sealed class ReviewRequired(int store,string reason) : Exception(reason)
{
    public int Store {get;}=store;
}

public static class AutoScan
{
    // Caviar is farm only while it sits in a stash. Carried out, it turns into tree
    // points at the base, so the inventory and the personal storage ignore it.
    public static bool Tracks(int store,int item) => item!=State.Caviar || store is 0 or 1;

    public static Observation[] Read(Mat frame,Vision cv,State state,int? stash,string key)
    {
        var panels=Calibration.Visible(frame);
        if(panels.Inventory is not {} inventory || (panels.Stash!=null && panels.Warehouse!=null))
            throw new InvalidOperationException("Игровая панель не подтверждена. Снимок отклонён.");
        if(stash is not (null or 0 or 1)) throw new ArgumentOutOfRangeException(nameof(stash));
        if(stash!=null && panels.Stash==null)
            throw new InvalidOperationException("Схрон не найден. "+key);
        int left=2;
        if(panels.Stash!=null)
        {
            if(stash==null && state.Stores[0].Active && state.Stores[1].Active)
                throw new InvalidOperationException("Открыт схрон без номера. "+key);
            left=stash ?? (state.Stores[0].Active ? 0 : 1);
            state.Get(left);
        }
        Observation Measure(int id,ScanPlan plan)
        {
            var hits=cv.Search(frame,plan.Area,plan.Scale);
            int[] counts=new int[Catalog.Names.Length];
            foreach(var hit in hits)
            {
                if(!Tracks(id,hit.Item)) continue;
                if(hit.Score<.85 || hit.DigitScore<StackDigits.Sure || hit.Count is not int n)
                    throw new ReviewRequired(id,$"{state.Get(id).Name}: проверьте «{hit.Name}»");
                counts[hit.Item]=checked(counts[hit.Item]+n);
            }
            return new(id,counts);
        }
        return (panels.Stash ?? panels.Warehouse) is {} storage
            ? [Measure(left,storage),Measure(3,inventory)] : [Measure(3,inventory)];
    }

    public static Entry[] Apply(State state,Observation[] views,DateTimeOffset at)
    {
        views=[..views.Select(v=>v with {Counts=[..v.Counts.Select((n,i)=>Tracks(v.Store,i) ? n : 0)]})];
        // Validate the entire frame before writing either panel. A drop is not a loss:
        // scrolling and tooltips can hide stacks. Only a visible counterpart justifies it.
        // Caviar has no counterpart: every stash scan also reads the inventory, which
        // ignores it. A caviar drop leaves the books instead.
        for(int side=0;side<views.Length;side++)
        {
            var view=views[side];
            var store=state.Get(view.Store);
            for(int i=0;i<view.Counts.Length;i++)
            {
                int drop=store.Stock[i]-view.Counts[i];
                if(drop<=0 || i==State.Caviar) continue;
                if(views.Length==1 || views[1-side].Counts[i]-state.Get(views[1-side].Store).Stock[i]<drop)
                    throw new ReviewRequired(view.Store,$"{store.Name}: не видно {drop} шт. «{Catalog.Names[i]}». Остатки сохранены без изменений");
            }
        }
        List<Entry> entries=[];
        foreach(var view in views)
        {
            int left=state.Get(view.Store).Stock[State.Caviar]-view.Counts[State.Caviar];
            if(left>0)
            {
                var off=state.Operate(view.Store,State.Caviar,left,ActionKind.WriteOff,0);
                entries.Add(off with {Detail=off.Detail+(Tracks(view.Store,State.Caviar) ? " · икра вынесена" : " · икра здесь не учитывается")});
            }
        }
        if(views.Length==2)
        {
            for(int side=0;side<2;side++)
            {
                var from=views[side];
                for(int i=0;i<from.Counts.Length;i++)
                {
                    int moved=state.Get(from.Store).Stock[i]-from.Counts[i];
                    if(moved>0) entries.Add(state.Operate(from.Store,i,moved,ActionKind.Transfer,views[1-side].Store));
                }
            }
        }
        foreach(var view in views)
        {
            var store=state.Get(view.Store);
            bool baseline=store.Scanned==null;
            var origin=!baseline && state.Session?.Since!=null ? Origin.Farm : Origin.Reconcile;
            var update=state.Scan(view.Store,view.Counts,false,origin,0,at);
            entries.Add(update with {Kind=baseline ? "Начальный остаток" : "Автоскан"});
        }
        return entries.ToArray();
    }
}
