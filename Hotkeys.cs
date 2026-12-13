using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Unsat;

public readonly record struct Shortcut(Key Key,ModifierKeys Modifiers=ModifierKeys.None)
{
    public override string ToString()
    {
        string name=Key is >=Key.D0 and <=Key.D9 ? (Key-Key.D0).ToString() : Key.ToString();
        return (Modifiers.HasFlag(ModifierKeys.Control)?"Ctrl+":"")+
               (Modifiers.HasFlag(ModifierKeys.Shift)?"Shift+":"")+
               (Modifiers.HasFlag(ModifierKeys.Alt)?"Alt+":"")+
               (Modifiers.HasFlag(ModifierKeys.Windows)?"Win+":"")+name;
    }
}

public sealed class BindingRow(string action,string label,Shortcut? initial):INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Action {get;}=action;
    public string Label {get;}=label;
    public Shortcut? Value {get;private set;}=initial;
    public string Text=>Value?.ToString()??"Не назначено";
    public void Set(Shortcut? value)
    {
        Value=value;
        PropertyChanged?.Invoke(this,new(nameof(Text)));
    }
}

public sealed class Hotkeys : IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint window,int id,uint modifiers,int key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint window,int id);
    readonly nint hwnd;
    readonly HwndSource source;
    readonly Action<string> execute;
    Dictionary<int,(Shortcut Chord,string Action)> active=[];

    public Hotkeys(nint hwnd,Action<string> execute)
    {
        this.hwnd=hwnd;
        this.execute=execute;
        source=HwndSource.FromHwnd(hwnd);
        source.AddHook(OnMessage);
    }
    public static bool Assignable(Key key)=>key is not (Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or Key.DeadCharProcessed) && KeyInterop.VirtualKeyFromKey(key)!=0;

    public void Bind(IReadOnlyDictionary<string,Shortcut?> requested)
    {
        // IDs encode the combination, not the action: swaps never release live keys.
        var next=new Dictionary<int,(Shortcut Chord,string Action)>();
        foreach(var (action,value) in requested)
        {
            if(value is not {} chord) continue;
            if(!Assignable(chord.Key)) throw new ArgumentException("Добавьте обычную клавишу к модификаторам");
            int id=((int)chord.Modifiers<<8)|KeyInterop.VirtualKeyFromKey(chord.Key);
            if(!next.TryAdd(id,(chord,action))) throw new ArgumentException($"{chord} назначено дважды");
        }
        List<int> acquired=[];
        foreach(var (id,binding) in next)
        {
            if(active.ContainsKey(id)) continue;
            if(!RegisterHotKey(hwnd,id,0x4000|(uint)binding.Chord.Modifiers,id&255))
            {
                foreach(int added in acquired) UnregisterHotKey(hwnd,added);
                throw new InvalidOperationException($"{binding.Chord} занято или зарезервировано Windows. Настройки не изменены.");
            }
            acquired.Add(id);
        }
        foreach(int id in active.Keys) if(!next.ContainsKey(id)) UnregisterHotKey(hwnd,id);
        active=next;
    }
    nint OnMessage(nint h,int message,nint id,nint data,ref bool handled)
    {
        if(message==0x312 && active.TryGetValue((int)id,out var binding))
        {
            handled=true;
            if(Keyboard.FocusedElement is System.Windows.Controls.TextBox {DataContext: BindingRow row})
            {
                row.Set(binding.Chord);
                Keyboard.ClearFocus();
            }
            else execute(binding.Action);
        }
        return 0;
    }
    public void Dispose()
    {
        source.RemoveHook(OnMessage);
        foreach(int id in active.Keys) UnregisterHotKey(hwnd,id);
        active.Clear();
    }
}
