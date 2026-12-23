using System;
using System.IO;
using System.Text;

namespace NKOnePrinter.Core.Services
{
    /// <summary>
    /// Per-machine state. The exe may run from a USB stick, so this is a fixed folder. It is under Program Files, not
    /// ProgramData, because the app acts on it with admin rights and only administrators may write there.
    /// </summary>
    public class AppDataStore
    {
        private readonly string _root;

        public AppDataStore(string root = null)
        {
            _root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NKOnePrinterDoctor", "data");
        }

        public string PathOf(string fileName)
        {
            return Path.Combine(_root, fileName);
        }

        public T Load<T>(string fileName) where T : class, new()
        {
            try
            {
                string path = PathOf(fileName);
                return File.Exists(path) ? SimpleJson.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)) ?? new T() : new T();
            }
            catch
            {
                return new T();
            }
        }

        public void Save(string fileName, object value)
        {
            Directory.CreateDirectory(_root);
            File.WriteAllText(PathOf(fileName), SimpleJson.Serialize(value, true), Encoding.UTF8);
        }

        public void Delete(string fileName)
        {
            string path = PathOf(fileName);
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
