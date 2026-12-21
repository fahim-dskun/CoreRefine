using Velopack;

namespace CoreRefine.App;

internal static class Program
{
    [STAThread]
    public static void Main()
    {
        // Handle setup events before WPF creates any windows or initializes storage.
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
