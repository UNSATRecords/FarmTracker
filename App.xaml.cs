using System.Windows;
namespace Unsat;
public partial class App : Application
{
    readonly Mutex instance=new(false,@"Local\UNSATRecordsTracker");
    protected override void OnStartup(StartupEventArgs e)
    {
        try { if(!instance.WaitOne(0)){ MessageBox.Show("UNSAT Records уже запущен"); Shutdown();return; } }
        catch(AbandonedMutexException) { }
        OpenCvSharp.Cv2.SetNumThreads(2);
        base.OnStartup(e);
    }
}
