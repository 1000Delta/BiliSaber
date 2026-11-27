using System.Diagnostics;

namespace BiliSaber.Core;
internal static class RuntimeClock
{
    private static readonly Stopwatch Clock=Stopwatch.StartNew();
    internal static long Milliseconds=>Clock.ElapsedMilliseconds;
}
