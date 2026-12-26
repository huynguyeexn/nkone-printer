using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NKOnePrinter.Core.Services;
using Xunit;

namespace NKOnePrinter.Tests
{
    /// <summary>Slow Windows calls must hold up neither the window nor the rest of the app.</summary>
    public class ResponsivenessTests
    {
        private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);

        [Fact]
        public async Task SlowCall_GivesTheAnswer_WhenItComesInTime()
        {
            Assert.Equal("ok", await SlowCall.RunAsync(() => "ok", 5000, "late"));
        }

        [Fact]
        public async Task SlowCall_StopsWaiting_WhenWindowsDoesNotAnswer()
        {
            using (var answer = new ManualResetEventSlim())
            {
                var clock = Stopwatch.StartNew();
                Assert.Equal("late", await SlowCall.RunAsync(() => { answer.Wait(); return "ok"; }, 200, "late"));
                Assert.True(clock.Elapsed < Soon);
                answer.Set();
            }
        }

        [Fact]
        public async Task SlowCall_StopsWaiting_WhenThePersonStopsIt()
        {
            using (var answer = new ManualResetEventSlim())
            using (var stop = new CancellationTokenSource(200))
            {
                var clock = Stopwatch.StartNew();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SlowCall.RunAsync(() => { answer.Wait(); return "ok"; }, 60000, "late", stop.Token));
                Assert.True(clock.Elapsed < Soon);
                answer.Set();
            }
        }

        [Fact]
        public async Task SlowCall_PassesTheErrorOn()
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => SlowCall.RunAsync<string>(() => { throw new InvalidOperationException(); }, 5000, "late"));
        }

        [Fact]
        public async Task SlowCalls_LeaveTheThreadPoolFree()
        {
            using (var answer = new ManualResetEventSlim())
            {
                var calls = Enumerable.Range(0, 60).Select(i => SlowCall.RunAsync(() => { answer.Wait(); return true; }, 60000, false)).ToList();
                var clock = Stopwatch.StartNew();
                await Task.Run(() => { });
                Assert.True(clock.Elapsed < Soon, "Other work waited " + clock.Elapsed);
                answer.Set();
                Assert.All(await Task.WhenAll(calls), Assert.True);
            }
        }

        [Fact]
        public async Task FailedProbes_AreNotReportedAsMissedErrors()
        {
            int missed = 0;
            EventHandler<UnobservedTaskExceptionEventArgs> count = (s, e) =>
            {
                // Other tests run at the same time, so only errors of a connection count.
                if (e.Exception.Flatten().InnerExceptions.Any(x => x is System.Net.Sockets.SocketException || x is ObjectDisposedException || x is NullReferenceException))
                    Interlocked.Increment(ref missed);
            };
            TaskScheduler.UnobservedTaskException += count;
            try
            {
                // Port 1 of this PC refuses, and the second address is reserved for examples, so nobody answers there.
                await Task.WhenAll(Enumerable.Range(0, 20).SelectMany(i => new[]
                {
                    LanDiscoveryService.ProbeTcpAsync("127.0.0.1", 1, 300),
                    LanDiscoveryService.ProbeTcpAsync("192.0.2.1", 445, 300)
                }));
                for (int i = 0; i < 5; i++)
                {
                    await Task.Delay(200);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= count;
            }
            Assert.Equal(0, missed);
        }

        [Fact]
        public async Task Scan_EndsSoon_WhenStopped()
        {
            using (var stop = new CancellationTokenSource())
            {
                stop.Cancel();
                var clock = Stopwatch.StartNew();
                Assert.Empty(await new LanDiscoveryService().ScanSubnetAsync("192.0.2", null, null, stop.Token));
                Assert.True(clock.Elapsed < Soon);
            }
        }

        [Fact]
        public void LoginTest_SaysThatTheHostIsOff_WithoutAskingWindows()
        {
            var clock = Stopwatch.StartNew();
            var res = new CredentialService().TestReachableSmbLogin(@"\\192.0.2.1", "guest", string.Empty);
            Assert.False(res.Success);
            Assert.Equal(53, res.Win32ErrorCode);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10));
        }

        [Fact]
        public void ComparePort_RunsNoCommandOnExit_WhenItWasNeverOpened()
        {
            var commands = new List<string>();
            Action<string> record = line => { lock (commands) commands.Add(line); };
            AppLogBus.LogEmitted += record;
            try
            {
                new P2PTraceHostService(null, null, null).Dispose();
            }
            finally
            {
                AppLogBus.LogEmitted -= record;
            }
            Assert.DoesNotContain(commands, c => c.Contains("NKOnePrinterDoctor_P2P"));
        }

        [Fact]
        public void ViewModels_DoNotRunSlowCallsOnTheUiThread()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (!File.Exists(Path.Combine(dir.FullName, "NKOnePrinter.sln"))) dir = dir.Parent;

            // These wait for the print service or another PC. They belong inside "() => ..." of RunExclusiveAsync, ReadAsync or Task.Run.
            var slow = new Regex(@"_(spoolerService|printerProvision|wsdService|p2pHost|machineStatus)\.(Restart|Reset|Cancel|List|Add|Migrate|Detect|Start|Get|Read|Count)\w*\("
                + @"|_backupService\.(Create|Restore)\w*\(|_registryAudit\.\w+\(|_healthService\.(?!\w*Async)\w+\(|\.Test\w*SmbLogin\(|(?<!OperationResult )AddSharedPrinter\(");
            foreach (string file in Directory.GetFiles(Path.Combine(dir.FullName, "src", "NKOnePrinter.App", "ViewModels"), "*.cs"))
            {
                int blockLambda = 0;
                bool isHelper = false;
                foreach (string line in File.ReadAllLines(file))
                {
                    // A helper made of slow calls. Its callers are checked instead.
                    if (Regex.IsMatch(line, @"^        \S")) isHelper = line.Contains("private OperationResult AddSharedPrinter(") || (isHelper && line.Trim() == "{");

                    // Inside "() =>" followed by a block of its own.
                    if (blockLambda == 0 && Regex.IsMatch(line, @"\(\) =>\s*$")) blockLambda = line.Length - line.TrimStart().Length + 1;
                    else if (blockLambda > 0 && line.StartsWith(new string(' ', blockLambda - 1) + "}")) blockLambda = 0;

                    var call = slow.Match(line);
                    if (!call.Success || blockLambda > 0 || isHelper) continue;
                    Assert.True(line.Substring(0, call.Index).Contains("() =>"), Path.GetFileName(file) + " may hold up the window: " + line.Trim());
                }
            }
        }
    }
}
