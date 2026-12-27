namespace TaffySharp.Tests.Unit;

/// <summary>
/// Boundary probing of the public <see cref="TaffyTree{TNodeContext}"/> API on bad or edge input
/// (C#-specific: upstream panics or is silent on most of these).
/// </summary>
public class TaffyTreeBoundaryTests
{
    private static Style Sized(float width, float height) => new() { Size = Size.FromLengths(width, height) };

    private static Size<LengthPercentageAuto> MinLengths(float width, float height) =>
        new(LengthPercentageAuto.Length(width), LengthPercentageAuto.Length(height));

    private static Size<AvailableSpace> Definite(float width, float height) =>
        new(AvailableSpace.Definite(width), AvailableSpace.Definite(height));

    /// <summary>Every public method that takes a single node id, as a list of calls.</summary>
    private static IEnumerable<(string Name, Action Call)> SingleNodeCalls(TaffyTree<object> taffy, NodeId bad, NodeId good)
    {
        yield return ("Remove", () => taffy.Remove(bad));
        yield return ("SetNodeContext", () => taffy.SetNodeContext(bad, "ctx"));
        yield return ("SetNodeContext(null)", () => taffy.SetNodeContext(bad, null));
        yield return ("GetNodeContext", () => taffy.GetNodeContext(bad));
        yield return ("AddChild(bad parent)", () => taffy.AddChild(bad, good));
        yield return ("AddChild(bad child)", () => taffy.AddChild(good, bad));
        yield return ("InsertChildAtIndex(bad parent)", () => taffy.InsertChildAtIndex(bad, 0, good));
        yield return ("InsertChildAtIndex(bad child)", () => taffy.InsertChildAtIndex(good, 0, bad));
        yield return ("SetChildren(bad parent)", () => taffy.SetChildren(bad, good));
        yield return ("SetChildren(bad child)", () => taffy.SetChildren(good, bad));
        yield return ("RemoveChild(bad parent)", () => taffy.RemoveChild(bad, good));
        yield return ("RemoveChildAtIndex", () => taffy.RemoveChildAtIndex(bad, 0));
        yield return ("RemoveChildrenRange", () => taffy.RemoveChildrenRange(bad, 0, 0));
        yield return ("ReplaceChildAtIndex(bad parent)", () => taffy.ReplaceChildAtIndex(bad, 0, good));
        yield return ("ChildAtIndex", () => taffy.ChildAtIndex(bad, 0));
        yield return ("Parent", () => taffy.Parent(bad));
        yield return ("Children", () => taffy.Children(bad));
        yield return ("HoistedChildren", () => taffy.HoistedChildren(bad));
        yield return ("SetStyle", () => taffy.SetStyle(bad, new Style()));
        yield return ("Style", () => taffy.Style(bad));
        yield return ("Layout", () => taffy.Layout(bad));
        yield return ("UnroundedLayout", () => taffy.UnroundedLayout(bad));
        yield return ("DetailedLayoutInfo", () => taffy.DetailedLayoutInfo(bad));
        yield return ("Dirty", () => taffy.Dirty(bad));
        yield return ("ChildCount", () => taffy.ChildCount(bad));
        yield return ("ChildIds", () => taffy.ChildIds(bad));
        yield return ("GetChildId", () => taffy.GetChildId(bad, 0));
        yield return ("ComputeLayout", () => taffy.ComputeLayout(bad, Size.MaxContent));
        yield return ("ComputeLayoutWithMeasure", () => taffy.ComputeLayoutWithMeasure(bad, Size.MaxContent, (_, _, _, _) => LayoutOutput.Hidden));
        yield return ("PrintTree", () => taffy.PrintTree(bad));
        yield return ("NewWithChildren(bad child)", () => taffy.NewWithChildren(new Style(), bad));
    }

