using Avalonia;

namespace SubLingo.SubtitleEdit;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("This is a Subtitle Edit plugin. Usage: SubLingo <requestFilePath>");
            return 1;
        }

        PluginRequest request;
        try
        {
            request = PluginRequest.Load(args[0]);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Could not read the request: " + e.Message);
            return 1;
        }

        PluginResponse response;
        try
        {
            response = request.RequestType == "batch"
                ? BatchRunner.RunAsync(request, SubLingoClient.Create()).GetAwaiter().GetResult()
                : ShowWindow(request);
        }
        catch (Exception e)
        {
            response = PluginResponse.Error("SubLingo stopped unexpectedly: " + e.Message);
        }

        response.Save(request.ResponseFilePath);
        return 0;
    }

    private static PluginResponse ShowWindow(PluginRequest request)
    {
        if (request.RequestType != "configure" && request.Paragraphs is null)
        {
            return PluginResponse.Error("This plugin needs Subtitle Edit 5.4 or newer.");
        }

        App.Request = request;
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime([]);
        return App.Response;
    }
}
