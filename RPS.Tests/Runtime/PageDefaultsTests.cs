using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using RPS;
using Xunit;

namespace RPS.Tests.Runtime {
    /// <summary>Settings never saved get config.html's defaults in every mode, as when the legacy app loaded the page hidden.</summary>
    public class PageDefaultsTests {
        [Fact]
        public void Reads_inputs_radios_selects_and_textareas() {
            string html = @"<!-- <input type=""checkbox"" id=""commented"" checked/> -->
<input type=""checkbox"" id=""on"" checked/> <input type='checkbox' id='off'/>
<input type=""text"" id=""name"" value=""a &amp; b""/> <input id=""bare""/>
<input type=""radio"" name=""order"" value=""0"" checked/> <input type=""radio"" name=""order"" value=""1"" checked/>
<select id=""empty""></select>
<select id=""pick""><option value=""x"">X</option><option value=""y"" selected>Y</option></select>
<select id=""first""><option>One</option><option>Two</option></select>
<textarea id=""text"">line &lt;1&gt;</textarea>";
            var d = PageDefaults.FromHtml(html).ToDictionary(x => (string)x[0], x => x[1]);
            Assert.False(d.ContainsKey("commented"));
            Assert.Equal(true, d["on"]);
            Assert.Equal(false, d["off"]);
            Assert.Equal("a & b", d["name"]);
            Assert.Equal("", d["bare"]);
            Assert.Equal("1", d["order"]);
            Assert.Equal("y", d["pick"]);
            Assert.Equal("One", d["first"]);
            Assert.Equal("", d["empty"]);
            Assert.Equal("line &lt;1&gt;", d["text"]);
        }

        [Fact]
        public void Settings_page_defaults_fill_in_settings_never_saved() {
            string page = Path.Combine(RepoRoot(), "RPS 5", "data", "config.html");
            var defaults = PageDefaults.FromHtml(File.ReadAllText(page, Encoding.Latin1));
            var settings = new Dictionary<string, object> { { "deleteKey", "0" } };
            typeof(Config).GetMethod("mergePageDefaults", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object?[] { settings, JsonConvert.SerializeObject(defaults) });
            Assert.Equal("0", settings["deleteKey"]); // a saved setting is kept
            Assert.Equal(true, settings["deleteKeyConfirmation"]);
            Assert.Equal("1000", settings["rememberLast"]);
            Assert.Equal(false, settings["randomEveryPhotoOnce"]);
            Assert.Equal("", settings["quickFilterYears"]);
            Assert.Equal("folderTaken", settings["sortBy"]);
            // A radio group with several options marked checked: the last one, as the browser shows it
            Assert.Equal("never", settings["wallpaperChange"]);
            Assert.Equal(defaults.Count, defaults.Select(x => (string)x[0]).Distinct().Count());
            Assert.True(defaults.Count > 80, "settings found on the page: " + defaults.Count);
        }

        static string RepoRoot() {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RPS 5", "data", "config.html"))) dir = dir.Parent;
            return dir?.FullName ?? throw new DirectoryNotFoundException("repository root");
        }
    }
}