    private static void AssertEveryCallRejects(TaffyTree<object> taffy, NodeId bad, NodeId good)
    {
        List<string> failures = new();
        foreach ((string name, Action call) in SingleNodeCalls(taffy, bad, good))
        {
            try
            {
                call();
                failures.Add($"{name}: no exception");
            }
            catch (KeyNotFoundException)
            {
            }
            catch (Exception exception)
            {
                failures.Add($"{name}: {exception.GetType().Name}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("; ", failures));
    }

    [Fact]
    public void removed_node_id_is_rejected_by_every_method()
    {
        TaffyTree<object> taffy = new();
        NodeId good = taffy.NewLeaf(new Style());
        NodeId removed = taffy.NewLeaf(new Style());
        taffy.Remove(removed);

        AssertEveryCallRejects(taffy, removed, good);
    }

    [Fact]
    public void default_node_id_is_rejected_by_every_method()
    {
        TaffyTree<object> taffy = new();
        NodeId good = taffy.NewLeaf(new Style());

        AssertEveryCallRejects(taffy, default, good);
    }

    [Fact]
    public void foreign_node_id_with_an_unused_slot_is_rejected_by_every_method()
    {
        TaffyTree<object> other = new();
        for (int i = 0; i < 4; i++)
        {
            other.NewLeaf(new Style());
        }

        NodeId foreign = other.NewLeaf(new Style());

        TaffyTree<object> taffy = new();
        NodeId good = taffy.NewLeaf(new Style());

        AssertEveryCallRejects(taffy, foreign, good);
    }

    [Fact]
    public void node_id_with_a_huge_index_is_rejected_by_every_method()
    {
        TaffyTree<object> taffy = new();
        NodeId good = taffy.NewLeaf(new Style());

        AssertEveryCallRejects(taffy, new NodeId((1UL << 32) | 0xFFFF_FFFFUL), good);
    }

    [Fact]
    public void mark_dirty_ignores_a_removed_node_id()
    {
        // Upstream panics; the C# port tolerates a stale id here (Remove relies on that for a stale parent).
        TaffyTree<object> taffy = new();
        NodeId removed = taffy.NewLeaf(new Style());
        taffy.Remove(removed);

        taffy.MarkDirty(removed);
        taffy.MarkDirty(default);
    }

    [Fact]
    public void add_child_to_removed_parent_leaves_no_state_behind()
    {
        TaffyTree<object> taffy = new();
        NodeId removed = taffy.NewLeaf(new Style());
        taffy.Remove(removed);
        NodeId child = taffy.NewLeaf(new Style());

        Assert.Throws<KeyNotFoundException>(() => taffy.AddChild(removed, child));

        Assert.Null(taffy.Parent(child));
        // A stale parent makes the child impossible to adopt with SetChildren
        NodeId newParent = taffy.NewLeaf(new Style());
        taffy.SetChildren(newParent, child);
        Assert.Equal(newParent, taffy.Parent(child));
    }

    [Fact]
    public void new_with_children_with_a_removed_child_leaves_no_state_behind()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style());
        NodeId removed = taffy.NewLeaf(new Style());
        taffy.Remove(removed);
        int count = taffy.TotalNodeCount();

        Assert.Throws<KeyNotFoundException>(() => taffy.NewWithChildren(new Style(), child, removed));

        Assert.Equal(count, taffy.TotalNodeCount());
        Assert.Null(taffy.Parent(child));
    }

    [Fact]
    public void new_with_children_with_null_array_throws_before_inserting()
    {
        TaffyTree<object> taffy = new();

        Assert.Throws<ArgumentNullException>(() => taffy.NewWithChildren(new Style(), null!));
        Assert.Equal(0, taffy.TotalNodeCount());
    }

    [Fact]
    public void new_node_with_null_style_throws_before_inserting()
    {
        TaffyTree<object> taffy = new();

        Assert.Throws<ArgumentNullException>(() => taffy.NewLeaf(null!));
        Assert.Throws<ArgumentNullException>(() => taffy.NewLeafWithContext(null!, "ctx"));
        Assert.Throws<ArgumentNullException>(() => taffy.NewWithChildren(null!));
        Assert.Equal(0, taffy.TotalNodeCount());

        NodeId node = taffy.NewLeaf(new Style());
        Assert.Throws<ArgumentNullException>(() => taffy.SetStyle(node, null!));
        Assert.NotNull(taffy.Style(node));
    }

    [Fact]
    public void set_children_with_null_array_leaves_the_tree_unchanged()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), child);

        Assert.Throws<ArgumentNullException>(() => taffy.SetChildren(parent, null!));

        Assert.Equal(new[] { child }, taffy.Children(parent));
        Assert.Equal(parent, taffy.Parent(child));
    }

    [Fact]
    public void set_children_with_a_removed_child_leaves_the_tree_unchanged()
    {
        TaffyTree<object> taffy = new();
        NodeId oldChild = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), oldChild);
        NodeId moved = taffy.NewLeaf(new Style());
        NodeId otherParent = taffy.NewWithChildren(new Style(), moved);
        NodeId removed = taffy.NewLeaf(new Style());
        taffy.Remove(removed);

        Assert.Throws<KeyNotFoundException>(() => taffy.SetChildren(parent, moved, removed));

        Assert.Equal(new[] { oldChild }, taffy.Children(parent));
        Assert.Equal(parent, taffy.Parent(oldChild));
        Assert.Equal(new[] { moved }, taffy.Children(otherParent));
        Assert.Equal(otherParent, taffy.Parent(moved));
    }

    [Fact]
    public void set_children_with_an_empty_array_detaches_every_child()
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), child0, child1);

        taffy.SetChildren(parent);

        Assert.Empty(taffy.Children(parent));
        Assert.Null(taffy.Parent(child0));
        Assert.Null(taffy.Parent(child1));
    }

    [Fact]
    public void replace_child_at_index_with_the_same_child_keeps_its_parent()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), child);

        Assert.Equal(child, taffy.ReplaceChildAtIndex(parent, 0, child));

        Assert.Equal(new[] { child }, taffy.Children(parent));
        Assert.Equal(parent, taffy.Parent(child));
    }

    public static IEnumerable<object[]> BadIndexes() => new[]
    {
        new object[] { -1 },
        new object[] { 2 },
        new object[] { int.MinValue },
        new object[] { int.MaxValue },
    };

    [Theory]
    [MemberData(nameof(BadIndexes))]
    public void out_of_range_child_indexes_throw_without_changing_the_tree(int index)
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), child0, child1);
        NodeId other = taffy.NewLeaf(new Style());

        Assert.Throws<ArgumentOutOfRangeException>(() => taffy.ChildAtIndex(parent, index));
        Assert.Throws<ArgumentOutOfRangeException>(() => taffy.RemoveChildAtIndex(parent, index));
        Assert.Throws<ArgumentOutOfRangeException>(() => taffy.ReplaceChildAtIndex(parent, index, other));
        if (index != 2)
        {
            // Inserting at the child count appends
            Assert.Throws<ArgumentOutOfRangeException>(() => taffy.InsertChildAtIndex(parent, index, other));
        }

        Assert.Equal(new[] { child0, child1 }, taffy.Children(parent));
        Assert.Equal(parent, taffy.Parent(child0));
        Assert.Equal(parent, taffy.Parent(child1));
        Assert.Null(taffy.Parent(other));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, -1)]
    [InlineData(1, 2)]
    [InlineData(3, 0)]
    [InlineData(int.MaxValue, 1)]
    [InlineData(1, int.MaxValue)]
    public void out_of_range_children_range_throws_without_changing_the_tree(int start, int count)
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), child0, child1);

        Assert.ThrowsAny<ArgumentException>(() => taffy.RemoveChildrenRange(parent, start, count));

        Assert.Equal(new[] { child0, child1 }, taffy.Children(parent));
        Assert.Equal(parent, taffy.Parent(child0));
        Assert.Equal(parent, taffy.Parent(child1));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    [InlineData(0, 2)]
    public void children_range_at_the_bounds_is_accepted(int start, int count)
    {
        TaffyTree<object> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style());
        NodeId child1 = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), child0, child1);

        taffy.RemoveChildrenRange(parent, start, count);

        Assert.Equal(2 - count, taffy.ChildCount(parent));
    }

    [Fact]
    public void remove_child_that_is_not_a_child_throws_without_changing_the_tree()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), child);
        NodeId stranger = taffy.NewLeaf(new Style());

        Assert.Throws<ArgumentException>(() => taffy.RemoveChild(parent, stranger));
        Assert.Equal(new[] { child }, taffy.Children(parent));
        Assert.Equal(parent, taffy.Parent(child));
    }

    [Fact]
    public void remove_of_a_node_with_children_and_a_parent_then_relayout()
    {
        TaffyTree<object> taffy = new();
        NodeId leaf = taffy.NewLeaf(Sized(100f, 100f));
        NodeId abs = taffy.NewLeaf(new Style { Position = Position.Absolute, Size = Size.FromLengths(10f, 10f) });
        NodeId mid = taffy.NewWithChildren(new Style(), leaf, abs);
        NodeId sibling = taffy.NewLeaf(Sized(20f, 20f));
        NodeId root = taffy.NewWithChildren(new Style { Position = Position.Relative, FlexDirection = FlexDirection.Column }, mid, sibling);

        taffy.ComputeLayout(root, Size.MaxContent);
        Assert.Equal(new Size<float>(100f, 120f), taffy.Layout(root).Size);
        Assert.Contains(abs, taffy.HoistedChildren(root));

        Assert.Equal(mid, taffy.Remove(mid));
        Assert.Equal(4, taffy.TotalNodeCount());
        Assert.Null(taffy.Parent(leaf));
        Assert.Null(taffy.Parent(abs));
        Assert.Equal(new[] { sibling }, taffy.Children(root));
        Assert.True(taffy.Dirty(root));

        taffy.ComputeLayout(root, Size.MaxContent);
        Assert.Equal(new Size<float>(20f, 20f), taffy.Layout(root).Size);
        Assert.Equal(Point.Zero, taffy.Layout(sibling).Location);
        Assert.Empty(taffy.HoistedChildren(root));

        // The detached nodes are still usable as roots of their own
        taffy.ComputeLayout(leaf, Size.MaxContent);
        Assert.Equal(new Size<float>(100f, 100f), taffy.Layout(leaf).Size);
    }

    [Fact]
    public void clear_then_reuse_of_old_ids()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style());
        NodeId root = taffy.NewWithChildren(new Style(), child);
        taffy.ComputeLayout(root, Size.MaxContent);

        taffy.Clear();
        Assert.Equal(0, taffy.TotalNodeCount());

        NodeId fresh = taffy.NewLeaf(Sized(10f, 10f));
        Assert.NotEqual(root, fresh);
        Assert.NotEqual(child, fresh);
        Assert.Equal(1, taffy.TotalNodeCount());

        Assert.Throws<KeyNotFoundException>(() => taffy.Layout(root));
        Assert.Throws<KeyNotFoundException>(() => taffy.Children(root));
        Assert.Throws<KeyNotFoundException>(() => taffy.AddChild(fresh, child));
        Assert.Throws<KeyNotFoundException>(() => taffy.Remove(child));
        Assert.Equal(0, taffy.ChildCount(fresh));

        taffy.ComputeLayout(fresh, Size.MaxContent);
        Assert.Equal(new Size<float>(10f, 10f), taffy.Layout(fresh).Size);

        // Clearing an empty tree, twice, is fine
        taffy.Clear();
        taffy.Clear();
        Assert.Equal(0, taffy.TotalNodeCount());
    }

    [Fact]
    public void total_node_count_after_failures()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style(), child);

        Assert.Throws<ArgumentOutOfRangeException>(() => taffy.ChildAtIndex(parent, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => taffy.InsertChildAtIndex(parent, 5, child));
        Assert.Throws<ArgumentException>(() => taffy.RemoveChild(child, parent));
        Assert.Throws<ArgumentNullException>(() => taffy.NewLeaf(null!));
        Assert.Equal(2, taffy.TotalNodeCount());

        taffy.Remove(child);
        Assert.Throws<KeyNotFoundException>(() => taffy.Remove(child));
        Assert.Equal(1, taffy.TotalNodeCount());
    }

    [Fact]
    public void set_node_context_null_removes_the_context()
    {
        TaffyTree<object> taffy = new();
        NodeId node = taffy.NewLeafWithContext(new Style(), "ctx");
        object? seen = "unset";
        Func<LayoutInput, NodeId, object?, Style, LayoutOutput> measure = (inputs, _, context, style) =>
        {
            seen = context;
            return Compute.ComputeLeafLayout(inputs, style, static (_, _) => 0f, (_, _) => context is null ? Size.Zero : new Size<float>(7f, 7f));
        };

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, measure);
        Assert.Equal("ctx", seen);
        Assert.Equal(new Size<float>(7f, 7f), taffy.Layout(node).Size);

        taffy.SetNodeContext(node, null);
        Assert.Null(taffy.GetNodeContext(node));
        Assert.True(taffy.Dirty(node));

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, measure);
        Assert.Null(seen);
        Assert.Equal(Size.Zero, taffy.Layout(node).Size);
    }

    [Fact]
    public void value_type_contexts_round_trip()
    {
        TaffyTree<Size<float>> taffy = new();
        NodeId withContext = taffy.NewLeafWithContext(new Style(), new Size<float>(3f, 4f));
        NodeId without = taffy.NewLeaf(new Style());

        Assert.Equal(new Size<float>(3f, 4f), taffy.GetNodeContext(withContext));
        Assert.Equal(default, taffy.GetNodeContext(without));

        taffy.SetNodeContext(without, new Size<float>(5f, 6f));
        Assert.Equal(new Size<float>(5f, 6f), taffy.GetNodeContext(without));

        // With a value-type context, SetNodeContext(node, default) stores default rather than removing the context
        TaffyTree<int?> nullable = new();
        NodeId node = nullable.NewLeafWithContext(new Style(), 5);
        nullable.SetNodeContext(node, null);
        Assert.Null(nullable.GetNodeContext(node));
    }

    [Fact]
    public void layout_before_any_compute_layout_is_zero()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(Sized(10f, 10f));
        NodeId root = taffy.NewWithChildren(Sized(100f, 100f), child);

        Assert.Equal(new Layout(), taffy.Layout(root));
        Assert.Equal(new Layout(), taffy.UnroundedLayout(child));
        Assert.True(taffy.Dirty(root));
        Assert.Empty(taffy.HoistedChildren(root));
        Assert.Equal(DetailedLayoutInfo.None, taffy.DetailedLayoutInfo(root));
    }

    [Fact]
    public void layout_of_a_subtree_root_is_kept_until_it_is_marked_dirty()
    {
        static (TaffyTree<object> Taffy, NodeId Root, NodeId Mid, NodeId Leaf) Build()
        {
            TaffyTree<object> taffy = new();
            NodeId leaf = taffy.NewLeaf(new Style { FlexGrow = 1f, MinSize = MinLengths(10f, 10f) });
            NodeId mid = taffy.NewWithChildren(new Style { FlexGrow = 1f, Padding = Rect.LengthPercentageFromLength(5f, 5f, 5f, 5f) }, leaf);
            NodeId root = taffy.NewWithChildren(new Style { Size = Size.FromLengths(200f, 100f), Padding = Rect.LengthPercentageFromLength(10f, 10f, 10f, 10f) }, mid);
            return (taffy, root, mid, leaf);
        }

        (TaffyTree<object> expected, NodeId eRoot, NodeId eMid, NodeId eLeaf) = Build();
        expected.ComputeLayout(eRoot, Size.MaxContent);

        (TaffyTree<object> taffy, NodeId root, NodeId mid, NodeId leaf) = Build();
        taffy.ComputeLayout(root, Size.MaxContent);

        // Lay out the subtree on its own (as if it were a root)
        // (an auto-sized flex root shrinks to its content: padding 5 + min-size 10 + padding 5)
        taffy.ComputeLayout(mid, Definite(50f, 50f));
        Assert.Equal(Point.Zero, taffy.Layout(mid).Location);
        Assert.Equal(new Size<float>(20f, 20f), taffy.Layout(mid).Size);
        Assert.NotEqual(expected.Layout(eMid), taffy.Layout(mid));

        // Upstream parity: nothing was marked dirty, so the root's layout is a cache hit and the
        // subtree keeps the layout it got as a root of its own
        taffy.ComputeLayout(root, Size.MaxContent);
        Assert.Equal(expected.Layout(eRoot), taffy.Layout(root));
        Assert.Equal(new Size<float>(20f, 20f), taffy.Layout(mid).Size);

        // Marking the subtree dirty restores the in-tree layout
        taffy.MarkDirty(mid);
        taffy.ComputeLayout(root, Size.MaxContent);
        Assert.Equal(expected.Layout(eRoot), taffy.Layout(root));
        Assert.Equal(expected.Layout(eMid), taffy.Layout(mid));
        Assert.Equal(expected.Layout(eLeaf), taffy.Layout(leaf));
    }

    private static void AssertFiniteLayouts(TaffyTree<object> taffy, params NodeId[] nodes)
    {
        foreach (NodeId node in nodes)
        {
            Layout layout = taffy.Layout(node);
            foreach (float value in new[] { layout.Location.X, layout.Location.Y, layout.Size.Width, layout.Size.Height })
            {
                Assert.False(float.IsNaN(value) || float.IsInfinity(value), $"{node}: {layout}");
            }
        }
    }

    public static IEnumerable<object[]> DisplayModes() => new[]
    {
        new object[] { Display.Flex },
        new object[] { Display.Block },
        new object[] { Display.Grid },
    };

    [Theory]
    [MemberData(nameof(DisplayModes))]
    public void negative_available_space_gives_finite_non_negative_sizes(Display display)
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style { MinSize = MinLengths(10f, 10f) });
        NodeId root = taffy.NewWithChildren(new Style { Display = display }, child);

        taffy.ComputeLayout(root, Definite(-100f, -100f));

        AssertFiniteLayouts(taffy, root, child);
        Assert.True(taffy.Layout(root).Size.Width >= 0f);
        Assert.True(taffy.Layout(root).Size.Height >= 0f);
        Assert.Equal(new Size<float>(10f, 10f), taffy.Layout(child).Size);
    }

    [Theory]
    [MemberData(nameof(DisplayModes))]
    public void infinite_available_space_gives_finite_sizes(Display display)
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(Sized(10f, 10f));
        NodeId root = taffy.NewWithChildren(new Style { Display = display }, child);

        taffy.ComputeLayout(root, Definite(float.PositiveInfinity, float.PositiveInfinity));

        if (display == Display.Block)
        {
            // Upstream parity: a block root stretches to a definite available width, even an infinite one
            Assert.Equal(float.PositiveInfinity, taffy.Layout(root).Size.Width);
            Assert.Equal(10f, taffy.Layout(root).Size.Height);
            AssertFiniteLayouts(taffy, child);
        }
        else
        {
            AssertFiniteLayouts(taffy, root, child);
        }
    }

    [Theory]
    [MemberData(nameof(DisplayModes))]
    public void nan_available_space_gives_finite_sizes(Display display)
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(Sized(10f, 10f));
        NodeId root = taffy.NewWithChildren(new Style { Display = display }, child);

        taffy.ComputeLayout(root, Definite(float.NaN, float.NaN));

        AssertFiniteLayouts(taffy, root, child);
    }

    [Fact]
    public void nan_available_space_with_a_fixed_size_root_gives_finite_sizes()
    {
        TaffyTree<object> taffy = new();
        NodeId child = taffy.NewLeaf(new Style { FlexGrow = 1f });
        NodeId root = taffy.NewWithChildren(Sized(100f, 50f), child);

        taffy.ComputeLayout(root, Definite(float.NaN, float.NaN));

        AssertFiniteLayouts(taffy, root, child);
        Assert.Equal(new Size<float>(100f, 50f), taffy.Layout(root).Size);
    }

    [Fact]
    public void relayout_after_a_throwing_measure_function_matches_a_fresh_layout()
    {
        static (TaffyTree<object> Taffy, NodeId Root, NodeId[] Leaves) Build()
        {
            TaffyTree<object> taffy = new();
            NodeId[] leaves = { taffy.NewLeafWithContext(new Style(), 1), taffy.NewLeafWithContext(new Style(), 2), taffy.NewLeafWithContext(new Style(), 3) };
            NodeId abs = taffy.NewLeafWithContext(new Style { Position = Position.Absolute }, 4);
            NodeId root = taffy.NewWithChildren(new Style { Position = Position.Relative, FlexWrap = FlexWrap.Wrap, Size = Size.FromLengths(50f, 100f) }, leaves[0], leaves[1], leaves[2], abs);
            return (taffy, root, leaves.Concat(new[] { abs }).ToArray());
        }

        Func<LayoutInput, NodeId, object?, Style, LayoutOutput> measure = (inputs, _, context, style) =>
            Compute.ComputeLeafLayout(inputs, style, static (_, _) => 0f, (known, _) => known.UnwrapOr(new Size<float>(10f * (int)context!, 10f)));

        (TaffyTree<object> expected, NodeId eRoot, NodeId[] eLeaves) = Build();
        expected.ComputeLayoutWithMeasure(eRoot, Size.MaxContent, measure);

        (TaffyTree<object> taffy, NodeId root, NodeId[] leaves) = Build();
        int calls = 0;
        Assert.Throws<InvalidOperationException>(() => taffy.ComputeLayoutWithMeasure(root, Size.MaxContent, (inputs, node, context, style) =>
            ++calls == 3 ? throw new InvalidOperationException("measure failed") : measure(inputs, node, context, style)));

        taffy.ComputeLayoutWithMeasure(root, Size.MaxContent, measure);
        Assert.Equal(expected.Layout(eRoot), taffy.Layout(root));
        for (int i = 0; i < leaves.Length; i++)
        {
            Assert.Equal(expected.Layout(eLeaves[i]), taffy.Layout(leaves[i]));
        }

        Assert.Equal(expected.HoistedChildren(eRoot), taffy.HoistedChildren(root));
    }

    [Fact]
    public void negative_capacity_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TaffyTree<object>(-1));
        Assert.Equal(0, new TaffyTree<object>(0).TotalNodeCount());
    }
}
