using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NKOnePrinter.Core.Services
{
    /// <summary>Tells a maker's printer driver from the general ones in Windows, and finds the one made for a printer.</summary>
    public static class PrinterDriverAdvisor
    {
        private static readonly string[] BuiltInNames =
        {
            "Microsoft IPP Class Driver", "Universal Print Class Driver", "Generic / Text Only", "Microsoft enhanced Point and Print compatibility driver",
            "Microsoft Print To PDF", "Microsoft XPS Document Writer", "Remote Desktop Easy Print", "Microsoft Shared Fax Driver", "Microsoft Virtual Print Class Driver"
        };

        public static bool IsBuiltIn(string driver)
        {
            return StartsWithAny(driver, BuiltInNames);
        }

        /// <summary>Prints plain characters only, so pictures and Vietnamese text come out wrong or not at all.</summary>
        public static bool IsTextOnly(string driver)
        {
            return StartsWithAny(driver, "Generic / Text Only");
        }

        /// <summary>The driver Windows 11 prefers since July 2026. It lacks some features of the maker's driver.</summary>
        public static bool IsIppClass(string driver)
        {
            return StartsWithAny(driver, "Microsoft IPP Class Driver", "Universal Print Class Driver");
        }

        /// <summary>A driver that works on the port as it is. An IPP or WSD port accepts only its own kind of driver.</summary>
        public static bool AcceptsAnyDriver(string port)
        {
            return Regex.IsMatch(port ?? string.Empty, @"^(USB\d|LPT\d|IP_|\d+\.\d+\.\d+\.\d+)", RegexOptions.IgnoreCase);
        }

        /// <summary>Finds an installed driver that names the same model, such as "Canon LBP2900" for a printer "LBP2900 Ke toan".</summary>
        public static string FindMakerDriver(string printer, IEnumerable<string> drivers)
        {
            var models = Regex.Matches(printer ?? string.Empty, @"[A-Za-z]*\d{3,}[A-Za-z]*").Cast<Match>().Select(m => m.Value).ToList();
            return drivers.Where(d => !IsBuiltIn(d))
                .FirstOrDefault(d => models.Any(m => Regex.IsMatch(d, @"(?<![A-Za-z0-9])" + Regex.Escape(m) + @"(?![A-Za-z0-9])", RegexOptions.IgnoreCase)));
        }

        private static bool StartsWithAny(string driver, params string[] names)
        {
            return names.Any(n => (driver ?? string.Empty).StartsWith(n, StringComparison.OrdinalIgnoreCase));
        }
    }
}
