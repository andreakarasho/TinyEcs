using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>The group of <see cref="Gizmos"/>.</summary>
public struct DefaultGizmoConfigGroup;

/// <summary>
/// System parameter: draws lines for this frame alone, for debugging, in every 2D and 3D camera whose layers match. The lines of a group look as its
/// <see cref="GizmoConfig"/> says. What several systems draw comes in the order in which they were added, the last on top. Each instance belongs to its system:
/// do not use one on several threads. A line with an end that is infinite or not a number is left out.
/// </summary>
/// <typeparam name="T">Names the group: any struct of yours. It may hold settings of its own: <see cref="GizmoConfigStore.Group{T}"/>.</typeparam>
public partial class Gizmos<T> : ISystemParam where T : struct
{
	private readonly Res<GizmoConfigStore> _stores = new();
	private GizmoConfigStore? _store;

	internal readonly GizmoLines Lines = new();

	/// <inheritdoc/>
	public void Initialize(App app) => _stores.Initialize(app);

	/// <inheritdoc/>
	public void Fetch(App app)
	{
		_stores.Fetch(app);
		if (_store == _stores.Value)
			return;
		_store = _stores.Value;
		Lines.Config = _store.Config<T>();
		Lines.Items.Clear();
	}

	/// <summary>A read of <see cref="GizmoConfigStore"/>: systems with gizmos may run at the same time.</summary>
	public SystemParamAccess GetAccess() => _stores.GetAccess();

	/// <summary>The settings of the group. To change them take a <see cref="ResMut{T}"/> of <see cref="GizmoConfigStore"/>.</summary>
	public GizmoConfig Config => Lines.Config;

	private void Add(Vector3 start, Vector3 end, Vector4 color)
	{
		// Not a number when one of them is infinite or none itself.
		if (!_store!.Enabled || !Lines.Config.Enabled || (start - start) + (end - end) != Vector3.Zero)
			return;
		if (Lines.Items.Count == 0)
			_store.Written(Lines);
		Lines.Items.Add(new() { Start = start, End = end, Color = color });
	}
}

/// <summary>As <see cref="Gizmos{T}"/>, in the group that is there without one of your own.</summary>
public sealed class Gizmos : Gizmos<DefaultGizmoConfigGroup>;

/// <summary>How the lines of a group of gizmos are drawn. A change counts from the next frame that is drawn.</summary>
public sealed class GizmoConfig
{
	/// <summary>False draws none of them. See <see cref="GizmoConfigStore.Enabled"/> for all groups.</summary>
	public bool Enabled = true;
	/// <summary>The lines.</summary>
	public GizmoLineConfig Line = new();
	/// <summary>
	/// For 3D cameras, from -1 to 1: at 0 a line is hidden by what is in front of it, at -1 by nothing, and between the two it is moved towards the camera. Above 0 it is moved away.
	/// 2D cameras draw lines over everything.
	/// </summary>
	public float DepthBias;
	/// <summary>The cameras that show them; layer 0 by default.</summary>
	public RenderLayers RenderLayers = new();
}

/// <summary>The lines of a <see cref="GizmoConfig"/>.</summary>
public struct GizmoLineConfig
{
	/// <summary>In physical pixels, 2 by default. Below 1 a line is a pixel wide and fainter.</summary>
	public float Width;

	/// <summary>2 pixels wide.</summary>
	public GizmoLineConfig() => Width = 2;
}

/// <summary>Resource: the settings of every group of <see cref="Gizmos{T}"/>. A group is there as soon as it is asked for.</summary>
public sealed class GizmoConfigStore
{
	private abstract class Entry
	{
		public readonly GizmoConfig Config = new();
	}

	private sealed class Entry<T> : Entry where T : struct
	{
		public T Group;
	}

	// Taken by threads that fetch or first write at the same time, but not for each line.
	private readonly Lock _lock = new();
	private readonly Dictionary<Type, Entry> _groups = [];
	private readonly List<GizmoLines> _written = [];

	/// <summary>False draws no gizmos at all, whatever their groups say.</summary>
	public bool Enabled = true;

	/// <summary>How the lines of a group are drawn.</summary>
	public GizmoConfig Config<T>() where T : struct => Of<T>().Config;

	/// <summary>What a group has of its own, as <see cref="AabbGizmoConfigGroup"/>.</summary>
	public ref T Group<T>() where T : struct => ref Of<T>().Group;

	private Entry<T> Of<T>() where T : struct
	{
		lock (_lock)
		{
			if (_groups.TryGetValue(typeof(T), out var entry))
				return (Entry<T>)entry;
			var made = new Entry<T>();
			_groups.Add(typeof(T), made);
			return made;
		}
	}

	/// <summary>Has the lines drawn that are about to be added to an empty list.</summary>
	internal void Written(GizmoLines lines)
	{
		lock (_lock)
			_written.Add(lines);
	}

	/// <summary>Every list with lines, in the order they are drawn. Empty them, and this list, before a system writes again.</summary>
	internal List<GizmoLines> TakeWritten()
	{
		_written.Sort(static (a, b) => a.Number.CompareTo(b.Number));
		return _written;
	}
}

/// <summary>A line, as the shader takes it.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GizmoLine
{
	public Vector3 Start, End;
	/// <summary>Linear.</summary>
	public Vector4 Color;
}

/// <summary>The cameras that show a list of lines, of those whose layers match.</summary>
internal enum GizmoCameras : byte
{
	All,
	Only2d,
	Only3d,
}

/// <summary>What one system parameter drew since the last frame.</summary>
internal sealed class GizmoLines
{
	private static int s_count;

	/// <summary>How many were made before it: lines never change places because of threads.</summary>
	public readonly int Number = Interlocked.Increment(ref s_count);
	public readonly List<GizmoLine> Items = [];
	public GizmoConfig Config = null!;
	public GizmoCameras Cameras;
}
