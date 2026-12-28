namespace TaffySharp.Tests.HandWritten;

// C#-only API boundary checks (Rust rules these inputs out at compile time or with usize)
public class ArgumentValidationTests
{
    [Fact]
    public void compute_layout_with_measure_rejects_null_measure_function()
    {
        TaffyTree<string> taffy = new();
        NodeId node = taffy.NewLeaf(new Style());

        // Used to fail with a NullReferenceException at the first leaf, deep inside the algorithm
        Assert.Throws<ArgumentNullException>(() => taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, null!));
    }

    [Fact]
    public void insert_child_at_negative_index_reports_child_index()
    {
        TaffyTree taffy = new();
        NodeId child = taffy.NewLeaf(new Style());
        NodeId parent = taffy.NewWithChildren(new Style());

        // Used to surface List<T>.Insert's own exception (parameter "index") after re-parenting the child
        ArgumentOutOfRangeException ex =
            Assert.Throws<ArgumentOutOfRangeException>(() => taffy.InsertChildAtIndex(parent, -1, child));
        Assert.Equal("childIndex", ex.ParamName);
        Assert.Null(taffy.Parent(child));
        Assert.Equal(0, taffy.ChildCount(parent));
    }
}
