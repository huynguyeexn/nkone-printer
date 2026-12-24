using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace NKOnePrinter.Tests
{
    /// <summary>
    /// Shift-Left Design System, UI/UX, and Architecture Lint Guardrails.
    /// Automatically fails CI and local builds if UI/UX regressions are introduced.
    /// </summary>
    public class UiDesignSystemLintTests
    {
        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "NKOnePrinter.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate NKOnePrinter.sln from " + AppDomain.CurrentDomain.BaseDirectory);
        }

        private static string AppDir { get { return Path.Combine(FindRepoRoot(), "src", "NKOnePrinter.App"); } }

        /// <summary>The main window and its pages.</summary>
        private static List<string> ScreenFiles()
        {
            var files = Directory.GetFiles(Path.Combine(AppDir, "Views"), "*.xaml").ToList();
            Assert.NotEmpty(files);
            files.Add(Path.Combine(AppDir, "MainWindow.xaml"));
            return files;
        }

        private static string AllScreens() { return string.Concat(ScreenFiles().Select(File.ReadAllText)); }

        private static bool HasStyle(XElement e, string key)
        {
            return ((string)e.Attribute("Style") ?? string.Empty) == "{StaticResource " + key + "}";
        }

        [Fact]
        public void Tables_AreOnlyForReading()
        {
            foreach (string file in ScreenFiles())
            {
                Assert.DoesNotContain(XDocument.Load(file).Descendants(),
                    e => e.Name.LocalName == "DataGrid" && (e.Attribute("SelectedItem") != null || e.Descendants().Any(d => d.Name.LocalName == "Button")));
            }
        }

        [Fact]
        public void EachTab_HasAtMostOnePrimaryButtonAtATime()
        {
            foreach (string file in ScreenFiles())
            {
                foreach (var tab in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "TabItem"))
                {
                    // Buttons under a Visibility binding stand in for each other.
                    int always = tab.Descendants().Count(e => e.Name.LocalName == "Button" && HasStyle(e, "PrimaryButton")
                        && !e.AncestorsAndSelf().TakeWhile(a => a != tab).Any(a => a.Attribute("Visibility") != null));
                    Assert.True(always <= 1, Path.GetFileName(file) + ", tab " + (string)tab.Attribute("Header") + " shows " + always + " primary buttons.");
                }
            }
        }

        [Fact]
        public void Texts_MustNotPointToTheOldNumberedPages()
        {
            var old = new Regex(@"mục \d|Rollback ở|Host Auto-Setup ở");
            foreach (string file in Directory.GetFiles(Path.Combine(FindRepoRoot(), "src"), "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".xaml") || f.EndsWith(".cs")))
            {
                Assert.False(old.IsMatch(File.ReadAllText(file)), Path.GetFileName(file) + " mentions a page by its old number.");
            }
        }

        [Fact]
        public void Views_MustNotContainHardcodedHexColors_UseDesignTokensInstead()
        {
            string root = FindRepoRoot();
            string appDir = Path.Combine(root, "src", "NKOnePrinter.App");
            var hexRegex = new Regex(@"#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})\b", RegexOptions.Compiled);

            var xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith("DesignTokens.xaml", StringComparison.OrdinalIgnoreCase))
                .ToList();

            Assert.NotEmpty(xamlFiles);

            foreach (string file in xamlFiles)
            {
                string content = File.ReadAllText(file);
                var matches = hexRegex.Matches(content);
                Assert.True(
                    matches.Count == 0,
                    string.Format("Hardcoded hex color(s) found in {0}: {1}. Use {{StaticResource ...}} from Themes/DesignTokens.xaml instead.",
                        Path.GetFileName(file),
                        string.Join(", ", matches.Cast<Match>().Select(m => m.Value).Distinct())));
            }
        }

        [Fact]
        public void DangerButton_MustUseDangerHoverBrush_NotPrimaryHover()
        {
            string root = FindRepoRoot();
            string appXaml = File.ReadAllText(Path.Combine(root, "src", "NKOnePrinter.App", "App.xaml"));
            var doc = XDocument.Parse(appXaml);

            var dangerStyle = doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "Style" &&
                                     e.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == "DangerButton"));

            Assert.NotNull(dangerStyle);
            string styleXml = dangerStyle.ToString();
            Assert.Contains("DangerHoverBrush", styleXml);
            Assert.DoesNotContain("PrimaryHoverBrush", styleXml);
        }

        [Fact]
        public void MainWindow_AllCommandBindings_MustExistInMainViewModel()
        {
            string root = FindRepoRoot();
            string xaml = AllScreens();
            string vm = string.Concat(Directory.GetFiles(Path.Combine(root, "src", "NKOnePrinter.App", "ViewModels"), "*.cs").Select(File.ReadAllText));

            var vmProps = new HashSet<string>(
                Regex.Matches(vm, @"public\s+[\w<>\.\?]+\s+(\w+)\s*\{")
                    .Cast<Match>().Select(m => m.Groups[1].Value));

            var boundCommands = Regex.Matches(xaml, @"Command=""\{Binding\s+(?:DataContext\.)?(?:HostRole\.|ClientRole\.)?(\w+)")
                .Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();

            Assert.NotEmpty(boundCommands);
            foreach (string cmd in boundCommands)
            {
                Assert.True(vmProps.Contains(cmd), "A screen binds Command '" + cmd + "' which does not exist in the view models");
            }
        }

        [Fact]
        public void MainWindow_MustFitStandard1366x768OfficeLaptop()
        {
            string root = FindRepoRoot();
            string xaml = File.ReadAllText(Path.Combine(root, "src", "NKOnePrinter.App", "MainWindow.xaml"));
            var doc = XDocument.Parse(xaml);
            var win = doc.Root;

            Assert.NotNull(win);
            double height = double.Parse(win.Attribute("Height").Value);
            double width = double.Parse(win.Attribute("Width").Value);

            Assert.True(height <= 720, "MainWindow Height (" + height + ") exceeds 720px usable height on 1366x768 laptops.");
            Assert.True(width <= 1200, "MainWindow Width (" + width + ") exceeds 1200px recommended width for 1366x768 laptops.");
        }

        [Fact]
        public void MainWindow_MustBindIsBusy_AndSupportEnterKeyShortcuts()
        {
            string xaml = AllScreens();

            Assert.Contains("{Binding IsBusy", xaml);
            Assert.Contains("Key=\"Return\"", xaml);
            Assert.Contains("ToggleLogPanelCommand", xaml);
        }

        [Fact]
        public void CoreProject_MustRemainZeroExternalRuntimeNuGet_ForTrueSingleFile()
        {
            string root = FindRepoRoot();
            string coreCsproj = File.ReadAllText(Path.Combine(root, "src", "NKOnePrinter.Core", "NKOnePrinter.Core.csproj"));
            var doc = XDocument.Parse(coreCsproj);

            var runtimePackages = doc.Descendants("PackageReference")
                .Where(p => p.Attribute("PrivateAssets") == null ||
                            !p.Attribute("PrivateAssets").Value.Equals("all", StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Attribute("Include") != null ? p.Attribute("Include").Value : "")
                .ToList();

            Assert.True(runtimePackages.Count == 0,
                "NKOnePrinter.Core.csproj introduced runtime NuGet package(s): " + string.Join(", ", runtimePackages) +
                ". Keep zero runtime NuGet dependencies to preserve True Single-File .exe.");
        }

        [Fact]
        public void MainWindow_EveryControl_MustDescribeItselfOnHover()
        {
            var kinds = new HashSet<string> { "Button", "RadioButton", "CheckBox", "TextBox", "ComboBox", "PasswordBox", "DatePicker" };
            var missing = ScreenFiles().SelectMany(f => XDocument.Load(f, LoadOptions.SetLineInfo).Descendants())
                .Where(e => kinds.Contains(e.Name.LocalName) && string.IsNullOrWhiteSpace((string)e.Attribute("ToolTip")))
                .Select(e => e.Name.LocalName + " at line " + ((System.Xml.IXmlLineInfo)e).LineNumber)
                .ToList();

            Assert.True(missing.Count == 0, "Controls without a ToolTip description: " + string.Join(", ", missing));
        }

        [Fact]
        public void App_MustNotHardcodeItsVersion()
        {
            string appDir = Path.Combine(FindRepoRoot(), "src", "NKOnePrinter.App");
            var version = new Regex(@"Printer Doctor v\d");
            foreach (string file in Directory.GetFiles(appDir, "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".xaml") || f.EndsWith(".cs")))
            {
                Assert.False(version.IsMatch(File.ReadAllText(file)), Path.GetFileName(file) + " hardcodes a version. Use UpdateService.DisplayVersion.");
            }
        }

        [Fact]
        public void AppManifest_MustRequireAdministrator()
        {
            string root = FindRepoRoot();
            string manifest = File.ReadAllText(Path.Combine(root, "src", "NKOnePrinter.App", "app.manifest"));
            Assert.Contains("level=\"requireAdministrator\"", manifest);
        }
    }
}
