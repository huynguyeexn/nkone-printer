using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NKOnePrinter.Core.Models;

namespace NKOnePrinter.Core.Services
{
    public class InfParser
    {
        public InfParseResult ParseFile(string infPath)
        {
            var result = new InfParseResult { InfPath = infPath };
            if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
            {
                result.Success = false;
                result.ErrorMessage = "File .inf không tồn tại.";
                return result;
            }

            try
            {
                string content = ReadInfContentWithAutoEncoding(infPath);
                return ParseContent(content, infPath);
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = "Lỗi đọc file .inf: " + ex.Message;
                return result;
            }
        }

        public InfParseResult ParseContent(string content, string infPath = "")
        {
            var result = new InfParseResult { InfPath = infPath, Success = true };
            var sections = ParseSections(content ?? string.Empty);

            // 1. Parse [Strings] (and localized [Strings.*] fallback)
            var stringsMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in sections)
            {
                if (kv.Key.Equals("Strings", StringComparison.OrdinalIgnoreCase) ||
                    kv.Key.StartsWith("Strings.", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string line in kv.Value)
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim();
                        string val = Unquote(line.Substring(eq + 1).Trim());
                        if (!stringsMap.ContainsKey(key))
                        {
                            stringsMap[key] = val;
                        }
                    }
                }
            }

            // 2. Parse [Manufacturer] to discover model section names & target architectures
            var modelSectionSpecs = new List<Tuple<string, string, string>>(); // (sectionName, arch, manufacturer)
            List<string> mfgLines;
            if (sections.TryGetValue("Manufacturer", out mfgLines))
            {
                foreach (string line in mfgLines)
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;

                    string mfgRaw = Unquote(line.Substring(0, eq).Trim());
                    string mfgName = ResolveStrings(mfgRaw, stringsMap);
                    string rhs = line.Substring(eq + 1).Trim();
                    string[] parts = rhs.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                        .Select(p => p.Trim()).ToArray();
                    if (parts.Length == 0) continue;

                    string baseSection = parts[0];
                    if (parts.Length == 1)
                    {
                        modelSectionSpecs.Add(Tuple.Create(baseSection, "Any", mfgName));
                    }
                    else
                    {
                        for (int i = 1; i < parts.Length; i++)
                        {
                            string suffix = parts[i];
                            string decorated = baseSection + "." + suffix;
                            string arch = InferArchitecture(suffix);
                            modelSectionSpecs.Add(Tuple.Create(decorated, arch, mfgName));
                        }
                        // Also check undecorated baseSection in case INF puts models there
                        modelSectionSpecs.Add(Tuple.Create(baseSection, "Any", mfgName));
                    }
                }
            }

            // 3. Extract models from discovered model sections
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var spec in modelSectionSpecs)
            {
                List<string> modelLines;
                if (!sections.TryGetValue(spec.Item1, out modelLines))
                    continue;

                foreach (string line in modelLines)
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string rawModel = Unquote(line.Substring(0, eq).Trim());
                    string resolvedModel = ResolveStrings(rawModel, stringsMap).Trim();
                    if (string.IsNullOrEmpty(resolvedModel)) continue;

                    string dedupeKey = resolvedModel + "|" + spec.Item2;
                    if (seen.Add(dedupeKey))
                    {
                        result.Models.Add(new InfDriverModelEntry
                        {
                            ModelName = resolvedModel,
                            Architecture = spec.Item2,
                            Manufacturer = spec.Item3
                        });
                    }
                }
            }

            if (result.Models.Count == 0)
            {
                result.Success = false;
                result.ErrorMessage = "Không tìm thấy danh sách Model máy in nào trong file .inf này.";
            }

            return result;
        }

        private static string ReadInfContentWithAutoEncoding(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            return Encoding.Default.GetString(bytes);
        }

        private static Dictionary<string, List<string>> ParseSections(string content)
        {
            var dict = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string currentSection = null;

            using (var reader = new StringReader(content))
            {
                string rawLine;
                while ((rawLine = reader.ReadLine()) != null)
                {
                    string line = StripComment(rawLine).Trim();
                    if (string.IsNullOrEmpty(line)) continue;

                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        currentSection = line.Substring(1, line.Length - 2).Trim();
                        if (!dict.ContainsKey(currentSection))
                        {
                            dict[currentSection] = new List<string>();
                        }
                    }
                    else if (currentSection != null)
                    {
                        dict[currentSection].Add(line);
                    }
                }
            }

            return dict;
        }

        private static string StripComment(string line)
        {
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') inQuotes = !inQuotes;
                else if (c == ';' && !inQuotes) return line.Substring(0, i);
            }
            return line;
        }

        private static string Unquote(string value)
        {
            if (value.Length >= 2 && value.StartsWith("\"") && value.EndsWith("\""))
                return value.Substring(1, value.Length - 2);
            return value;
        }

        private static string ResolveStrings(string input, Dictionary<string, string> stringsMap)
        {
            if (string.IsNullOrEmpty(input) || input.IndexOf('%') < 0)
                return input;

            var sb = new StringBuilder();
            int idx = 0;
            while (idx < input.Length)
            {
                int start = input.IndexOf('%', idx);
                if (start < 0)
                {
                    sb.Append(input.Substring(idx));
                    break;
                }
                sb.Append(input.Substring(idx, start - idx));
                int end = input.IndexOf('%', start + 1);
                if (end < 0)
                {
                    sb.Append(input.Substring(start));
                    break;
                }
                string token = input.Substring(start + 1, end - start - 1);
                string replacement;
                if (stringsMap.TryGetValue(token, out replacement))
                    sb.Append(replacement);
                else
                    sb.Append(input.Substring(start, end - start + 1));

                idx = end + 1;
            }
            return sb.ToString();
        }

        private static string InferArchitecture(string suffix)
        {
            if (suffix.IndexOf("amd64", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Windows x64";
            if (suffix.IndexOf("x86", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Windows NT x86";
            if (suffix.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Windows ARM64";
            return suffix;
        }
    }
}
