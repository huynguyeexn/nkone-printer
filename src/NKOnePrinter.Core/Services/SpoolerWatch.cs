using System;
using System.Collections.Generic;
using System.Linq;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public enum WatchDecision
    {
        None,
        Restart,
        GiveUp
    }

    /// <summary>Decides when a stopped Spooler is restarted. Holds no Windows calls so that the timing can be tested.</summary>
    public class SpoolerWatchPolicy
    {
        public static readonly TimeSpan Grace = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan AttemptWindow = TimeSpan.FromMinutes(10);
        public const int MaxAttempts = 3;

        private readonly List<DateTime> _attempts = new List<DateTime>();
        private DateTime? _stoppedSince;
        private bool _gaveUp;

        public WatchDecision Decide(DateTime now, bool isRunning, bool leaveAlone)
        {
            if (isRunning || leaveAlone)
            {
                _stoppedSince = null;
                if (isRunning) _gaveUp = false;
                return WatchDecision.None;
            }

            if (_stoppedSince == null) _stoppedSince = now;
            if (_gaveUp || now - _stoppedSince.Value < Grace) return WatchDecision.None;

            _attempts.RemoveAll(t => now - t > AttemptWindow);
            if (_attempts.Count >= MaxAttempts)
            {
                _gaveUp = true;
                return WatchDecision.GiveUp;
            }
            _attempts.Add(now);
            _stoppedSince = now;
            return WatchDecision.Restart;
        }
    }

    /// <summary>Reports a job once when it has had an error, or made no progress, for too long.</summary>
    public class StuckJobTracker
    {
        public static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

        private class Progress
        {
            public string State;
            public DateTime Since;
            public bool Reported;
        }

        private readonly Dictionary<string, Progress> _jobs = new Dictionary<string, Progress>();

        public List<PrintJobInfoModel> Update(DateTime now, IEnumerable<PrintJobInfoModel> jobs)
        {
            var stuck = new List<PrintJobInfoModel>();
            var present = new HashSet<string>();
            var printersSeen = new HashSet<string>();
            foreach (var job in jobs)
            {
                // Jobs behind the first one, and paused jobs, are waiting on purpose.
                if ((job.StatusCode & 1) != 0 || !printersSeen.Add(job.PrinterName)) continue;
                string id = job.PrinterName + "|" + job.JobId;
                present.Add(id);

                string state = job.StatusCode + "|" + job.PagesPrinted + "|" + job.SizeBytes;
                Progress progress;
                if (!_jobs.TryGetValue(id, out progress))
                {
                    _jobs[id] = new Progress { State = state, Since = now };
                }
                else if (progress.State != state)
                {
                    progress.State = state;
                    progress.Since = now;
                }
                else if (!progress.Reported && now - progress.Since >= Limit)
                {
                    progress.Reported = true;
                    stuck.Add(job);
                }
            }
            foreach (string gone in _jobs.Keys.Where(k => !present.Contains(k)).ToList()) _jobs.Remove(gone);
            return stuck;
        }
    }
}
