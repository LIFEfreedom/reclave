using System.Numerics;
using Reclave.Formats.Navigation;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class NavigationTests
{
    [Fact]
    public void OctreePlanesAndBlockTablesPreserveCellOrder()
    {
        static byte Pattern(NavCell c) => (byte)((c.X % 3 == 0 ? 1 : 0) | (c.Y < 13 ? 2 : 0) | (c.Z == 7 ? 4 : 0) | (c.X >= 64 ? 8 : 0));
        var world = NavigationBuilder.World(NavigationBuilder.Grid(Pattern, 2, new(8, -16, 32)));
        var grid = world.NavigationGrid!;
        Assert.Equal(0x200, world.NavigationGridVersion);
        Assert.Equal(new(128, 64, 64), grid.Size);
        Assert.Equal(new Vector3(8, -16, 32), grid.Origin);
        foreach (var tile in new[] { new NavCell(0, 0, 0), new(3, 0, 0), new(4, 0, 0), new(7, 3, 3) })
        {
            var cells = grid.DecodeTile(grid.TileIndex(tile));
            for (var z = 0; z < 16; z++)
            for (var y = 0; y < 16; y++)
            for (var x = 0; x < 16; x++)
            { Assert.Equal(Pattern(new(tile.X * 16 + x, tile.Y * 16 + y, tile.Z * 16 + z)), cells[x + 16 * (y + 16 * z)]); }
        }
        var first = grid.DecodeTile(0); first[0] = 255;
        Assert.NotEqual(first[0], grid.DecodeTile(0)[0]);
    }

    [Theory]
    [InlineData("CODEBOOK", 1, 0x200)]
    [InlineData("TILES", 64, 0x100)]
    [InlineData("BITPLANEINDICES", 255, 0x200)]
    public void ReaderRejectsInvalidTableMetadata(string name, int count, int version)
    {
        var grid = NavigationBuilder.Grid(_ => 1);
        var node = grid.Children.Single(n => n.Name == name);
        var data = node.Data.ToArray();
        if (name == "CODEBOOK") { data[0] = 255; }
        Assert.Throws<InvalidDataException>(() => NavigationBuilder.World(NavigationBuilder.Replace(grid, name, data, count, version)));
    }

    [Fact]
    public void TruncatedOctreeFailsWhenDecoded()
    {
        var grid = NavigationBuilder.Grid(_ => 1);
        var node = grid.Children.Single(n => n.Name == "COMPRESSEDBITPLANES");
        var data = node.Data.ToArray(); data[8] = 255;
        var read = NavigationBuilder.World(NavigationBuilder.Replace(grid, node.Name, data)).NavigationGrid!;
        Assert.Throws<InvalidDataException>(() => read.DecodePlane(0));
    }

    [Fact]
    public void OldGridIsRecognizedWithoutExecutingIt()
    {
        var world = NavigationBuilder.World(TestNode.Dir("NAVIGATIONGRID", 0, TestNode.Leaf("GRIDDESC", [0, 1])));
        Assert.Equal(0x100, world.NavigationGridVersion);
        Assert.Null(world.NavigationGrid);
    }

    [Fact]
    public void GraphRejectsWrongEndpointsIncludingUnreferencedEdges()
    {
        NavGraphNode[] nodes = [new(0, 1, new(1, 1, 1)), new(1, 0, new(2, 1, 1))];
        Assert.Throws<InvalidDataException>(() => new NavigationGraph(32, nodes, [new(1, 1, 1)]));
        Assert.Throws<InvalidDataException>(() => new NavigationGraph(32, nodes, [new(0, 2, 1)]));
        Assert.Throws<InvalidDataException>(() => new NavigationGraph(32, nodes, [new(0, 1, 1), new(5, 1, 1)]));
        Assert.Throws<InvalidDataException>(() => new NavigationGraph(32, nodes, [new(0, 1, 64)]));
    }
}
