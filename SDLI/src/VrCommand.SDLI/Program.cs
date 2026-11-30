using System;
using VrCommand.SDLI.Config;
using VrCommand.SDLI.Util;

namespace VrCommand.SDLI
{
    public static class Program
    {
        public static int Main(string[] args)
        {
            var opt = Options.Parse(args, out string error);
            if (error != null) { Console.Error.WriteLine(error); Console.Error.WriteLine(Options.Usage); return 2; }
            if (opt.Help) { Console.WriteLine(Options.Usage); return 0; }

            AppConfig.Load(opt.ConfigPath);
            try
            {
                using var app = new App(opt);
                return app.Run();
            }
            catch (DllNotFoundException e) when (e.Message.Contains("cimgui"))
            {
                Log.Error("libcimgui.so yüklenemedi. ARM64'te önce SDLI/scripts/build-cimgui.sh çalıştırın. (" + e.Message + ")");
                return 1;
            }
            catch (Exception e)
            {
                Log.Error(e.ToString());
                return 1;
            }
        }
    }
}
