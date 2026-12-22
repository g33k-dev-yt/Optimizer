using System;
using System.IO;
using System.Text;

namespace Optimizer
{
    /// <summary>Opt-in diagnostics: set environment variable OPTIMIZER_DEBUG=1 to trace to %TEMP%\optimizer-debug.log.</summary>
    public static class Diag
    {
        static readonly bool enabled = Environment.GetEnvironmentVariable("OPTIMIZER_DEBUG") == "1";
        static readonly object gate = new object();

        public static bool Enabled { get { return enabled; } }

        public static void Log(string message)
        {
            if (!enabled) return;
            try
            {
                lock (gate)
                {
                    string path = Path.Combine(Path.GetTempPath(), "optimizer-debug.log");
                    File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
