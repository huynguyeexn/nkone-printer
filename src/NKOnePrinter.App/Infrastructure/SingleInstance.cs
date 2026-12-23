using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NKOnePrinter.App.Infrastructure
{
    /// <summary>
    /// Allows one window per Windows session. A second start hands its file to the first one, which may be in the tray.
    /// </summary>
    public sealed class SingleInstance : IDisposable
    {
        private readonly string _name = "NKOnePrinterDoctor_" + Process.GetCurrentProcess().SessionId;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private Mutex _mutex;

        /// <summary>Returns false when another instance runs and has taken over the request.</summary>
        public bool TryStart(string connectionFile, bool startInTray)
        {
            bool created;
            _mutex = new Mutex(true, @"Local\" + _name, out created);
            if (created) return true;
            if (startInTray) return false;
            try
            {
                using (var pipe = new NamedPipeClientStream(".", _name, PipeDirection.Out))
                {
                    pipe.Connect(10000);
                    byte[] data = Encoding.UTF8.GetBytes(connectionFile ?? string.Empty);
                    pipe.Write(data, 0, data.Length);
                }
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is TimeoutException || ex is UnauthorizedAccessException)
            {
                // The other instance is closing or does not answer. A second window is better than none.
                return true;
            }
        }

        public void Listen(Action<string> onRequest)
        {
            Task.Run(() =>
            {
                while (!_stop.IsCancellationRequested)
                {
                    try
                    {
                        using (var pipe = new NamedPipeServerStream(_name, PipeDirection.In, 1))
                        {
                            pipe.WaitForConnection();
                            using (var reader = new StreamReader(pipe, Encoding.UTF8)) onRequest(reader.ReadToEnd());
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        Thread.Sleep(1000);
                    }
                }
            });
        }

        public void Dispose()
        {
            _stop.Cancel();
            if (_mutex != null) _mutex.Dispose();
        }
    }
}
