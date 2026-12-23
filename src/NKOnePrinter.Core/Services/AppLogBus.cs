using System;

namespace NKOnePrinter.Core.Services
{
    public static class AppLogBus
    {
        public static event Action<string> LogEmitted;
        public static event Action<string> ActiveCommandChanged;

        public static void Emit(string category, string message)
        {
            var handler = LogEmitted;
            if (handler != null)
            {
                string line = string.Format("[{0:HH:mm:ss}] [{1}] {2}", DateTime.Now, category, message);
                handler(line);
            }
        }

        public static void SetActiveCommand(string commandText)
        {
            var handler = ActiveCommandChanged;
            if (handler != null)
            {
                handler(commandText ?? string.Empty);
            }
        }
    }
}
