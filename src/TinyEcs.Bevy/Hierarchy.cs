using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy;

/// <summary>
/// Computes a <typeparamref name="TWorld"/> for every entity that has one and a <typeparamref name="TOwn"/>, from its own and
/// that of its <see cref="Parent"/>, on several threads where that pays. Without a parent that has both it is a root. Each
/// system keeps one.
/// </summary>
// Level by level: all roots, then all of their children, and so on. So a parent is always written before its children, and
// the children of one parent are shared out like those of many.
// A child is what is in the list of its parent and names it: so each has one parent, and one part writes it. The two
// differ only when they are set by hand. Without a Parent it is then a root; one that names another parent, which has both
// but not this child, is not written at all.
internal abstract class HierarchyWalk<TOwn, TWorld>
	where TOwn : struct
	where TWorld : struct
{
	// Those of one level with children, that one part has written.
	private struct Parents
	{
		public (ulong Id, List<ulong> Children, int Before, TWorld World)[] Items;
		public int Count;
		/// <summary>Of all of them. An item has the number of those before its own.</summary>
		public int Children;

		public void Add(ulong id, List<ulong>? children, in TWorld world)
		{
			if (children is not { Count: > 0 })
				return;
			if (Count == (Items?.Length ?? 0))
				Array.Resize(ref Items, Math.Max(16, Count * 2));
			ref var item = ref Items![Count++];
			item.Id = id;
			item.Children = children;
			item.Before = Children;
			item.World = world;
			Children += children.Count;
		}

		/// <summary>The last one with no more than so many children before its own.</summary>
		public readonly int Find(int child)
		{
			int low = 0, high = Count - 1;
			while (low < high)
			{
				var middle = (low + high + 1) / 2;
				if (Items[middle].Before <= child)
					low = middle;
				else
					high = middle - 1;
			}
			return low;
		}
	}

	// The columns of the archetype of the last entity looked up: that of the next is mostly the same.
	private ref struct Columns
	{
		private Archetype? _archetype;
		public Span<TOwn> Own;
		public Span<TWorld> World;
		public Span<Parent> Parent;
		public Span<Children> Children;

		/// <summary>False when the archetype lacks one of the two.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Take(Archetype archetype)
		{
			if (archetype != _archetype)
			{
				_archetype = archetype;
				Own = QueryRows.Column<TOwn>(archetype);
				World = QueryRows.Column<TWorld>(archetype);
				Parent = QueryRows.Column<Parent>(archetype);
				Children = QueryRows.Column<Children>(archetype);
			}
			return !Own.IsEmpty && !World.IsEmpty;
		}
	}

	private readonly QueryRows _rows = new();
	private readonly Action<int, int> _writeRoots, _writeChildren;
	private World? _world;
	// By part. Parts write the lower level, and read the one above it.
	private Parents[] _above = [], _below = [];
	private int _children;

	protected HierarchyWalk()
	{
		_writeRoots = WriteRoots;
		_writeChildren = WriteChildren;
	}

	/// <summary>Of a root.</summary>
	protected abstract TWorld Of(in TOwn own);
	/// <summary>Of a child.</summary>
	protected abstract TWorld Of(in TOwn own, in TWorld parent);

	/// <summary>Writes all of them in place.</summary>
	/// <param name="app">For its threads.</param>
	/// <param name="query">Of those with both; it names <see cref="Parent"/> and <see cref="Children"/> as optional.</param>
	public void Run(App app, TinyEcs.Query query)
	{
		_world = app.GetWorld();
		var things = _rows.Match(query);
		var work = _writeRoots;
		do
		{
			var parts = app.PartsFor(things);
			if (_below.Length < parts)
				Array.Resize(ref _below, parts);
			foreach (ref var parents in _below.AsSpan())
				parents.Count = parents.Children = 0;
			app.RunParts(work, parts);

			things = 0;
			foreach (ref var parents in _below.AsSpan())
				things += parents.Children;
			_children = things;
			(_above, _below) = (_below, _above);
			work = _writeChildren;
		}
		while (things > 0);
	}

	private void WriteRoots(int part, int parts)
	{
		var below = _below[part]; // a copy: two parts would write to the same cache line
		Columns ofParent = default;
		var lastParent = 0ul;
		var isRoot = true;
		foreach (var (archetype, first, count) in _rows.Of(part, parts))
		{
			var own = QueryRows.Column<TOwn>(archetype).Slice(first, count);
			var world = QueryRows.Column<TWorld>(archetype).Slice(first, count);
			var parent = QueryRows.Column<Parent>(archetype);
			var children = QueryRows.Column<Children>(archetype);
			for (var i = 0; i < own.Length; i++)
			{
				if (!parent.IsEmpty)
				{
					var id = parent[first + i].Id;
					if (id != lastParent)
					{
						lastParent = id;
						isRoot = !_world!.TryGetRow(id, out var at, out _) || !ofParent.Take(at);
					}
					if (!isRoot)
						continue; // written with its level
				}

				world[i] = Of(own[i]);
				if (!children.IsEmpty)
					below.Add(archetype.EntityIdAt(first + i), ListOf(children[first + i]), world[i]);
			}
		}
		_below[part] = below;
	}

	private void WriteChildren(int part, int parts)
	{
		var below = _below[part];
		Columns columns = default;
		var next = (int)((long)_children * part / parts);
		var left = (int)((long)_children * (part + 1) / parts) - next;
		foreach (ref var above in _above.AsSpan())
		{
			if (next >= above.Children)
			{
				next -= above.Children;
				continue;
			}
			for (var i = above.Find(next); i < above.Count && left > 0; i++)
			{
				ref var parent = ref above.Items[i];
				var children = CollectionsMarshal.AsSpan(parent.Children)[(next - parent.Before)..];
				if (children.Length > left)
					children = children[..left];
				next += children.Length;
				left -= children.Length;

				foreach (var child in children)
				{
					if (!_world!.TryGetRow(child, out var archetype, out var row) || !columns.Take(archetype))
						continue;
					if (columns.Parent.IsEmpty || columns.Parent[row].Id != parent.Id)
						continue;
					ref var world = ref columns.World[row];
					world = Of(columns.Own[row], parent.World);
					if (!columns.Children.IsEmpty)
						below.Add(child, ListOf(columns.Children[row]), world);
				}
			}
			if (left == 0)
				break;
			next = 0;
		}
		_below[part] = below;
	}

	private static List<ulong>? ListOf<T>(T children) where T : struct, IChildrenComponent => children.Value;
}
