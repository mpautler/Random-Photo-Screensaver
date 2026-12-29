using System.Text.Json;
using System.Xml.Linq;

namespace RPS.Tests.Immich;

/// <summary>RPSRetire --apply as the nightly task runs it: silent when all goes well, and every problem in issues.log.</summary>
public sealed class RetireCommandTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "rps-nightly-" + Guid.NewGuid().ToString("N"));
    readonly FakeImmich server = new();
    readonly string retire, config, photos;

    public RetireCommandTests()
    {
        config = Path.Combine(root, "config");
        photos = Path.Combine(root, "photos");
        Directory.CreateDirectory(config);
        Directory.CreateDirectory(photos);
        retire = server.AddTag(ImmichTags.Retire);
        RetireCommand.SidecarDelay = TimeSpan.Zero;
    }

    public void Dispose()
    {
        server.Dispose();
        foreach (string f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    string LogFile => Path.Combine(config, IssueLog.FileName);
    string[] Log => File.Exists(LogFile) ? File.ReadAllLines(LogFile) : Array.Empty<string>();

    void SetUp()
    {
        new ImmichConnection(server.Url, FakeImmich.Key).Save(Path.Combine(config, ImmichConnection.FileName));
        File.WriteAllText(Path.Combine(config, "settings.json"), JsonSerializer.Serialize(new { Folders = new[] { new { Immich = "/mnt/photos", Local = photos } }, ZipName = "_retired.zip" }));
    }

    string Photo(string name)
    {
        string file = Path.Combine(photos, name);
        File.WriteAllText(file, "content of " + name);
        server.Add("/mnt/photos/" + name, a => a.Size = new FileInfo(file).Length).Tags.Add(retire);
        return file;
    }

    Task<int> Run(params string[] args) => RetireCommand.RunAsync(args.Concat(new[] { "--config", config }).ToArray());

    [Fact]
    public async Task ARunWithoutProblems_WritesNoLog()
    {
        SetUp();
        string file = Photo("a.jpg");
        File.WriteAllText(file + ".xmp", "x");
        Assert.Equal(0, await Run("--apply"));
        Assert.Equal(0, await Run("--apply")); // nothing to do
        Assert.False(File.Exists(file));
        Assert.False(File.Exists(LogFile));
    }

    [Fact]
    public async Task OnlyTheProblems_AreLogged()
    {
        SetUp();
        Photo("good.jpg");
        File.Delete(Photo("missing.jpg"));
        File.SetAttributes(Photo("stuck.jpg"), FileAttributes.ReadOnly);
        Assert.Equal(1, await Run("--apply"));
        Assert.Equal(2, Log.Length);
        Assert.Contains(Log, l => l.Contains("skipped") && l.Contains("missing.jpg"));
        Assert.Contains(Log, l => l.Contains("failed") && l.Contains("stuck.jpg"));
        Assert.DoesNotContain(Log, l => l.Contains(FakeImmich.Key));
    }

    [Fact]
    public async Task ASidecarThatCantBeMoved_IsLogged_AndCounts()
    {
        SetUp();
        string file = Photo("a.jpg");
        File.WriteAllText(file + ".xmp", "x");
        using (new FileStream(file + ".xmp", FileMode.Open, FileAccess.Read, FileShare.None)) Assert.Equal(1, await Run("--apply"));
        Assert.Contains("a.jpg.xmp", Assert.Single(Log));
    }

    [Fact]
    public async Task ARunThatCantStart_IsLogged()
    {
        Assert.Equal(2, await Run("--apply"));
        Assert.Contains("Not set up", Assert.Single(Log));
        SetUp();
        using (new FileStream(Path.Combine(config, "running.lock"), FileMode.Create, FileAccess.Write, FileShare.None)) Assert.Equal(2, await Run("--apply"));
        Assert.Contains("already running", Log.Last());
        server.Dispose();
        Assert.Equal(2, await Run("--apply"));
        Assert.Equal(3, Log.Length);
        File.WriteAllText(Path.Combine(config, "settings.json"), "{ broken");
        Assert.Equal(2, await Run("--apply"));
        Assert.Equal(4, Log.Length);
        Assert.All(Log, l => Assert.Contains("stopped", l));
    }

    [Fact]
    public async Task OnlyLooking_ChangesAndLogsNothing()
    {
        SetUp();
        File.Delete(Photo("missing.jpg"));
        string file = Photo("a.jpg");
        Assert.Equal(1, await Run());
        Assert.True(File.Exists(file));
        Assert.False(File.Exists(LogFile));
    }

    [Theory]
    [InlineData("install", "--apply")]
    [InlineData("--apply", "--time", "03:00")]
    [InlineData("install", "--time", "25:00")]
    [InlineData("instal")]
    public async Task OptionsThatMakeNoSense_DoNothing(params string[] args)
    {
        SetUp();
        string file = Photo("a.jpg");
        Assert.Equal(2, await Run(args));
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData(@"P:\2024", @"\\nas\photos\2024")]
    [InlineData(@"P:\", @"\\nas\photos\")]
    [InlineData(@"C:\photos", @"C:\photos")]
    [InlineData(@"\\nas\other", @"\\nas\other")]
    public void MappedDrives_BecomeTheirShare(string path, string expected) =>
        Assert.Equal(expected, Nightly.WithoutMappedDrive(path, d => d == 'P' ? @"\\nas\photos" : null));

    [Theory]
    [InlineData(true, "Password")]
    [InlineData(false, "InteractiveToken")]
    public void TheTask_IsAcceptedByWindows(bool signedOutToo, string logon)
    {
        string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        string xml = Nightly.TaskXml(@"C:\Program Files\RPS Retire\RPSRetire.exe", @"D:\a & b\", new TimeOnly(3, 5), sid, signedOutToo);
        XElement task = XDocument.Parse(xml).Root!;
        string Value(string name) => task.Descendants().Single(e => e.Name.LocalName == name).Value;
        Assert.Equal(logon, Value("LogonType"));
        Assert.EndsWith("T03:05:00", Value("StartBoundary"));
        Assert.Equal("--apply --config \"D:\\a & b\"", Value("Arguments"));

        // Task Scheduler reads it itself; nothing is registered
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        dynamic definition = service.NewTask(0);
        definition.XmlText = xml;
        Assert.True((bool)definition.Settings.StartWhenAvailable);
        if (!signedOutToo) service.GetFolder("\\").RegisterTaskDefinition("RPS Retire test", definition, 1 /* TASK_VALIDATE_ONLY */, null, null, 3 /* interactive token */);
    }
}
