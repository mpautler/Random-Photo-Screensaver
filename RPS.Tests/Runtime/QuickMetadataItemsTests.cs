using System.Text.RegularExpressions;
using RPS;

namespace RPS.Tests.Runtime;

/// <summary>The quick metadata line built from the items ticked on the Metadata tab.</summary>
public class QuickMetadataItemsTests
{
    /// <summary>Metadata as ExifTool returns it (-s -t, dates "yyyy.MM.dd HH:mm:ss"), parsed like the slideshow does.</summary>
    static Dictionary<string, string> Meta(params string[] lines) =>
        new MetadataTemplate(string.Join(Environment.NewLine, lines)).metadata;

    // A real Canon photo's tags (values as stored in meta.sqlite)
    static readonly string[] Canon = {
        "FileSize\t2.0 MB", "Make\tCanon", "Model\tCanon EOS Rebel T7", "Artist\t", "Copyright\t",
        "ExposureTime\t1/160", "FNumber\t13.0", "ISO\t3200", "DateTimeOriginal\t2000.01.01 01:07:44", "CreateDate\t2000.01.01 01:07:44",
        "Flash\tOff, Did not fire", "FocalLength\t24.0 mm", "ExposureCompensation\t0", "LensModel\tEF-S18-55mm f/3.5-5.6 IS II",
        "Rating\t0", "Aperture\t13.0", "ImageSize\t2634x3512", "Lens\t18.0 - 55.0 mm", "LensID\tCanon EF-S 18-55mm f/3.5-5.6 IS II",
        "ShutterSpeed\t1/160",
    };

    static readonly string[] Defaults = QuickMetadataItems.All.Where(i => i.OnByDefault).Select(i => i.Id).ToArray();

    [Fact]
    public void DefaultItems_DateTakenAndExposure()
    {
        Assert.Equal(new[] { "dateTaken", "shutter", "aperture", "iso", "focalLength" }, Defaults);
        Assert.Equal("1 Jan 2000, 1:07 AM | 1/160 s | f/13 | ISO 3200 | 24 mm", QuickMetadataItems.Format(Meta(Canon), Defaults, null));
    }

    [Fact]
    public void EveryItem_InTheOrderOfTheList_LeavingOutWhatThePhotoHasNot()
    {
        string all = QuickMetadataItems.Format(Meta(Canon), QuickMetadataItems.All.Select(i => i.Id), "date");
        // No location/GPS/title/keywords; rating 0, no artist/copyright, exposure compensation 0, flash not fired: left out
        Assert.Equal("1 Jan 2000 | Canon EOS Rebel T7 | Canon EF-S 18-55mm f/3.5-5.6 IS II | 1/160 s | f/13 | ISO 3200 | 24 mm | " +
                     "2634 × 3512 (9.3 MP) | 2.0 MB", all);
    }

    [Fact]
    public void NoMetadata_OrNoneOfTheItems_ShowsNothing()
    {
        Assert.Equal("", QuickMetadataItems.Format(null, Defaults, null));
        Assert.Equal("", QuickMetadataItems.Format(Meta(), Defaults, null));
        Assert.Equal("", QuickMetadataItems.Format(Meta("FileSize\t1 MB"), new[] { "dateTaken", "camera" }, null));
        Assert.Equal("", QuickMetadataItems.Format(Meta(Canon), Array.Empty<string>(), null));
    }

    [Theory]
    [InlineData("medium", "20 Dec 2024, 6:38 AM")]
    [InlineData("date", "20 Dec 2024")]
    [InlineData("long", "Friday 20 December 2024")]
    [InlineData("monthYear", "December 2024")]
    [InlineData("iso", "2024-12-20 06:38")]
    [InlineData(null, "20 Dec 2024, 6:38 AM")]
    [InlineData("unknown", "20 Dec 2024, 6:38 AM")]
    public void DateTaken_Formats(string? format, string expected)
    {
        Assert.Equal(expected, QuickMetadataItems.Format(Meta("DateTimeOriginal\t2024.12.20 06:38:57"), new[] { "dateTaken" }, format));
    }

