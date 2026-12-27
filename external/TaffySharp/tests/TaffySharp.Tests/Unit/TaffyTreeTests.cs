using System.Reflection;
using System.Runtime.CompilerServices;

namespace TaffySharp.Tests.Unit;

/// <summary>Port of the unit tests in upstream <c>src/tree/taffy_tree.rs</c>.</summary>
public class TaffyTreeTests
{
    private static LayoutOutput SizeMeasureFunction(LayoutInput inputs, NodeId nodeId, Size<float> nodeContext, Style style) =>
        // A node without a context gets default(Size<float>), which is Size::ZERO as upstream
        Compute.ComputeLeafLayout(inputs, style, static (_, _) => 0f, (knownDimensions, _) => knownDimensions.UnwrapOr(nodeContext));

    private static int SlotMapCapacity<T>(TaffyTree<T> taffy)
    {
        FieldInfo values = taffy.Nodes.GetType().GetField("_values", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return (int)values.FieldType.GetProperty("Capacity")!.GetValue(values.GetValue(taffy.Nodes))!;
    }

    [Fact]
    public void new_should_allocate_default_capacity()
    {
        const int DefaultCapacity = 16;
        TaffyTree<object> taffy = new();

        // Children and parents live inside the node data in the C# port, so only the node storage has a capacity
        Assert.True(SlotMapCapacity(taffy) >= DefaultCapacity);
    }

    [Fact]
    public void test_with_capacity()
    {
        const int Capacity = 8;
        TaffyTree<object> taffy = new(Capacity);

        Assert.True(SlotMapCapacity(taffy) >= Capacity);
    }

    [Fact]
    public void test_new_leaf()
    {
        TaffyTree<object> taffy = new();

        NodeId node = taffy.NewLeaf(new Style());

        // node should be in the taffy tree and have no children
        Assert.Equal(0, taffy.ChildCount(node));
    }

    [Fact]
    public void new_leaf_with_context()
    {
        TaffyTree<Size<float>> taffy = new();

        NodeId node = taffy.NewLeafWithContext(new Style(), Size.Zero);

        // node should be in the taffy tree and have no children
        Assert.Equal(0, taffy.ChildCount(node));
    }

    [Fact]
    public void test_new_with_children()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1);

