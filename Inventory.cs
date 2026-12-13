using System.ComponentModel;
using System.Windows.Input;

namespace Unsat;

public sealed class StockLine : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    readonly Action changed;
    public string Name {get;}
    public System.Windows.Media.Imaging.BitmapSource? Icon {get;init;}
    public int Available {get;}
    public ICommand Fill {get;}
    string amount="0",price;
    public StockLine(string name,int available,long unitPrice,Action changed)
    {
        Name=name; Available=available; price=unitPrice.ToString(); this.changed=changed;
        Fill=new Command(_=>Amount=Available.ToString());
    }
    void Update(string field)
    {
        PropertyChanged?.Invoke(this,new(field));
        PropertyChanged?.Invoke(this,new(nameof(Subtotal)));
        changed();
    }
    public string Amount {get=>amount;set {if(value!=amount){amount=value;Update(nameof(Amount));}}}
    public string Price {get=>price;set {if(value!=price){price=value;Update(nameof(Price));}}}
    public int Quantity=>string.IsNullOrWhiteSpace(amount)?0:int.TryParse(amount,out int n) && n>=0?n:-1;
    public int UnitPrice=>int.TryParse(price,out int p) && p>=0?p:-1;
    public string Subtotal=>Quantity<0 || UnitPrice<0 ? "—" : $"{(long)Quantity*UnitPrice:N0} ₽";
}

public sealed partial class Tracker
{
    public StockLine[] StockLines {get;private set;}=[];
    public string SelectedName=>Data.Stores[selected].Name;
    public bool CanTrade=>Data.Stores[selected].Active;
    int operation=(int)ActionKind.Sale;
    public int Operation
    {
        get=>operation;
        set
        {
            if(value<0 || operation==value) return;
            operation=value;
            ResetOrder();
            Notify(nameof(Operation)); Notify(nameof(IsSale)); Notify(nameof(IsTransfer)); Notify(nameof(ApplyLabel));
        }
    }
    public bool IsSale=>operation==(int)ActionKind.Sale;
    public bool IsTransfer=>operation==(int)ActionKind.Transfer;
    public string ApplyLabel=>((ActionKind)operation) switch
    {
        ActionKind.Farm=>"Добавить фарм",ActionKind.Sale=>"Продать",ActionKind.Loss=>"Записать потерю",
        ActionKind.Transfer=>"Перенести",ActionKind.WriteOff=>"Списать",_=>throw new InvalidOperationException()
    };
    public string OrderTotal
    {
        get
        {
            if(StockLines.Any(l=>l.Quantity<0 || l.UnitPrice<0)) return "Проверьте числа";
            if(operation!=(int)ActionKind.Farm && StockLines.Any(l=>l.Quantity>l.Available)) return "Недостаточно предметов";
            decimal total=StockLines.Sum(l=>(decimal)l.Quantity*l.UnitPrice);
            long gifts=StockLines.Take(State.Caviar).Sum(l=>(long)l.Quantity);
            return $"{State.Amount(gifts,StockLines[State.Caviar].Quantity)}   ·   {total:N0} ₽";
        }
    }
    bool orderError;
    void UpdateTotal()
    {
        Notify(nameof(OrderTotal));
        if(orderError) { orderError=false; Report("Проверьте итог операции перед подтверждением"); }
    }
    void ResetOrder()
    {
        orderError=false;
        var stock=Data.Stores[selected].Stock;
        StockLines=Items.Select((name,i)=>new StockLine(name,stock[i],Data.Prices[i],UpdateTotal){Icon=icons[i]}).ToArray();
        Notify(nameof(StockLines)); Notify(nameof(OrderTotal));
    }
    void SubmitOrder()
    {
        var kind=(ActionKind)operation;
        var counts=StockLines.Select(l=>l.Quantity).ToArray();
        orderError=true;
        if(counts.All(n=>n==0)) throw new ArgumentException("Укажите количество хотя бы одного предмета");
        if(StockLines.Any(l=>l.Quantity<0 || l.UnitPrice<0 || (kind!=ActionKind.Farm && l.Quantity>l.Available)))
            throw new ArgumentException(OrderTotal);
        if(IsTransfer && (Other<0 || Other==selected)) throw new ArgumentException("Выберите другое хранилище");
        var target=IsTransfer ? " → "+Data.Get(Other).Name : "";
        orderError=false;
        var lines=StockLines.Where(l=>l.Quantity>0).Select(l=>IsSale ? $"{l.Name}: {l.Quantity} × {l.UnitPrice:N0} ₽" : $"{l.Name}: {l.Quantity}");
        if(!Confirm($"{ApplyLabel}: {SelectedName}{target}\n\n{string.Join("\n",lines)}\n\nИтого: {OrderTotal}\nТолько в учёте трекера.")) return;
        var prices=IsSale ? StockLines.Select(l=>(long)l.UnitPrice).ToArray() : null;
        string summary=$"{ApplyLabel} · {SelectedName}{target} · {OrderTotal}";
        Change(s=>[s.Batch(selected,counts,kind,Other,prices)]);
        Report("Записано: "+summary);
    }
}
