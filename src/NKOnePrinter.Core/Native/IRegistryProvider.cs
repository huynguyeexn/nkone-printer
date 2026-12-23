using Microsoft.Win32;
using NKOnePrinter.Core.Services;

namespace NKOnePrinter.Core.Native
{
    public interface IRegistryProvider
    {
        bool KeyExists(string hklmSubKeyPath);
        object GetValue(string hklmSubKeyPath, string valueName);
        void SetStringValue(string hklmSubKeyPath, string valueName, string value);
        void SetDwordValue(string hklmSubKeyPath, string valueName, int value);
        void EnsureKey(string hklmSubKeyPath);
        void DeleteValueIfExists(string hklmSubKeyPath, string valueName);
    }

    public class WindowsRegistryProvider : IRegistryProvider
    {
        private static RegistryKey OpenBase64()
        {
            return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        }

        public bool KeyExists(string hklmSubKeyPath)
        {
            using (var baseKey = OpenBase64())
            using (var subKey = baseKey.OpenSubKey(hklmSubKeyPath, false))
            {
                return subKey != null;
            }
        }

        public object GetValue(string hklmSubKeyPath, string valueName)
        {
            using (var baseKey = OpenBase64())
            using (var subKey = baseKey.OpenSubKey(hklmSubKeyPath, false))
            {
                return subKey == null ? null : subKey.GetValue(valueName, null);
            }
        }

        public void EnsureKey(string hklmSubKeyPath)
        {
            using (var baseKey = OpenBase64())
            using (baseKey.CreateSubKey(hklmSubKeyPath))
            {
            }
        }

        public void SetStringValue(string hklmSubKeyPath, string valueName, string value)
        {
            AppLogBus.Emit("REG-SET", string.Format("HKLM\\{0} [{1}] = \"{2}\"", hklmSubKeyPath, valueName, value));
            using (var baseKey = OpenBase64())
            using (var subKey = baseKey.CreateSubKey(hklmSubKeyPath))
            {
                if (subKey != null)
                {
                    subKey.SetValue(valueName, value, RegistryValueKind.String);
                }
            }
        }

        public void SetDwordValue(string hklmSubKeyPath, string valueName, int value)
        {
            AppLogBus.Emit("REG-SET", string.Format("HKLM\\{0} [{1}] = DWORD({2})", hklmSubKeyPath, valueName, value));
            using (var baseKey = OpenBase64())
            using (var subKey = baseKey.CreateSubKey(hklmSubKeyPath))
            {
                if (subKey != null)
                {
                    subKey.SetValue(valueName, value, RegistryValueKind.DWord);
                }
            }
        }

        public void DeleteValueIfExists(string hklmSubKeyPath, string valueName)
        {
            using (var baseKey = OpenBase64())
            using (var subKey = baseKey.OpenSubKey(hklmSubKeyPath, true))
            {
                if (subKey != null && subKey.GetValue(valueName) != null)
                {
                    AppLogBus.Emit("REG-DEL", string.Format("HKLM\\{0} [{1}]", hklmSubKeyPath, valueName));
                    subKey.DeleteValue(valueName, false);
                }
            }
        }
    }
}
