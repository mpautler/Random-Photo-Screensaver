#nullable enable
using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;

namespace RPS {
    /// <summary>
    /// The default of every setting on the settings page (config.html), read from the file. The legacy app loaded the
    /// settings page hidden in every mode, so a setting never saved got its page default even in the screensaver.
    /// The page is now only loaded in Config mode; without these defaults such a setting couldn't be read in /s (for
    /// example Delete did nothing when "deleteKey" had never been saved).
    /// Same rules as ApplySettingsToPageScript: checkboxes by id, radio groups by name, other inputs, selects and
    /// textareas by id. Returns [key, value, kind] for <see cref="Config.mergePageDefaults"/>.
    /// </summary>
    public static class PageDefaults {
        static readonly Regex Comment = new Regex(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
        static readonly Regex Input = new Regex(@"<input\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TextArea = new Regex(@"<textarea\b([^>]*)>(.*?)</textarea>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        static readonly Regex Select = new Regex(@"<select\b([^>]*)>(.*?)</select>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        static readonly Regex Option = new Regex(@"<option\b([^>]*)>(.*?)</option>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        static readonly Regex Attribute = new Regex(@"([\w:-]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>/]+)))?", RegexOptions.Compiled);

        public static List<List<object>> FromHtml(string html) {
            var defaults = new List<List<object>>();
            html = Comment.Replace(html, "");
            foreach (Match m in Input.Matches(html)) {
                var a = Attributes(m.Groups[1].Value);
                string type = (Get(a, "type") ?? "text").ToLowerInvariant();
                string? id = Get(a, "id");
                if ((" " + Get(a, "class") + " ").Contains(" noSetting ")) continue; // not a setting (say, the Immich API key box)
                if (type == "radio") {
                    string? name = Get(a, "name");
                    if (!string.IsNullOrEmpty(name) && a.ContainsKey("checked")) {
                        // Several radios of a group marked checked: the browser keeps the last one
                        defaults.RemoveAll(d => (string)d[2] == "radio" && (string)d[0] == name);
                        defaults.Add(new List<object> { name!, Get(a, "value") ?? "on", "radio" });
                    }
                } else if (string.IsNullOrEmpty(id)) {
                    continue;
                } else if (type == "checkbox") {
                    defaults.Add(new List<object> { id!, a.ContainsKey("checked"), "checkbox" });
                } else {
                    defaults.Add(new List<object> { id!, Get(a, "value") ?? "", "input" });
                }
            }
            foreach (Match m in TextArea.Matches(html)) {
                string? id = Get(Attributes(m.Groups[1].Value), "id");
                // Undecoded: mergePageDefaults HTML-decodes textarea text
                if (!string.IsNullOrEmpty(id)) defaults.Add(new List<object> { id!, m.Groups[2].Value, "textarea" });
            }
            foreach (Match m in Select.Matches(html)) {
                string? id = Get(Attributes(m.Groups[1].Value), "id");
                if (string.IsNullOrEmpty(id)) continue;
                string? value = null, first = null;
                foreach (Match o in Option.Matches(m.Groups[2].Value)) {
                    var oa = Attributes(o.Groups[1].Value);
                    string v = Get(oa, "value") ?? WebUtility.HtmlDecode(Regex.Replace(o.Groups[2].Value, "<[^>]*>", "")).Trim();
                    first ??= v;
                    if (oa.ContainsKey("selected")) { value = v; break; }
                }
                defaults.Add(new List<object> { id!, value ?? first ?? "", "select" });
            }
            return defaults;
        }

        static Dictionary<string, string?> Attributes(string text) {
            var a = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in Attribute.Matches(text)) {
                string name = m.Groups[1].Value;
                if (a.ContainsKey(name)) continue;
                string? value = m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Success ? m.Groups[4].Value : null;
                a[name] = value == null ? null : WebUtility.HtmlDecode(value);
            }
            return a;
        }

        static string? Get(Dictionary<string, string?> a, string name) {
            return a.TryGetValue(name, out string? v) ? v : null;
        }
    }
}
