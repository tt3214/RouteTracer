using System;
using RouteTracer.UI;
using WUH.Shared;

namespace RouteTracer
{
    internal static class Program
    {
        [STAThread]
        private static void Main() => UtilityForm.RunApp("Route Tracer", () => new MainForm());
    }
}
