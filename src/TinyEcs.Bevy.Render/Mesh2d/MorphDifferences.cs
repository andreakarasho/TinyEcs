using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>How far one of the <see cref="Mesh.MorphTargets"/> moves a vertex, as the GPU gets it: 24 bytes, no padding.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MorphDifference
{
	public Vector3 Position;
	public Half NormalX, NormalY, NormalZ, TangentX, TangentY, TangentZ;

	/// <summary>With 0 for each number that is not finite.</summary>
	public static Vector3 Finite(Vector3 value) => new(Finite(value.X), Finite(value.Y), Finite(value.Z));

	private static float Finite(float value) => float.IsFinite(value) ? value : 0;

	/// <summary>Writes those of a mesh that <see cref="MeshVertex.Pack"/> found nothing wrong with: by target, then by vertex.</summary>
	/// <param name="mesh">Has targets.</param>
	/// <param name="into">As many as it has vertices, for each target.</param>
	public static void Pack(Mesh mesh, Span<MorphDifference> into)
	{
		var count = mesh.Positions.Length;
		for (var t = 0; t < mesh.MorphTargets!.Length; t++)
		{
			var target = mesh.MorphTargets[t];
			// A zero tangent says that there is no normal map, and has to stay zero.
			var tangents = mesh.Tangents is null ? null : target.Tangents;
			var packed = into.Slice(t * count, count);
			for (var i = 0; i < packed.Length; i++)
			{
				var normal = Finite(target.Normals is { } normals ? normals[i] : default);
				var tangent = Finite(tangents is not null ? tangents[i] : default);
				packed[i] = new()
				{
					Position = Finite(target.Positions is { } positions ? positions[i] : default),
					NormalX = Short(normal.X), NormalY = Short(normal.Y), NormalZ = Short(normal.Z),
					TangentX = Short(tangent.X), TangentY = Short(tangent.Y), TangentZ = Short(tangent.Z),
				};
			}
		}
	}

	// What is more than a half float holds would be infinite.
	private static Half Short(float value) => (Half)Math.Clamp(value, (float)Half.MinValue, (float)Half.MaxValue);
}

/// <summary>The <see cref="MorphDifference"/>s of all meshes in one buffer, as many of them are drawn at once. It grows and never shrinks.</summary>
internal sealed unsafe class MorphDifferences(RenderDevice device) : IDisposable
{
	private const string Label = "morph differences";
	// Bytes of the first buffer.
	private const int First = 1 << 20;

	private readonly FreeRanges _free = new(0);
	// What is in the buffer, or will be with the next Upload: a larger one is filled from it.
	private MorphDifference[] _all = [];
	private readonly List<(int First, int Count)> _changed = [];
	private bool _isNew;

	/// <summary>None until there is a mesh with targets. Settled in <see cref="RenderSteps.PrepareAssets"/>.</summary>
	public BufferId Buffer { get; private set; }

	/// <summary>Goes on when <see cref="Buffer"/> is another one.</summary>
	public int Version { get; private set; }

	/// <summary>
	/// Finds room for the targets of a mesh, whose former place stays if it has the same size and is given back if not, and sets <see cref="GpuMesh.Targets"/> and what belongs to it. When there is no
	/// room that is reported, and the mesh has no targets.
	/// </summary>
	/// <param name="handle">Names the mesh in errors.</param>
	/// <param name="source">One that <see cref="MeshVertex.Pack"/> found nothing wrong with.</param>
	/// <param name="mesh">As it was before, or default.</param>
	public void Place(Handle<Mesh> handle, Mesh source, ref GpuMesh mesh)
	{
		var (targets, vertices) = (source.MorphTargets?.Length ?? 0, source.Positions.Length);
		var count = (long)targets * vertices;
		var first = mesh.FirstDifference;
		if (count != (long)mesh.Targets * mesh.VertexCount)
		{
			// First, as it may grow into the gap beside it.
			Free(ref mesh);
			if (count > 0 && !TryTake(count, out first, out var refusal))
			{
				device.Errors.Add(GpuMeshes.NameOf(handle), "There is no room on the GPU for its morph targets, so it is drawn at rest." + (refusal is null ? "" : $" The GPU says: {refusal}"));
				return;
			}
		}
		if (count == 0)
			return;
		(mesh.Targets, mesh.FirstDifference, mesh.VertexCount) = (targets, first, vertices);
		MorphDifference.Pack(source, _all.AsSpan(first, (int)count));
		_changed.Add((first, (int)count));
	}

	/// <summary>Gives the place of a mesh back; of one without targets it does nothing.</summary>
	public void Free(ref GpuMesh mesh)
	{
		if (mesh.Targets > 0)
			_free.Give(mesh.FirstDifference, mesh.Targets * mesh.VertexCount);
		(mesh.Targets, mesh.FirstDifference, mesh.VertexCount) = (0, 0, 0);
	}

	/// <summary>Sends what was placed since the last call, or all when the buffer is a new one.</summary>
	public void Upload()
	{
		if (_isNew)
			Write(0, _free.End);
		else
		{
			foreach (var (first, count) in _changed)
				Write(first, count);
		}
		_isNew = false;
		_changed.Clear();
	}

	public void Dispose() => device.Release(Buffer);

	private void Write(int first, int count) => device.WriteBuffer(Buffer, (ulong)first * (ulong)sizeof(MorphDifference), MemoryMarshal.AsBytes(_all.AsSpan(first, count)));

	/// <param name="refusal">What the GPU said when it refused the buffer; null when it was not asked.</param>
	private bool TryTake(long count, out int first, out string? refusal)
	{
		(first, refusal) = (0, null);
		// A new one is written at once.
		var most = (long)(Math.Min(device.MaxBufferSize, (ulong)device.MaxWrite) / (ulong)sizeof(MorphDifference));
		if (count > most)
			return false;
		if (_free.TryTake((int)count, out first))
			return true;

		var needed = _free.End + count;
		if (needed > most)
			return false;
		var room = (int)Math.Min(most, Math.Max(needed, Math.Max(First / sizeof(MorphDifference), _all.Length * 2L)));
		var began = device.Errors.Count;
		var buffer = device.CreateBuffer(Label, BufferUsage.Storage, sizeof(MorphDifference), (int)needed, ref room);
		if (buffer.IsNull)
		{
			// The caller says what comes of it.
			refusal = device.Errors.Forget(began, Label);
			return false;
		}
		device.Release(Buffer);
		(Buffer, _isNew) = (buffer, true);
		Version++;
		Array.Resize(ref _all, room);
		_free.Grow(room);
		return _free.TryTake((int)count, out first);
	}
}
