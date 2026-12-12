using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Rise.App.Player;
using System;
using System.Linq;
using System.Threading;

namespace Rise.App;

public static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--com-server", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(a, "-Embedding", StringComparison.OrdinalIgnoreCase)))
        {
            ExplorerCommandComServer.Run();
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
    }
}
