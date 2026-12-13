using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace Unsat;
public partial class MainWindow : Window
{
    readonly Tracker vm;
    Point start;
    Size saved;
    public MainWindow() : this(new Tracker(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"UNSAT Records"))) { }
    public MainWindow(Tracker tracker)
    {
        vm=tracker;
        InitializeComponent(); DataContext=vm;
        if(typeof(MainWindow).Assembly.GetName().Version is {} version) CaptionText.Text+=$"   ·   v{version.ToString(3)}";
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        SizeChanged+=(_,_)=>AdaptLayout();
        StateChanged+=(_,_)=>{
            bool full=WindowState==WindowState.Maximized;
            Root.Margin=full ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
            MaxButton.Content=full ? "\uE923" : "\uE922";
        };
        SourceInitialized+=(_,_)=>vm.Attach(new WindowInteropHelper(this).Handle);
        Closing+=(_,e)=>e.Cancel=!vm.Idle;
        Closed+=(_,_)=>vm.Dispose();
        vm.WindowAction=_=>Compact();
        vm.ScanSignal+=ScanSound.Play;
        vm.PropertyChanged+=(_,e)=>{if(e.PropertyName=="" || e.PropertyName==nameof(vm.Preview)) Mark.Visibility=Visibility.Collapsed;};
    }
    void SelectNumber(object sender,KeyboardFocusChangedEventArgs e)=>((TextBox)sender).SelectAll();
    void RecordKey(object sender,KeyEventArgs e)
    {
        e.Handled=true;
        var key=e.Key==Key.System ? e.SystemKey : e.Key;
        if(!e.IsRepeat && Hotkeys.Assignable(key))
        {
            ((BindingRow)((TextBox)sender).DataContext).Set(new Shortcut(key,Keyboard.Modifiers));
            Keyboard.ClearFocus();
        }
    }
    void RemoveKey(object sender,RoutedEventArgs e)=>((BindingRow)((Button)sender).DataContext).Set(null);
    void MinimizeWindow(object sender,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
    void MaximizeWindow(object sender,RoutedEventArgs e)
    {
        if(WindowState==WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    void CloseWindow(object sender,RoutedEventArgs e)=>Close();
    void AdaptLayout()
    {
        vm.Narrow=ActualWidth<1190 || ActualHeight<630;
        double scale=Math.Min(1,ActualWidth/990);
        RailCap.Width=(vm.Narrow ? 69 : 208)*scale;
        Shell.LayoutTransform=scale<1 && scale>0 ? new System.Windows.Media.ScaleTransform(scale,scale) : System.Windows.Media.Transform.Identity;
    }
    void Compact()
    {
        bool small=Shell.Visibility==Visibility.Visible;
        WindowState=WindowState.Normal;
        if(small) saved=new Size(Width,Height);
        Shell.Visibility=small?Visibility.Collapsed:Visibility.Visible;
        Mini.Visibility=small?Visibility.Visible:Visibility.Collapsed;
        if(!small) Topmost=false;
        RailCap.Visibility=small?Visibility.Collapsed:Visibility.Visible;
        MinWidth=small?390:800; MinHeight=small?320:500;
        Width=small?490:saved.Width; Height=small?Math.Min(720,SystemParameters.WorkArea.Height):saved.Height;
        AdaptLayout();
    }
    void BeginSelection(object sender,MouseButtonEventArgs e)
    {
        if(vm.Preview==null)return;
        start=e.GetPosition(Photo);Photo.CaptureMouse();Mark.Visibility=Visibility.Visible;MoveSelection(sender,e);
    }
    void MoveSelection(object sender,MouseEventArgs e)
    {
        if(!Photo.IsMouseCaptured)return;
        var p=e.GetPosition(Photo); double x=Math.Clamp(p.X,0,Photo.ActualWidth),y=Math.Clamp(p.Y,0,Photo.ActualHeight);
        Canvas.SetLeft(Mark,Math.Min(x,start.X));Canvas.SetTop(Mark,Math.Min(y,start.Y));
        Mark.Width=Math.Abs(x-start.X);Mark.Height=Math.Abs(y-start.Y);
    }
    void EndSelection(object sender,MouseButtonEventArgs e)
    {
        if(!Photo.IsMouseCaptured)return;
        MoveSelection(sender,e); Photo.ReleaseMouseCapture();
        vm.Select(new((int)Canvas.GetLeft(Mark),(int)Canvas.GetTop(Mark),(int)Mark.Width,(int)Mark.Height));
    }
}
