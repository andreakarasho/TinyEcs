namespace TaffySharp.Tests.Unit;

/// <summary>Port of the unit tests in upstream <c>src/compute/mod.rs</c>.</summary>
public class ComputeTests
{
    [Fact]
    public void hidden_layout_should_hide_recursively()
    {
        TaffyTree<object> taffy = new();

        Style style = new() { Display = Display.Flex, Size = Size.FromLengths(50f, 50f) };

        NodeId grandchild00 = taffy.NewLeaf(style.Clone());
        NodeId grandchild01 = taffy.NewLeaf(style.Clone());
        NodeId child00 = taffy.NewWithChildren(style.Clone(), grandchild00, grandchild01);

        NodeId grandchild02 = taffy.NewLeaf(style.Clone());
        NodeId child01 = taffy.NewWithChildren(style.Clone(), grandchild02);

        NodeId root = taffy.NewWithChildren(
            new Style { Display = Display.None, Size = Size.FromLengths(50f, 50f) },
            child00,
            child01);

        // Upstream as_layout_tree(): a view whose leaves measure to zero
        TaffyView<object> view = new(taffy, static (inputs, _, _, nodeStyle) =>
            Compute.ComputeLeafLayout(inputs, nodeStyle, static (_, _) => 0f, static (_, _) => Size.Zero));
        Compute.ComputeHiddenLayout(view, root);

        // Whatever size and display-mode the nodes had previously,
        // all layouts should resolve to ZERO due to the root's DISPLAY::NONE
        foreach (NodeId node in new[] { root, child00, child01, grandchild00, grandchild01, grandchild02 })
        {
            Layout layout = taffy.Layout(node);
            Assert.Equal(Size.Zero, layout.Size);
            Assert.Equal(Point.Zero, layout.Location);
            Assert.Equal(Size.Zero, taffy.UnroundedLayout(node).Size);
            Assert.Equal(Point.Zero, taffy.UnroundedLayout(node).Location);
        }
    }
}
