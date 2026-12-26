using System;
using System.Threading;
using System.Threading.Tasks;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Runs Windows calls that can hang for a minute when another PC does not answer. Each call gets a thread of its own, because
    /// a few dozen of them would otherwise use up the thread pool and hold back everything else the app does.
    /// </summary>
    public static class SlowCall
    {
        /// <summary>
        /// Gives <paramref name="late"/> when the call takes longer than allowed. Windows offers no way to stop such a call, so it
        /// ends by itself later and its answer is dropped.
        /// </summary>
        public static async Task<T> RunAsync<T>(Func<T> call, int timeoutMs, T late, CancellationToken cancel = default(CancellationToken))
        {
            var work = Task.Factory.StartNew(call, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            using (var stopTimer = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                var finished = await Task.WhenAny(work, Task.Delay(timeoutMs, stopTimer.Token)).ConfigureAwait(false);
                if (finished == work)
                {
                    stopTimer.Cancel();
                    return await work.ConfigureAwait(false);
                }
            }
            work.IgnoreError();
            cancel.ThrowIfCancellationRequested();
            return late;
        }

        /// <summary>For work that nobody waits for any more. Without this, its error is reported later as one that the app missed.</summary>
        public static void IgnoreError(this Task task)
        {
            task.ContinueWith(t => { var seen = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
