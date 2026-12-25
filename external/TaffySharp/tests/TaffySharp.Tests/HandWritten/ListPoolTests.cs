using System.Reflection;

namespace TaffySharp.Tests.HandWritten;

public class ListPoolTests
{
    /// <summary>Every list that goes back to the pool has to come from it, or it grows with every layout.</summary>
    [Fact]
    public void LayoutsOfOutOfFlowBoxesKeepThePoolAsItIs()
    {
        TaffyTree tree = new();
        NodeId inner = tree.NewLeaf(new Style { Position = Position.Absolute, Size = new(Dimension.Length(10), Dimension.Length(10)) });
        NodeId between = tree.NewWithChildren(new Style { Position = Position.Static }, inner);
        NodeId root = tree.NewWithChildren(new Style { Position = Position.Relative, Size = new(Dimension.Length(100), Dimension.Length(100)) }, between);

        Layout();
        int before = Free();
        for (int i = 0; i < 100; i++)
        {
            Layout();
        }

        Assert.InRange(Free(), 0, before + 1);

        void Layout()
        {
            tree.MarkDirty(root);
            tree.ComputeLayout(root, new(AvailableSpace.Definite(100), AvailableSpace.Definite(100)));
        }

        static int Free() => ((Stack<List<OofCandidate>>?)typeof(ListPool<OofCandidate>).GetField("s_free", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null))?.Count ?? 0;
    }
}
