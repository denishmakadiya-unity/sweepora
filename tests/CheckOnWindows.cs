using System;
using CDriveCleaner;

// Runs the app's own self-check without its window. Ends with 1 if a check fails.
static class CheckOnWindows
{
    [STAThread]
    static int Main()
    {
        int bad = 0;
        foreach (var r in SelfCheck.Run(() => false)) { Console.WriteLine((r.Ok ? "Passed  " : "FAILED  ") + r.Name + (r.Ok ? "" : "  (" + r.Note + ")")); if (!r.Ok) bad++; }
        return bad == 0 ? 0 : 1;
    }
}