        // node should have two children
        Assert.Equal(2, taffy.ChildCount(node));
        Assert.Equal(child0, taffy.Children(node)[0]);
        Assert.Equal(child1, taffy.Children(node)[1]);
    }

    [Fact]
    public void remove_node_should_remove()
    {
        TaffyTree<object> taffy = new();

        NodeId node = taffy.NewLeaf(new Style());

        Assert.Equal(node, taffy.Remove(node));
    }

    [Fact]
    public void remove_node_should_detach_hierarchy()
    {
        TaffyTree<object> taffy = new();

        // Build a linear tree layout: <0> <- <1> <- <2>
        NodeId node2 = taffy.NewLeaf(new Style());
        NodeId node1 = taffy.NewWithChildren(new Style(), node2);
        NodeId node0 = taffy.NewWithChildren(new Style(), node1);

        // Both node0 and node1 should have 1 child nodes
        Assert.Equal(new[] { node1 }, taffy.Children(node0));
        Assert.Equal(new[] { node2 }, taffy.Children(node1));

        // Disconnect the tree: <0> <2>
        taffy.Remove(node1);

        // Both remaining nodes should have no child nodes
        Assert.Empty(taffy.Children(node0));
        Assert.Empty(taffy.Children(node2));
    }

    [Fact]
    public void remove_last_node()
    {
        TaffyTree<object> taffy = new();

        NodeId parent = taffy.NewLeaf(new Style());
        NodeId child = taffy.NewLeaf(new Style());
        taffy.AddChild(parent, child);

        taffy.Remove(child);
        taffy.Remove(parent);
    }

    // Related to: https://github.com/DioxusLabs/taffy/issues/998
    [Fact]
    public void remove_node_marks_parent_dirty()
    {
        TaffyTree<object> taffy = new();

        // The root's height comes entirely from its child's 1px bottom border
        NodeId child = taffy.NewLeaf(new Style
        {
            Border = new Rect<LengthPercentage>(LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Length(1f)),
        });
        NodeId root = taffy.NewWithChildren(new Style(), child);

        taffy.ComputeLayout(root, Size.MinContent);
        Assert.Equal(1f, taffy.Layout(root).Size.Height);

        taffy.Remove(child);
        Assert.True(taffy.Dirty(root));

        // The root no longer has any children, so its height should shrink back to zero
        taffy.ComputeLayout(root, Size.MinContent);
        Assert.Equal(0f, taffy.Layout(root).Size.Height);
    }

    [Fact]
    public void set_measure()
    {
        TaffyTree<Size<float>> taffy = new();
        NodeId node = taffy.NewLeafWithContext(new Style(), new Size<float>(200f, 200f));
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, SizeMeasureFunction);
        Assert.Equal(200f, taffy.Layout(node).Size.Width);

        taffy.SetNodeContext(node, new Size<float>(100f, 100f));
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, SizeMeasureFunction);
        Assert.Equal(100f, taffy.Layout(node).Size.Width);
    }

    [Fact]
    public void set_measure_of_previously_unmeasured_node()
    {
        TaffyTree<Size<float>> taffy = new();
        NodeId node = taffy.NewLeaf(new Style());
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, SizeMeasureFunction);
        Assert.Equal(0f, taffy.Layout(node).Size.Width);

        taffy.SetNodeContext(node, new Size<float>(100f, 100f));
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, SizeMeasureFunction);
        Assert.Equal(100f, taffy.Layout(node).Size.Width);
    }

    [Fact]
    public void add_child()
    {
        TaffyTree<object> taffy = new();
        NodeId node = taffy.NewLeaf(new Style());
        Assert.Equal(0, taffy.ChildCount(node));

        NodeId child0 = taffy.NewLeaf(new Style());
        taffy.AddChild(node, child0);
        Assert.Equal(1, taffy.ChildCount(node));

        NodeId child1 = taffy.NewLeaf(new Style());
        taffy.AddChild(node, child1);
        Assert.Equal(2, taffy.ChildCount(node));
    }

    [Fact]
    public void insert_child_at_index()
    {
        TaffyTree<object> taffy = new();

        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId child2 = taffy.NewLeaf(new Style());

        NodeId node = taffy.NewLeaf(new Style());
        Assert.Equal(0, taffy.ChildCount(node));

        taffy.InsertChildAtIndex(node, 0, child0);
        Assert.Equal(1, taffy.ChildCount(node));
        Assert.Equal(child0, taffy.Children(node)[0]);

        taffy.InsertChildAtIndex(node, 0, child1);
        Assert.Equal(2, taffy.ChildCount(node));
        Assert.Equal(child1, taffy.Children(node)[0]);
        Assert.Equal(child0, taffy.Children(node)[1]);

        taffy.InsertChildAtIndex(node, 1, child2);
        Assert.Equal(3, taffy.ChildCount(node));
        Assert.Equal(child1, taffy.Children(node)[0]);
        Assert.Equal(child2, taffy.Children(node)[1]);
        Assert.Equal(child0, taffy.Children(node)[2]);
    }

    [Fact]
    public void set_children()
    {
        TaffyTree<object> taffy = new();

        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1);

        Assert.Equal(2, taffy.ChildCount(node));
        Assert.Equal(child0, taffy.Children(node)[0]);
        Assert.Equal(child1, taffy.Children(node)[1]);

        NodeId child2 = taffy.NewLeaf(new Style());
        NodeId child3 = taffy.NewLeaf(new Style());
        taffy.SetChildren(node, child2, child3);

        Assert.Equal(2, taffy.ChildCount(node));
        Assert.Equal(child2, taffy.Children(node)[0]);
        Assert.Equal(child3, taffy.Children(node)[1]);
    }

    [Fact]
    public void remove_child()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1);

        Assert.Equal(2, taffy.ChildCount(node));

        taffy.RemoveChild(node, child0);
        Assert.Equal(1, taffy.ChildCount(node));
        Assert.Equal(child1, taffy.Children(node)[0]);

        taffy.RemoveChild(node, child1);
        Assert.Equal(0, taffy.ChildCount(node));
    }

    [Fact]
    public void remove_child_at_index()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1);

        Assert.Equal(2, taffy.ChildCount(node));

        taffy.RemoveChildAtIndex(node, 0);
        Assert.Equal(1, taffy.ChildCount(node));
        Assert.Equal(child1, taffy.Children(node)[0]);

        taffy.RemoveChildAtIndex(node, 0);
        Assert.Equal(0, taffy.ChildCount(node));
    }

    [Fact]
    public void remove_children_range()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId child2 = taffy.NewLeaf(new Style());
        NodeId child3 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1, child2, child3);

        Assert.Equal(4, taffy.ChildCount(node));

        // Rust `1..=2` is (start 1, count 2) in the C# API
        taffy.RemoveChildrenRange(node, 1, 2);
        Assert.Equal(2, taffy.ChildCount(node));
        Assert.Equal(new[] { child0, child3 }, taffy.Children(node));
        foreach (NodeId child in new[] { child0, child3 })
        {
            Assert.Equal(node, taffy.Parent(child));
        }

        foreach (NodeId child in new[] { child1, child2 })
        {
            Assert.Null(taffy.Parent(child));
        }
    }

    // Related to: https://github.com/DioxusLabs/taffy/issues/510
    [Fact]
    public void remove_child_updates_parents()
    {
        TaffyTree<object> taffy = new();

        NodeId parent = taffy.NewLeaf(new Style());
        NodeId child = taffy.NewLeaf(new Style());

        taffy.AddChild(parent, child);

        taffy.Remove(parent);

        // Once the parent is removed this shouldn't throw.
        taffy.SetChildren(child);
    }

    [Fact]
    public void replace_child_at_index()
    {
        TaffyTree<object> taffy = new();

        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());

        NodeId node = taffy.NewWithChildren(new Style(), child0);
        Assert.Equal(1, taffy.ChildCount(node));
        Assert.Equal(child0, taffy.Children(node)[0]);

        taffy.ReplaceChildAtIndex(node, 0, child1);
        Assert.Equal(1, taffy.ChildCount(node));
        Assert.Equal(child1, taffy.Children(node)[0]);
    }

    [Fact]
    public void test_child_at_index()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId child2 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1, child2);

        Assert.Equal(child0, taffy.ChildAtIndex(node, 0));
        Assert.Equal(child1, taffy.ChildAtIndex(node, 1));
        Assert.Equal(child2, taffy.ChildAtIndex(node, 2));
    }

    [Fact]
    public void test_child_count()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1);

        Assert.Equal(2, taffy.ChildCount(node));
        Assert.Equal(0, taffy.ChildCount(child0));
        Assert.Equal(0, taffy.ChildCount(child1));
    }

    [Fact]
    public void test_children()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1);

        List<NodeId> children = new() { child0, child1 };

        Assert.Equal(children, taffy.Children(node));

        Assert.Empty(taffy.Children(child0));
    }

    [Fact]
    public void test_set_style()
    {
        TaffyTree<object> taffy = new();

        NodeId node = taffy.NewLeaf(new Style());
        Assert.Equal(Display.Flex, taffy.Style(node).Display);

        taffy.SetStyle(node, new Style { Display = Display.None });
        Assert.Equal(Display.None, taffy.Style(node).Display);
    }

    [Fact]
    public void test_style()
    {
        TaffyTree<object> taffy = new();

        Style style = new() { Display = Display.None, FlexDirection = FlexDirection.RowReverse };

        NodeId node = taffy.NewLeaf(style.Clone());

        // Style has reference equality in C#: compare the fields the upstream test sets
        Style res = taffy.Style(node);
        Assert.Equal(style.Display, res.Display);
        Assert.Equal(style.FlexDirection, res.FlexDirection);
    }

    [Fact]
    public void test_layout()
    {
        TaffyTree<object> taffy = new();
        NodeId node = taffy.NewLeaf(new Style());

        Layout res = taffy.Layout(node);
        Assert.Equal(new Layout(), res);
    }

    [Fact]
    public void test_mark_dirty()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId node = taffy.NewWithChildren(new Style(), child0, child1);

        taffy.ComputeLayout(node, Size.MaxContent);

        Assert.False(taffy.Dirty(child0));
        Assert.False(taffy.Dirty(child1));
        Assert.False(taffy.Dirty(node));

        taffy.MarkDirty(node);
        Assert.False(taffy.Dirty(child0));
        Assert.False(taffy.Dirty(child1));
        Assert.True(taffy.Dirty(node));

        taffy.ComputeLayout(node, Size.MaxContent);
        taffy.MarkDirty(child0);
        Assert.True(taffy.Dirty(child0));
        Assert.False(taffy.Dirty(child1));
        Assert.True(taffy.Dirty(node));
    }

    [Fact]
    public void compute_layout_should_produce_valid_result()
    {
        TaffyTree<object> taffy = new();
        NodeId node = taffy.NewLeaf(new Style { Size = new Size<Dimension>(Dimension.Length(10f), Dimension.Length(10f)) });
        taffy.ComputeLayout(node, new Size<AvailableSpace>(AvailableSpace.Definite(100f), AvailableSpace.Definite(100f)));
        Assert.Equal(new Size<float>(10f, 10f), taffy.Layout(node).Size);
    }

    [Fact]
    public void make_sure_layout_location_is_top_left()
    {
        TaffyTree<object> taffy = new();

        NodeId node = taffy.NewLeaf(new Style { Size = new Size<Dimension>(Dimension.Percent(1f), Dimension.Percent(1f)) });

        NodeId root = taffy.NewWithChildren(
            new Style
            {
                Size = new Size<Dimension>(Dimension.Length(100f), Dimension.Length(100f)),
                Padding = new Rect<LengthPercentage>(LengthPercentage.Length(10f), LengthPercentage.Length(20f), LengthPercentage.Length(30f), LengthPercentage.Length(40f)),
            },
            node);

        taffy.ComputeLayout(root, Size.MaxContent);

        // If Layout.Location represents top-left coord, 'node' location
        // must be (due applied 'root' padding): {x: 10, y: 30}.
        Layout layout = taffy.Layout(node);
        Assert.Equal(10f, layout.Location.X);
        Assert.Equal(30f, layout.Location.Y);
    }

    [Fact]
    public void set_children_reparents()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style());
        NodeId oldParent = taffy.NewWithChildren(new Style(), child);

        NodeId newParent = taffy.NewLeaf(new Style());
        taffy.SetChildren(newParent, child);

        Assert.Empty(taffy.Children(oldParent));
    }

    // Rust's Drop has no C# counterpart: "the context is dropped" becomes "the tree no longer
    // keeps the context reachable", checked with a WeakReference after a full collection.
    private sealed class Ctx
    {
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference AddLeafWithContext(TaffyTree<Ctx> taffy, List<NodeId> ids)
    {
        Ctx ctx = new();
        ids.Add(taffy.NewLeafWithContext(new Style(), ctx));
        return new WeakReference(ctx);
    }

    private static void FullCollect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [Fact]
    public void remove_drops_the_nodes_context()
    {
        TaffyTree<Ctx> taffy = new();
        List<NodeId> ids = new();
        WeakReference context = AddLeafWithContext(taffy, ids);

        taffy.Remove(ids[0]);
        FullCollect();

        Assert.False(context.IsAlive, "removing a node must release its context");
        GC.KeepAlive(taffy);
    }

    [Fact]
    public void clear_drops_every_nodes_context()
    {
        TaffyTree<Ctx> taffy = new();
        List<NodeId> ids = new();
        List<WeakReference> contexts = new();
        for (int i = 0; i < 8; i++)
        {
            contexts.Add(AddLeafWithContext(taffy, ids));
        }

        taffy.Clear();
        FullCollect();

        Assert.All(contexts, context => Assert.False(context.IsAlive, "Clear() drops all nodes, so it must release their contexts too"));
        GC.KeepAlive(taffy);
    }
}
