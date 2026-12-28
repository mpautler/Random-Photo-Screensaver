namespace RPS.Tests.Immich;

public class FaceMotionTests
{
    static ImmichFaces Photo(double ratio, params ImmichFace[] faces) => new(ratio, faces);

    /// <summary>Where a point of the photo (0 to 1) is on the screen (0 to 1).</summary>
    static double OnScreen(double size, double offset, double point) => 0.5 + offset + size * (point - 0.5);

    [Fact]
    public void Heads_stay_on_the_screen_during_the_whole_movement()
    {
        var random = new Random(5);
        for (int i = 0; i < 5000; i++)
        {
            double ratio = random.NextDouble() < 0.5 ? 0.4 + random.NextDouble() : 1 + 2 * random.NextDouble(), screen = random.Next(3) switch { 0 => 16 / 9.0, 1 => 9 / 16.0, _ => 21 / 9.0 };
            var faces = Enumerable.Range(0, random.Next(1, 6)).Select(_ =>
            {
                double w = 0.02 + 0.3 * random.NextDouble(), h = 0.02 + 0.3 * random.NextDouble(), x = random.NextDouble() * (1 - w), y = random.NextDouble() * (1 - h);
                return new ImmichFace(x, y, x + w, y + h, true);
            }).ToArray();
            ImmichFace heads = FaceMotion.Heads(Photo(ratio, faces))!;
            var (from, to) = FaceMotion.Plan(ratio, heads, screen, random);
            double width = Math.Min(1, ratio / screen), height = Math.Min(1, screen / ratio);
            for (double t = 0; t <= 1; t += 0.25)
            {
                double scale = from.Scale + t * (to.Scale - from.Scale), x = from.X + t * (to.X - from.X), y = from.Y + t * (to.Y - from.Y);
                foreach (double p in new[] { heads.Left, heads.Right }) Assert.InRange(OnScreen(scale * width, x, p), -1e-6, 1 + 1e-6);
                foreach (double p in new[] { heads.Top, heads.Bottom }) Assert.InRange(OnScreen(scale * height, y, p), -1e-6, 1 + 1e-6);
            }
            // No gap on one side only: a photo that is wide enough reaches both edges
            foreach (var frame in new[] { from, to })
            {
                Assert.True(frame.Scale >= 1);
                foreach (var (size, offset) in new[] { (frame.Scale * width, frame.X), (frame.Scale * height, frame.Y) })
                    if (size >= 1) { Assert.True(OnScreen(size, offset, 0) <= 1e-6); Assert.True(OnScreen(size, offset, 1) >= 1 - 1e-6); }
                    else Assert.Equal(0, offset);
            }
        }
    }

    [Fact]
    public void Moves_towards_or_away_from_a_small_face_and_fills_the_screen()
    {
        var (from, to) = FaceMotion.Plan(1.5, new ImmichFace(0.1, 0.1, 0.2, 0.25), 16 / 9.0, new Random(2));
        Assert.True(Math.Abs(from.Scale - to.Scale) > 0.15);
        Assert.True(Math.Min(from.Scale, to.Scale) * 1.5 / (16 / 9.0) >= 1);
        Assert.True((from.Scale > to.Scale ? from : to).X > 0); // a face at the left: the photo moves to the right
        Assert.Matches(@"^translate\(-?[\d.]+%, -?[\d.]+%\) scale\([\d.]+\)$", from.Css);
    }

    [Fact]
    public void Small_faces_in_the_background_count_only_with_a_name()
    {
        var large = new ImmichFace(0.4, 0.4, 0.6, 0.7);
        Assert.True(FaceMotion.Heads(Photo(1.5, large, new ImmichFace(0.9, 0.1, 0.94, 0.16)))!.Right < 0.8);
        Assert.True(FaceMotion.Heads(Photo(1.5, large, new ImmichFace(0.9, 0.1, 0.94, 0.16, true)))!.Right > 0.9);
        Assert.Null(FaceMotion.Heads(null));
    }

    [Fact]
    public async Task Faces_are_asked_once_and_not_again_when_the_key_may_not()
    {
        using var server = new FakeImmich();
        var photo = server.Add("/library/a.jpg", a => { a.Faces.Add((100, 50, 200, 150, "Anna")); a.Faces.Add((300, 50, 320, 70, "")); a.Faces.Add((0, 0, 50, 50, "-Hidden")); });
        var nobody = server.Add("/library/b.jpg");
        string folder = Path.Combine(Path.GetTempPath(), "rps-faces-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string connection = Path.Combine(folder, "c.dat");
            new ImmichConnection(server.Url, FakeImmich.Key).Save(connection);
            using var source = new ImmichSource(connection, Path.Combine(folder, "cache"));
            string path = ImmichPath.For(photo.Id, photo.OriginalPath);
            ImmichFaces faces = (await source.GetFacesAsync(path))!;
            Assert.Equal(640 / 480.0, faces.Ratio, 6);
            Assert.Equal(new[] { new ImmichFace(100 / 640.0, 50 / 480.0, 200 / 640.0, 150 / 480.0, true), new ImmichFace(300 / 640.0, 50 / 480.0, 320 / 640.0, 70 / 480.0) }, faces.Faces);
            await source.GetFacesAsync(path);
            Assert.Null(await source.GetFacesAsync(ImmichPath.For(nobody.Id, nobody.OriginalPath)));
            Assert.Equal(2, server.Requests.Count(r => r == "GET /api/faces"));

            server.Permissions.Remove("face.read");
            source.Reload();
            Assert.Null(await source.GetFacesAsync(path));
            Assert.Null(await source.GetFacesAsync(path));
            Assert.Equal(3, server.Requests.Count(r => r == "GET /api/faces"));
            Assert.False(source.Offline);
            Assert.Null(source.Problem);
        }
        finally { Directory.Delete(folder, true); }
    }
}
