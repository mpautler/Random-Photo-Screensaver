// Characterization ("golden master") scenarios.
//
// This file is compiled into TWO programs:
//   * tools/CharacterizationRecorder  (net472, references the ORIGINAL RPS4.exe at commit ed592b2)
//     -> runs every scenario and writes RPS.Tests/Characterization/baseline.json
//   * RPS.Tests                       (net10.0-windows, references the CURRENT RPS 5 project)
//     -> runs every scenario and compares each result with baseline.json
//
// Keep it compatible with both: no implicit usings, no nullable annotations, no APIs missing from net472.
// Format results by hand (not via the app's JSON library) so only the code under test can cause a diff,
// except in scenarios that deliberately exercise the app's JSON serialization.
#nullable disable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;

namespace RPS.Characterization {
    public static class Scenarios {
        public static SortedDictionary<string, string> Run() {
            var results = new SortedDictionary<string, string>(StringComparer.Ordinal);
            void Add(string name, Func<string> scenario) {
                string value;
                try {
                    value = scenario();
                } catch (Exception ex) {
                    value = "EXCEPTION " + ex.GetType().FullName;
                }
                results.Add(name, value ?? "<null>");
            }

            // ---- Utils.stringToList / stringToConcurrentQueue (folder lists, excluded folders) ----
            var listInputs = new Dictionary<string, string> {
                { "null", null }, { "empty", "" }, { "semicolons", "C:\\a;D:\\b" },
                { "double-semicolon", "a;;b" }, { "newlines", "a\r\nb\nc" }, { "spaces", " a ; b " },
                { "trailing", "a;b;" },
            };
            foreach (var kv in listInputs) {
                string input = kv.Value;
                Add("Utils.stringToList/" + kv.Key, () => Join(StringToList(input)));
                Add("Utils.stringToConcurrentQueue/" + kv.Key, () => Join(StringToConcurrentQueue(input).ToArray()));
            }

            // ---- Utils.addTrailingSlash ----
            foreach (string s in new[] { "C:\\x", "C:\\x\\", "C:\\x\\\\", "", "\\\\server\\share" }) {
                Add("Utils.addTrailingSlash/" + Escape(s), () => AddTrailingSlash(s));
            }

            // ---- Utils.HtmlDecode ----
            foreach (string s in new[] { null, "plain", "&amp;&lt;&gt;&quot;", "&#65;&#x42;&#X43;", "&eacute;&euro;&hearts;",
                                         "&bogus;", "a & b", "&#xZZ;", "&amp", "caf&eacute; &amp; cr&egrave;me" }) {
                Add("Utils.HtmlDecode/" + Escape(s ?? "<null>"), () => HtmlDecode(s));
            }

            // ---- Constants.ratioFitIntoBounds / FitIntoBounds (image placement on screen) ----
            var images = new[] { new Size(4000, 3000), new Size(3000, 4000), new Size(800, 600), new Size(1920, 1080), new Size(100, 100), new Size(5000, 500) };
            var boxes = new[] { new Rectangle(0, 0, 1920, 1080), new Rectangle(1920, 0, 1080, 1920), new Rectangle(-800, 0, 800, 600), new Rectangle(0, 0, 3840, 2160) };
            foreach (var img in images) {
                foreach (var box in boxes) {
                    foreach (bool stretch in new[] { false, true }) {
                        foreach (bool cover in new[] { false, true }) {
                            var image = new Rectangle(0, 0, img.Width, img.Height);
                            string key = string.Format(CultureInfo.InvariantCulture, "{0}x{1} in {2} stretch={3} cover={4}",
                                img.Width, img.Height, Rect(box), stretch, cover);
                            Add("Constants.ratioFitIntoBounds/" + key, () => RatioFitIntoBounds(image, box, stretch, cover).ToString("G17", CultureInfo.InvariantCulture));
                            Add("Constants.FitIntoBounds/" + key, () => Rect(FitIntoBounds(image, box, stretch, cover)));
                        }
                    }
                }
            }

            // ---- MetadataTemplate (metadata overlay text) ----
            string nl = Environment.NewLine;
            string metadata = "Make\tCanon" + nl + "Model\tEOS 5D" + nl + "Keywords\tbeach" + nl + "Keywords\tsunset" + nl +
                              "BadLine" + nl + "Too\tMany\tTabs" + nl + "DateTimeOriginal\t2015:07:16 10:00:00" + nl + "FileName\tIMG_0001.JPG";
            Add("MetadataTemplate.getAsString/sample", () => new MetadataTemplate(metadata).getAsString());
            Add("MetadataTemplate.getAsString/null", () => new MetadataTemplate(null).getAsString());
            var templates = new Dictionary<string, string> {
                { "simple", "<#{Make} #><#{Model}#>" },
                { "missing-key", "<#Camera: {Lens}#> after" },
                { "literal-around", "Before <#[{FileName}]#> Middle <#({DateTimeOriginal})#> End" },
                { "duplicate-key", "<#{Keywords}#>,<#{Keywords#}#>" },
                { "spaces-in-key", "<#{File Name}#>" },
                { "case", "<#{MAKE}#>" },
                { "no-groups", "just text" },
            };
            foreach (var kv in templates) {
                string template = kv.Value;
                Add("MetadataTemplate.fillTemplate/" + kv.Key, () => new MetadataTemplate(metadata, template).fillTemplate());
            }
            Add("MetadataTemplate.fillTemplate/empty-metadata", () => new MetadataTemplate("", "<#{Make}#> text").fillTemplate());

            // ---- jsonFolder (folder & effects trees, serialized for the settings UI) ----
            Add("jsonFolder.mergeChildren/serialized", () => {
                var a = new jsonFolder("Root", new List<jsonFolder> { new jsonFolder("Alpha"), new jsonFolder("Beta", true, new List<jsonFolder>()) });
                var b = new jsonFolder("Other", new List<jsonFolder> { new jsonFolder("beta"), new jsonFolder("Gamma") });
                a.mergeChildren(b);
                return JsonConvert.SerializeObject(a);
            });
            Add("jsonFolder.hasChild", () => {
                var a = new jsonFolder("Root", new List<jsonFolder> { new jsonFolder("Alpha") });
                return (a.hasChild("alpha") != null) + "|" + (a.hasChild("Alpha") != null) + "|" + (a.hasChild("missing") != null);
            });
            Add("jsonFolder.getRandomSelected/none", () => (jsonFolder.getRandomSelected(new List<jsonFolder> { new jsonFolder("A") }) == null).ToString());
            Add("jsonFolder.getRandomSelected/only-one", () => jsonFolder.getRandomSelected(new List<jsonFolder> {
                new jsonFolder("A"), new jsonFolder("B", new List<jsonFolder> { new jsonFolder("b1", true, new List<jsonFolder>()) }) }).title);
            Add("jsonFolder.deserialize", () => {
                var f = JsonConvert.DeserializeObject<jsonFolder>("{\"title\":\"X\",\"key\":\"x\",\"selected\":true,\"children\":[{\"title\":\"Y\",\"key\":\"y\",\"children\":[]}]}");
                return f.title + "|" + f.key + "|" + f.selected + "|" + f.children.Count + "|" + f.children[0].title;
            });

            // ---- Settings persisted in SQLite (see SettingsScenarios.cs) ----
            SettingsScenarios.Register(Add);

            return results;
        }