    [Fact]
    public void DateTaken_FallsBackToCreateDate_IgnoresInvalidDates_AndHidesMidnight()
    {
        Assert.Equal("3 Mar 2021, 2:05 PM", QuickMetadataItems.Format(Meta("DateTimeOriginal\t0000.00.00 00:00:00", "CreateDate\t2021.03.03 14:05:00"), new[] { "dateTaken" }, null));
        Assert.Equal("5 Jul 2019", QuickMetadataItems.Format(Meta("DateTimeOriginal\t2019.07.05 00:00:00"), new[] { "dateTaken" }, "medium"));
        Assert.Equal("2019-07-05", QuickMetadataItems.Format(Meta("DateTimeOriginal\t2019.07.05 00:00:00"), new[] { "dateTaken" }, "iso"));
        Assert.Equal("", QuickMetadataItems.Format(Meta("DateTimeOriginal\tnot a date"), new[] { "dateTaken" }, null));
    }

    [Theory]
    [InlineData("camera", new[] { "Make\tNIKON CORPORATION", "Model\tNIKON D750" }, "NIKON D750")]
    [InlineData("camera", new[] { "Make\tApple", "Model\tiPhone 14 Pro" }, "Apple iPhone 14 Pro")]
    [InlineData("camera", new[] { "Make\tSamsung" }, "Samsung")]
    [InlineData("lens", new[] { "LensModel\tiPhone back camera", "Lens\t6.9 mm" }, "iPhone back camera")]
    [InlineData("aperture", new[] { "FNumber\t2.80" }, "f/2.8")]
    [InlineData("aperture", new[] { "Aperture\t1.8" }, "f/1.8")]
    [InlineData("shutter", new[] { "ExposureTime\t2" }, "2 s")]
    [InlineData("focalLength", new[] { "FocalLength\t6.9 mm (35 mm equivalent: 24.0 mm)" }, "6.9 mm")]
    [InlineData("exposureCompensation", new[] { "ExposureCompensation\t-2/3" }, "-2/3 EV")]
    [InlineData("exposureCompensation", new[] { "ExposureCompensation\t1" }, "+1 EV")]
    [InlineData("exposureCompensation", new[] { "ExposureCompensation\t0" }, "")]
    [InlineData("flash", new[] { "Flash\tFired, Return detected" }, "Flash")]
    [InlineData("flash", new[] { "Flash\tAuto, Did not fire" }, "")]
    [InlineData("flash", new[] { "Flash\tNo Flash" }, "")]
    [InlineData("location", new[] { "City\tParis", "Country\tFrance" }, "Paris, France")]
    [InlineData("location", new[] { "Country-PrimaryLocationName\tNetherlands" }, "Netherlands")]
    [InlineData("gps", new[] { "GPSPosition\t48 deg 51' 29.88\" N, 2 deg 17' 40.20\" E" }, "48°51' 29.88\" N, 2°17' 40.20\" E")]
    [InlineData("title", new[] { "Title\tGirls night", "ImageDescription\tsomething" }, "Girls night")]
    [InlineData("title", new[] { "ImageDescription\tSunset at the beach" }, "Sunset at the beach")]
    [InlineData("title", new[] { "ImageDescription\tOLYMPUS DIGITAL CAMERA" }, "")]
    [InlineData("keywords", new[] { "Keywords\tfamily, beach" }, "family, beach")]
    [InlineData("keywords", new[] { "Subject\tholiday" }, "holiday")]
    [InlineData("rating", new[] { "Rating\t3" }, "★★★☆☆")]
    [InlineData("rating", new[] { "Rating\t0" }, "")]
    [InlineData("copyright", new[] { "Copyright\tJane Doe", "Artist\tJane" }, "© Jane Doe")]
    [InlineData("copyright", new[] { "Copyright\t© 2024 Jane Doe" }, "© 2024 Jane Doe")]
    [InlineData("copyright", new[] { "Artist\tJane" }, "Jane")]
    [InlineData("dimensions", new[] { "ImageWidth\t1080", "ImageHeight\t1920" }, "1080 × 1920 (2.1 MP)")]
    [InlineData("dimensions", new[] { "ImageSize\t6000x4000" }, "6000 × 4000 (24 MP)")]
    [InlineData("duration", new[] { "Duration\t0:01:23" }, "0:01:23")]
    public void Items_ShowReadableValues(string item, string[] lines, string expected)
    {
        Assert.Equal(expected, QuickMetadataItems.Format(Meta(lines), new[] { item }, null));
    }

