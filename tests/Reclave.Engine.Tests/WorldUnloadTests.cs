using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Tests;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class WorldUnloadTests
{
    [Fact]
    public void FileCacheDropsOldMapsButRetainsCurrentAndProvidedResources()
    {
        var directory = Path.Combine(Path.GetTempPath(), "reclave-unload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "Worlds"));
        try
        {
            var data = DataFileBuilder.Build(true, TestNode.Dir("BSPMODELS", 0));
            File.WriteAllBytes(Path.Combine(directory, "Worlds", "first.xw"), data);
            File.WriteAllBytes(Path.Combine(directory, "Worlds", "second.xw"), data);
            var templates = TestWorld.Files().Templates;
            var files = new ResourceManager(directory, templates);
            var provided = TestBsp.Level(100, 100, []); files.AddWorld("provided", provided);
            var first = Assert.IsType<World>(files.GetWorld("first"));
            var second = Assert.IsType<World>(files.GetWorld("second"));
            files.ReleaseWorldResources("SECOND.XW");
            Assert.Same(second, files.GetWorld("second"));
            Assert.NotSame(first, files.GetWorld("first"));
            Assert.Same(provided, files.GetWorld("provided"));
            Assert.Same(templates, files.Templates);

            using var harness = new Harness(1, files: files, world: "first");
            harness.Load();
            var old = files.GetWorld("first");
            var unloaded = false;
            harness.World.WorldUnloading += () => { Assert.Equal(0, harness.World.Count); Assert.False(harness.Network.UsesVisibility); unloaded = true; };
            harness.World.ChangeWorld("second", TestWorld.Level());
            harness.Frame(0); harness.Load();
            Assert.True(unloaded);
            Assert.NotSame(old, files.GetWorld("first"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void HostSideReleaseKeepsPreparedWorldCaches()
    {
        // #157: на хосте сервер и клиент делят ResourceManager; повторный вызов для того же
        // мира ничего не делает, а переход на другой мир убирает кэши как раньше.
        var directory = Path.Combine(Path.GetTempPath(), "reclave-shared-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "Worlds"));
        try
        {
            var data = DataFileBuilder.Build(true, TestNode.Dir("BSPMODELS", 0));
            File.WriteAllBytes(Path.Combine(directory, "Worlds", "first.xw"), data);
            File.WriteAllBytes(Path.Combine(directory, "Worlds", "second.xw"), data);
            var files = new ResourceManager(directory, TestWorld.Files().Templates);
            files.ReleaseWorldResources("first");
            var world = Assert.IsType<World>(files.GetWorld("first"));
            var bounds = files.ProceduralBounds("CTM:Fire");
            Assert.NotNull(bounds);
            files.ReleaseWorldResources("first");
            Assert.Same(world, files.GetWorld("first"));
            Assert.Same(bounds, files.ProceduralBounds("CTM:Fire"));
            files.ReleaseWorldResources("second");
            Assert.NotSame(world, files.GetWorld("first"));
            Assert.NotSame(bounds, files.ProceduralBounds("CTM:Fire"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachWorldUnloadsBeforePrecacheAndReleasesProceduralModelsIncludingSameMapReload(bool udp)
    {
        using var harness = new Harness(1, udp: udp);
        var session = harness.Clients[0];
        session.World.Models.Register("UnloadProbe", (_, _) => new ProbeModel());
        var precache = new PrecacheProbe(); session.Precache = precache;
        harness.Load();
        foreach (var name in new[] { "Other", "Other", "Synthetic" })
        {
            harness.World.ChangeWorld(name, TestWorld.Level());
            harness.Frame(0);
            Assert.True(harness.WaitFor(() => session.World.WorldNumber == harness.World.WorldNumber
                && session.State == Reclave.Protocol.SessionState.InGame));
        }
        Assert.Equal(8, precache.Events.Count);
        Assert.Equal(Enumerable.Range(0, 8).Select(index => index % 2 == 0 ? "unload" : "precache"), precache.Events);
        Assert.Equal(4, precache.Models.Distinct(ReferenceEqualityComparer.Instance).Count());
    }

    private sealed class ProbeModel : IClientModel { public bool TakesCarrierTime => true; }

    private sealed class PrecacheProbe : IClientPrecache
    {
        public List<string> Events { get; } = [];
        public List<IClientModel> Models { get; } = [];
        public void UnloadWorld() => Events.Add("unload");
        public void Precache(ClientWorld world)
        {
            Assert.Equal("unload", Events[^1]);
            Events.Add("precache");
            Models.Add(Assert.IsAssignableFrom<IClientModel>(world.Models.Find("CTM:UnloadProbe:one")));
        }
    }
}
