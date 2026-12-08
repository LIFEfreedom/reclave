using System.Buffers.Binary;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Navigation;

public readonly record struct NavGraphNode(int FirstEdge, int EdgeCount, NavCell Cell);
public readonly record struct NavGraphEdge(int From, int To, byte Cost);

/// <summary>Направленный граф из NAVIGATIONGRAPH; состояние рёбер хранит каждый серверный мир.</summary>
public sealed class NavigationGraph
{
    public NavigationGraph(int step, IReadOnlyList<NavGraphNode> nodes, IReadOnlyList<NavGraphEdge> edges)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step);
        Step = step;
        Nodes = nodes.ToArray();
        Edges = edges.ToArray();
        foreach (var edge in Edges)
        {
            if ((uint)edge.From >= Nodes.Count || (uint)edge.To >= Nodes.Count || edge.Cost > 63)
            { throw new InvalidDataException("Некорректное ребро графа."); }
        }
        for (var i = 0; i < Nodes.Count; i++)
        {
            var node = Nodes[i];
            if (node.FirstEdge < 0 || node.EdgeCount < 0 || node.FirstEdge + (long)node.EdgeCount > Edges.Count)
            { throw new InvalidDataException("Рёбра узла за пределами графа."); }
            for (var j = node.FirstEdge; j < node.FirstEdge + node.EdgeCount; j++)
            {
                if (Edges[j].From != i)
                { throw new InvalidDataException("Некорректное ребро графа."); }
            }
        }
    }

    public int Step { get; }
    public IReadOnlyList<NavGraphNode> Nodes { get; }
    public IReadOnlyList<NavGraphEdge> Edges { get; }

    public static NavigationGraph Read(DataFile file, DataFileEntry directory)
    {
        var data = NavigationGrid.Required(file, directory, "NAVGRAPH_DATA");
        if (data.Length != 2) { throw new InvalidDataException("Некорректный NAVGRAPH_DATA."); }
        var step = BinaryPrimitives.ReadInt16LittleEndian(data);
        if (step <= 0) { throw new InvalidDataException("Некорректный шаг графа."); }
        var nb = NavigationGrid.ArrayData(file, directory, "NAVGRAPH_NODES", 10, 0);
        var eb = NavigationGrid.ArrayData(file, directory, "NAVGRAPH_EDGES", 6, 0);
        var nodes = new NavGraphNode[nb.Length / 10];
        var edges = new NavGraphEdge[eb.Length / 6];
        for (var i = 0; i < nodes.Length; i++)
        {
            var n = nb.AsSpan(i * 10, 10);
            nodes[i] = new NavGraphNode(BinaryPrimitives.ReadUInt16LittleEndian(n), n[2],
                new NavCell(BinaryPrimitives.ReadInt16LittleEndian(n[4..]), BinaryPrimitives.ReadInt16LittleEndian(n[6..]),
                    BinaryPrimitives.ReadInt16LittleEndian(n[8..])));
        }
        for (var i = 0; i < edges.Length; i++)
        {
            var e = eb.AsSpan(i * 6, 6);
            edges[i] = new NavGraphEdge(BinaryPrimitives.ReadUInt16LittleEndian(e), BinaryPrimitives.ReadUInt16LittleEndian(e[2..]), e[4]);
        }
        return new NavigationGraph(step, nodes, edges);
    }
}