    [Fact]
    public void Values_AreHtmlEncoded()
    {
        string line = QuickMetadataItems.Format(Meta("Title\t<img src=x onerror=alert(1)> & co"), new[] { "title" }, null);
        Assert.Equal("&lt;img src=x onerror=alert(1)&gt; &amp; co", line);
        // The custom template too: its own HTML stays, the photo's text is encoded
        var template = new MetadataTemplate(string.Join(Environment.NewLine, "Title\t<b>x</b>", "ISO\t100"), "<#<i>{Title}</i> #><#{ISO}#>");
        Assert.Equal("<i>&lt;b&gt;x&lt;/b&gt;</i> 100", template.fillTemplate());
    }

    [Fact]
    public void Selected_UsesTheCheckboxes_AndTheDefaultsForNeverSaved()
    {
        Assert.Equal(Defaults, QuickMetadataItems.Selected(_ => null));
        var saved = new Dictionary<string, bool> { { "quickMetadataItemDateTaken", false }, { "quickMetadataItemCamera", true } };
        Assert.Equal(new[] { "camera", "shutter", "aperture", "iso", "focalLength" },
                     QuickMetadataItems.Selected(k => saved.TryGetValue(k, out bool v) ? v : null));
    }

    [Theory]
    [InlineData(null, "items")]                                                       // never saved
    [InlineData(QuickMetadataItems.DefaultTemplate, "items")]                          // the original default: now the default items
    [InlineData("&lt;#{ExposureTime} | #&gt;&lt;#{FNumber} | #&gt;&lt;#{ISO} | #&gt;&lt;#{FocalLength}#&gt;", "items")] // stored encoded
    [InlineData("<#{Model}#>", "template")]                                           // changed by the user: kept
    public void Upgrade_KeepsACustomTemplate(string? template, string expectedMode)
    {
        var settings = new Dictionary<string, object?>();
        if (template != null) settings["quickMetadata"] = template;
        Assert.True(QuickMetadataItems.UpgradeSettings(settings));
        Assert.Equal(expectedMode, settings["quickMetadataMode"]);
        Assert.False(QuickMetadataItems.UpgradeSettings(settings)); // only once
    }

    [Fact]
    public void Upgrade_LeavesAChosenModeAlone()
    {
        var settings = new Dictionary<string, object?> { { "quickMetadataMode", "items" }, { "quickMetadata", "<#{Model}#>" } };
        Assert.False(QuickMetadataItems.UpgradeSettings(settings));
        Assert.Equal("items", settings["quickMetadataMode"]);
    }

    /// <summary>The Metadata tab has a checkbox per item (its setting), ticked for the default items, and the date formats.</summary>
    [Fact]
    public void SettingsPage_HasACheckboxPerItem_AndTheDateFormats()
    {
        string html = File.ReadAllText(FindConfigHtml());
        foreach (var item in QuickMetadataItems.All)
        {
            var box = Regex.Match(html, "<input type=\"checkbox\" id=\"" + item.SettingKey + "\"( checked)? />");
            Assert.True(box.Success, "no checkbox for " + item.Id + " (" + item.SettingKey + ")");
            Assert.Equal(item.OnByDefault, box.Groups[1].Success);
        }
        foreach (string format in QuickMetadataItems.DateFormats.Keys) Assert.Contains("<option value=\"" + format + "\"", html);
        Assert.Contains("name=\"quickMetadataMode\" id=\"quickMetadataModeItems\" value=\"items\" checked", html);
        // The template box's default is still the original template (setups that saved it get the items)
        Assert.Contains(QuickMetadataItems.DefaultTemplate + "</textarea>", html);
        var defaults = PageDefaults.FromHtml(html);
        Assert.Contains(defaults, d => (string)d[0] == "quickMetadataDateFormat" && (string)d[1] == "medium");
    }

    static string FindConfigHtml()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "RPS 5", "data", "config.html");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("config.html");
    }
}