        // Utils and Constants are internal in both versions, so they are invoked via reflection.
        static readonly Assembly App = typeof(jsonFolder).Assembly;

        static object Call(string type, string method, Type[] signature, params object[] args) {
            MethodInfo m = App.GetType("RPS." + type, true).GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, signature, null);
            if (m == null) throw new MissingMethodException("RPS." + type, method);
            try {
                return m.Invoke(null, args);
            } catch (TargetInvocationException ex) {
                throw ex.InnerException;
            }
        }

        static readonly Type[] OneString = { typeof(string) };
        static readonly Type[] FitArgs = { typeof(Rectangle), typeof(Rectangle), typeof(bool), typeof(bool) };

        static List<string> StringToList(string s) => (List<string>)Call("Utils", "stringToList", OneString, s);
        static ConcurrentQueue<string> StringToConcurrentQueue(string s) => (ConcurrentQueue<string>)Call("Utils", "stringToConcurrentQueue", OneString, s);
        static string AddTrailingSlash(string s) => (string)Call("Utils", "addTrailingSlash", OneString, s);
        static string HtmlDecode(string s) => (string)Call("Utils", "HtmlDecode", OneString, s);
        static double RatioFitIntoBounds(Rectangle image, Rectangle box, bool stretch, bool cover) => (double)Call("Constants", "ratioFitIntoBounds", FitArgs, image, box, stretch, cover);
        static Rectangle FitIntoBounds(Rectangle image, Rectangle box, bool stretch, bool cover) => (Rectangle)Call("Constants", "FitIntoBounds", FitArgs, image, box, stretch, cover);

        static string Join(IEnumerable<string> items) => "[" + string.Join("|", items.Select(i => "<" + i + ">")) + "]";

        static string Rect(Rectangle r) => string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", r.X, r.Y, r.Width, r.Height);

        static string Escape(string s) => s.Replace("\r", "\\r").Replace("\n", "\\n");
    }
}
