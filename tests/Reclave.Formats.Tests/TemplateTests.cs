using System.Numerics;
using Reclave.Formats.Registry;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class TemplateTests : IDisposable
{
    private readonly string _sbz1 = Path.Combine(Path.GetTempPath(), "reclave-tests-" + Guid.NewGuid().ToString("N"));
    private readonly TemplateLibrary _templates;

    public TemplateTests()
    {
        var registry = Path.Combine(_sbz1, "registry");
        Directory.CreateDirectory(registry);
        File.WriteAllText(Path.Combine(registry, "Sv.xrg"), """
            *templates
            {
                *include Templates.xrg
                *include Missing.xrg
                *include Later.xrg
            }
            """);
        File.WriteAllText(Path.Combine(registry, "Templates.xrg"), """
            *bush01_01
            {
                *classname template_flora
                *model flora\bush01_01
            }
            *template_flora
            {
                *classname model
                *model flora\default
                *LIGHT_SHADOWMODEL world\flora\S_Bush.xw
            }
            *TORCH
            {
                *CLASSNAME model
                *MODEL torch
                *$MODEL
                {
                    *MODEL fire
                    *CLASSNAME ext_model
                    *ORIGIN 8, 0, 20
                }
                *$LIGHT
                {
                    *CLASSNAME LIGHT
                    *LIGHT 300
                    *LIGHT_COLOR 0xffffcc80
                }
            }
            *NOCLASS
            {
                *model broken
            }
            *LOOP
            {
                *classname loop
            }
            """);
        File.WriteAllText(Path.Combine(registry, "Later.xrg"), """
            *TORCH
            {
                *CLASSNAME character
            }
            """);
        _templates = TemplateLibrary.Load(_sbz1);
    }

    // ReviewV1 #102: the skipped Missing.xrg used to vanish without a word.
    [Fact]
    public void Load_ReportsTheIncludeItSkips()
    {
        var lines = new List<string>();
        var templates = TemplateLibrary.Load(_sbz1, log: lines.Add);

        var line = Assert.Single(templates.Failures);
        Assert.Contains("Missing.xrg", line, StringComparison.Ordinal);
        Assert.Equal([line], lines);
        Assert.Equal(5, templates.Count);
        Assert.Empty(TemplateLibrary.FromNodes([]).Failures);
    }

    // Template Tk has three blocks that name T(k-1); T0 is a model. An object of Tk copies 3^k of it.
    private static TemplateLibrary Tripling(int levels)
    {
        var templates = new List<RegistryNode>();
        var first = new RegistryNode("T0", "");
        first.Add(new RegistryNode("CLASSNAME", "model"));
        first.Add(new RegistryNode("MODEL", "torch"));
        templates.Add(first);
        for (var k = 1; k <= levels; k++)
        {
            var template = new RegistryNode($"T{k}", "");
            template.Add(new RegistryNode("CLASSNAME", "model"));
            foreach (var name in new[] { "$A", "$B", "$C" })
            {
                var block = new RegistryNode(name, "");
                block.Add(new RegistryNode("CLASSNAME", $"T{k - 1}"));
                template.Add(block);
            }

            templates.Add(template);
        }

        return TemplateLibrary.FromNodes(templates);
    }

    [Fact]
    public void TemplatesThatGrowExponentiallyStopAtTheNodeLimit()
    {
        // ReviewV9 F9-6: blocks naming templates expand them whole, so 11 levels of doubling were
        // 2.8 million nodes and two more would exhaust memory. 3^6 = 729 copies evaluate and spawn;
        // 3^10 = 59 049 copies of 3 nodes are over the 65 536 an object may copy.
        var obj = new RegistryNode("object", "");
        obj.Add(new RegistryNode("CLASSNAME", "T6"));
        var small = Tripling(6);
        Assert.Equal(1093, small.Spawn(obj).Count); // (3^7 - 1) / 2 objects of the tree
        Assert.Equal(3, small.Evaluate(obj).Children.Count(child => child.Children.Count > 0));

        obj.SetValue("CLASSNAME", "T10");
        var large = Tripling(10);
        Assert.EndsWith($"' copies more than {TemplateLibrary.MaxNodes} nodes.",
            Assert.Throws<InvalidDataException>(() => large.Evaluate(obj)).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => large.Spawn(obj));
    }

    [Fact]
    public void Evaluate_FollowsTheChainAndLetsNearerKeysWin()
    {
        var obj = Object(("CLASSNAME", "BUSH01_01"), ("ORIGIN", "1,2,3"));

        Assert.Equal(5, _templates.Count);
        Assert.Equal(["BUSH01_01", "template_flora", "model"], _templates.Chain(obj));
        var keys = _templates.Evaluate(obj);
        Assert.Equal(
            ["CLASSNAME model", "model flora\\bush01_01", "LIGHT_SHADOWMODEL world\\flora\\S_Bush.xw", "ORIGIN 1,2,3"],
            keys.Children.Select(child => child.ToString()));
        Assert.Equal("BUSH01_01", obj.GetValue("CLASSNAME"));
    }

    [Fact]
    public void Evaluate_KeepsTheTemplateValueForAnEmptyOneAndMergesBlocks()
    {
        var light = new RegistryNode("$LIGHT", "");
        light.Add(new RegistryNode("LIGHT_COLOR", "0xff0000ff"));
        var extra = new RegistryNode("$EXTRA", "");
        extra.Add(new RegistryNode("CLASSNAME", "sound"));
        var obj = Object(("CLASSNAME", "TORCH"), ("MODEL", ""));
        obj.Add(light);
        obj.Add(extra);

        var keys = _templates.Evaluate(obj);

        Assert.Equal("torch", keys.GetValue("MODEL"));
        Assert.Equal(["CLASSNAME LIGHT", "LIGHT 300", "LIGHT_COLOR 0xff0000ff"], keys.Find("$LIGHT")!.Children.Select(child => child.ToString()));
        Assert.Equal("$EXTRA", keys.Children[^1].Key);
    }

    [Fact]
    public void Evaluate_RejectsATemplateThatNamesItself()
    {
        Assert.Throws<InvalidDataException>(() => _templates.Evaluate(Object(("CLASSNAME", "loop"))));
    }

    [Fact]
    public void Spawn_PlacesTemplateBlocksUnderTheirParent()
    {
        var spawned = _templates.Spawn(Object(("CLASSNAME", "torch"), ("ORIGIN", "100 200 300"), ("ANGLES", "0,0,90")));

        Assert.Equal(["model", "LIGHT", "ext_model"], spawned.Select(o => o.ClassName));
        Assert.Equal(new Vector3(100, 200, 300), spawned[0].Transform.Translation);
        var fire = spawned[2];
        Assert.Equal(new Vector3(100, 192, 320), Round(fire.Transform.Translation));
        Assert.Equal(new Vector3(100, 192, 320), Round(ObjectPlacement.ParseVector(fire.Keys.GetValue("ORIGIN"))));
        Assert.Equal(new Vector3(0, 0, 90), Round(ObjectPlacement.ParseVector(fire.Keys.GetValue("ROTATION"))));
        Assert.Equal(new Vector3(100, 191, 320), Round(Vector3.Transform(Vector3.UnitX, fire.Transform)));
        Assert.NotNull(spawned[0].Keys.Find("$MODEL"));
    }

    [Fact]
    public void Spawn_CreatesAClassAsItIsAndDropsAChainWithoutOne()
    {
        var light = Assert.Single(_templates.Spawn(Object(("CLASSNAME", "light"), ("ORIGIN", "1,2,3"))));

        Assert.Equal("light", light.ClassName);
        Assert.Equal(new Vector3(1, 2, 3), light.Transform.Translation);
        Assert.Empty(_templates.Spawn(Object(("CLASSNAME", "NOCLASS"))));
        Assert.Empty(_templates.Spawn(Object(("ORIGIN", "1,2,3"))));
    }

    public void Dispose() => Directory.Delete(_sbz1, recursive: true);

    private static RegistryNode Object(params (string Key, string Value)[] keys)
    {
        var obj = new RegistryNode("", "");
        foreach (var (key, value) in keys)
        {
            obj.Add(new RegistryNode(key, value));
        }

        return obj;
    }

    private static Vector3 Round(Vector3 v) => new(MathF.Round(v.X, 3), MathF.Round(v.Y, 3), MathF.Round(v.Z, 3));
}
