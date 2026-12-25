using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: what is wholly behind other things is not drawn. The picture is the same with and without it, but behind the holes of an opaque material of your own that
/// discards, as with every prepass: give that <see cref="AlphaMode"/>.Mask. It draws a prepass, as other effects do, and lets the GPU cull, also where the CPU would.
/// </summary>
/// <remarks>
/// It pays where much is hidden and drawing that costs something: with many triangles, or shaders that take long. What blends and what lets light through is never left out, nor is anything of a shadow map.
/// </remarks>
public struct OcclusionCulling;

/// <summary>
/// Of a camera with <see cref="OcclusionCulling"/>: how far away the farthest thing is in squares of its depth, 2 pixels wide, 4, 8 and so on until one has all of it. One buffer has all levels, a row after the other, each
/// half as wide and high as the one before, rounded up. It is made from what is drawn first, and kept for the next frame.
/// </summary>
internal sealed unsafe class DepthPyramid : IDisposable
{
	/// <summary>Enough for pictures of 32768 pixels.</summary>
	public const int MostLevels = 15;

	// Step in the shader. As far apart as every GPU takes the offsets.
	[StructLayout(LayoutKind.Sequential, Size = 256)]
	private struct Step
	{
		public LevelRows Levels;
	}

	/// <summary>Where a level begins in the buffer, and its size.</summary>
	private struct Level
	{
		public int First, Width, Height, Unused;
	}

	private struct LevelRows
	{
		public Level From, To;
	}

	/// <summary>For the uniform of <see cref="HiddenView"/>.</summary>
	[System.Runtime.CompilerServices.InlineArray(MostLevels)]
	public struct Rows
	{
		private Vector4 _first;
	}

	private readonly RenderDevice _device;
	private readonly BufferId _steps;
	private readonly BindGroupId _halves;
	private readonly Level[] _levels;
	private BindGroupId _depth;

	/// <summary>None when the GPU refused it.</summary>
	public BufferId Buffer { get; }
	public (int Width, int Height) Size { get; }
	public int LevelCount => _levels.Length;

	/// <summary>From the world to clip space, for the depth that it has and, once it is made anew, for that of this frame. A new one has no depth: with the matrix of zeros nothing is hidden.</summary>
	public Matrix4x4 Before, Now;

	/// <param name="device">Where it is.</param>
	/// <param name="halves">The layout for what makes a level from the one before.</param>
	/// <param name="size">Of the depth.</param>
	public DepthPyramid(RenderDevice device, BindGroupLayoutId halves, (int Width, int Height) size)
	{
		(_device, Size) = (device, size);
		List<Level> levels = [];
		var (width, height, count) = (size.Width, size.Height, 0);
		do
		{
			(width, height) = ((width + 1) / 2, (height + 1) / 2);
			levels.Add(new() { First = count, Width = width, Height = height });
			count += width * height;
		}
		while ((width > 1 || height > 1) && levels.Count < MostLevels);
		_levels = [.. levels];
		Buffer = device.CreateBuffer("depth pyramid", BufferUsage.Storage, (ulong)count * sizeof(float));
		if (Buffer.IsNull)
			return;
		var steps = new Step[_levels.Length];
		for (var i = 0; i < steps.Length; i++)
			steps[i].Levels = new() { From = i == 0 ? new() { Width = size.Width, Height = size.Height } : _levels[i - 1], To = _levels[i] };
		_steps = device.CreateBuffer("depth pyramid levels", BufferUsage.Uniform, (ulong)(steps.Length * sizeof(Step)));
		if (_steps.IsNotNull)
		{
			device.WriteBuffer(_steps, 0, MemoryMarshal.AsBytes(steps.AsSpan()));
			_halves = device.CreateBindGroup("depth pyramid", halves, [new(0, _steps, size: PyramidShader.StepSize), new(1, Buffer)]);
		}
		if (_halves.IsNotNull)
			return;
		device.Release(Buffer);
		Buffer = default;
	}

	/// <summary>In each frame, with the depth that the first level is made from: that of a texture which others share, and which may be gone in the next one. False when the GPU refused something.</summary>
	public bool TryBind(BindGroupLayoutId layout, TextureViewId depth)
	{
		_device.Release(_depth);
		_depth = Buffer.IsNull ? default : _device.CreateBindGroup("depth pyramid", layout, [new(0, _steps, size: PyramidShader.StepSize), new(1, Buffer), new(2, depth)]);
		return _depth.IsNotNull;
	}

	/// <summary>Records the dispatches. After them it has the depth.</summary>
	public void Make(ComputeEncoder pass, ComputePipelineId first, ComputePipelineId rest)
	{
		for (var i = 0; i < _levels.Length; i++)
		{
			if (i < 2)
				pass.SetPipeline(i == 0 ? first : rest);
			pass.SetBindGroup(0, i == 0 ? _depth : _halves, (uint)(i * sizeof(Step)));
			pass.Dispatch((_levels[i].Width + 7) / 8, (_levels[i].Height + 7) / 8);
		}
	}

	/// <summary>The levels as the shader takes them.</summary>
	public Rows RowsOf()
	{
		Rows rows = default;
		_levels.AsSpan().CopyTo(MemoryMarshal.Cast<Vector4, Level>((Span<Vector4>)rows));
		return rows;
	}

	public void Dispose()
	{
		_device.Release(_depth);
		_depth = default;
		_device.Release(_halves);
		_device.Release(_steps);
		_device.Release(Buffer);
	}
}

/// <summary>What a table of one camera is asked for hidden things with, as the shader takes it.</summary>
[StructLayout(LayoutKind.Sequential, Size = 512)]
internal struct HiddenView
{
	public Matrix4x4 ClipFromWorld;
	public int Things, Words, FirstWord, Levels;
	public Vector4 Size;
	public DepthPyramid.Rows Rows;

	/// <summary>Without what is behind it.</summary>
	public const int UsedSize = 64 + 16 + 16 + DepthPyramid.MostLevels * 16;
}

internal static class PyramidShader
{
	/// <summary>Bytes of <c>Step</c>.</summary>
	public const int StepSize = 32;

	/// <summary><c>FIRST</c> is defined for the level that is made from the depth, and <c>SAMPLES</c> when that has several.</summary>
	public const string Make = """
		// Where a level begins, its width and its height.
		struct Step {
			from_level: vec4u,
			to_level: vec4u,
		}

		@group(0) @binding(0) var<uniform> made: Step;
		@group(0) @binding(1) var<storage, read_write> pyramid: array<f32>;
		#ifdef FIRST
		#ifdef SAMPLES
		@group(0) @binding(2) var depths: texture_depth_multisampled_2d;
		#else
		@group(0) @binding(2) var depths: texture_depth_2d;
		#endif
		#endif

		// Of a pixel the farthest of its samples.
		fn depth_at(at: vec2u) -> f32 {
		#ifdef FIRST
		#ifdef SAMPLES
			var farthest = 1.0;
			for (var i = 0u; i < textureNumSamples(depths); i++) {
				farthest = min(farthest, textureLoad(depths, at, i));
			}
			return farthest;
		#else
			return textureLoad(depths, at, 0);
		#endif
		#else
			return pyramid[made.from_level.x + at.y * made.from_level.y + at.x];
		#endif
		}

		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
			if (any(id.xy >= made.to_level.yz)) {
				return;
			}
			// 0 is the farthest there is. There is always one: the size is rounded up.
			var farthest = 1.0;
			for (var i = 0u; i < 4; i++) {
				let at = id.xy * 2 + vec2u(i & 1u, i >> 1u);
				if (all(at < made.from_level.yz)) {
					farthest = min(farthest, depth_at(at));
				}
			}
			pyramid[made.to_level.x + id.y * made.to_level.y + id.x] = farthest;
		}
		""";

	/// <summary>
	/// Takes out what is hidden of what a camera sees. First by the depth of the last frame: what is left is drawn into the prepass, and what was seen is kept. Then, with <c>LATE</c>, by the depth of that: what is
	/// not hidden is what the camera draws, and what of it is not in the prepass yet is drawn into it. So the depth of the last frame only settles in which order things are drawn, and nothing that is seen is ever missing.
	/// </summary>
	public const string Hide = """
		// HiddenView.
		struct HiddenView {
			clip_from_world: mat4x4f,
			things: u32,
			words: u32,
			first_word: u32,
			levels: u32,
			size: vec4f,
			// As in the shader that makes them.
			level: array<vec4u, 15>,
		}

		@group(0) @binding(0) var<uniform> hidden: HiddenView;
		""" + "\n" + CullView.ThingsShader + """

		// What the views see, and of this camera first what it sees, and in the end what is drawn late and all that is drawn.
		@group(0) @binding(3) var<storage, read_write> bits: array<u32>;
		@group(0) @binding(4) var<storage, read_write> late: array<u32>;
		@group(0) @binding(5) var<storage, read> pyramid: array<f32>;

		const culled = 1u << 31u;
		const never_hidden = 1u << 26u;
		// As in tinyecs::mesh_culling_mark: what the vertex shader makes of the same numbers may be as far off.
		const rounding = 4e-6;

		// Whether each point of its box is behind something, wherever a pixel may show it. If in doubt it is not.
		fn is_hidden(place: u32) -> bool {
			let group = bounds[place].group;
			if ((group & culled) == 0 || (group & never_hidden) != 0) {
				return false;
			}
			let world = worlds[place];
			let x = world[0].xyz;
			let y = vec3f(world[0].w, world[1].xy);
			let z = vec3f(world[1].zw, world[2].x);
			let origin = world[2].yzw;
			let c = bounds[place].center;
			let h = bounds[place].half_extents;
			let m = hidden.clip_from_world;
			let middle = m * vec4f(x * c.x + y * c.y + z * c.z + origin, 1);
			let x_axis = m * vec4f(x * h.x, 0);
			let y_axis = m * vec4f(y * h.y, 0);
			let z_axis = m * vec4f(z * h.z, 0);
			// Of the numbers before they were added: together they may be small.
			let size = abs(x) * (abs(c.x) + h.x) + abs(y) * (abs(c.y) + h.y) + abs(z) * (abs(c.z) + h.z) + abs(origin);
			let error = (abs(m[0]) * size.x + abs(m[1]) * size.y + abs(m[2]) * size.z + abs(m[3])) * rounding;

			var low = vec2f(1e30);
			var high = vec2f(-1e30);
			var nearest = -1e30;
			for (var i = 0u; i < 8; i++) {
				let corner = middle + select(-x_axis, x_axis, (i & 1u) != 0) + select(-y_axis, y_axis, (i & 2u) != 0) + select(-z_axis, z_axis, (i & 4u) != 0);
				let near = corner.w - error.w;
				// Beside the camera or behind it.
				if (!(near > 0)) {
					return false;
				}
				let far = corner.w + error.w;
				low = min(low, min((corner.xy - error.xy) / near, (corner.xy - error.xy) / far));
				high = max(high, max((corner.xy + error.xy) / near, (corner.xy + error.xy) / far));
				nearest = max(nearest, max((corner.z + error.z) / near, (corner.z + error.z) / far));
			}

			// The pixels that it may reach. A GPU puts corners on places a 256th of a pixel apart.
			let edge = hidden.size.xy - 1;
			let first = vec2u(clamp(floor((vec2f(low.x, -high.y) * 0.5 + 0.5) * hidden.size.xy - 0.1), vec2f(0), edge));
			let last = vec2u(clamp(floor((vec2f(high.x, -low.y) * 0.5 + 0.5) * hidden.size.xy + 0.1), vec2f(0), edge));
			let span = last - first;
			// Where it reaches over 3 squares at most.
			let level = min(max(firstLeadingBit(max(max(span.x, span.y), 1)), 1) - 1, hidden.levels - 1);
			let from_square = first >> vec2u(level + 1);
			let to_square = last >> vec2u(level + 1);
			let rows = hidden.level[level];
			var farthest = 1.0;
			for (var row = from_square.y; row <= to_square.y; row++) {
				for (var column = from_square.x; column <= to_square.x; column++) {
					farthest = min(farthest, pyramid[rows.x + row * rows.y + column]);
				}
			}
			return nearest + abs(nearest) * 1e-5 < farthest;
		}

		@compute @workgroup_size(64) fn compute(@builtin(global_invocation_id) id: vec3u) {
			let word = id.x;
			if (word >= hidden.words) {
				return;
			}
		#ifdef LATE
			let seen = late[word];
		#else
			let seen = bits[hidden.first_word + word];
		#endif
			var shown = seen;
			for (var left = seen; left != 0; left &= left - 1) {
				let i = firstTrailingBit(left);
				if (is_hidden(word * 32 + i)) {
					shown &= ~(1u << i);
				}
			}
		#ifdef LATE
			late[word] = shown & ~bits[hidden.first_word + word];
			late[hidden.words + word] = shown;
		#else
			late[word] = seen;
			bits[hidden.first_word + word] = shown;
		#endif
		}
		""";
}

internal sealed partial class GpuCulling
{
	private BindGroupLayoutId _hideLayout, _halvesLayout, _depthLayout, _samplesLayout;
	private ComputeKey _early, _late, _halves, _fromDepth, _fromSamples;
	private ComputePipelineId _earlyReady, _lateReady;
	// What began in this frame, and of which view it is.
	private readonly List<(CullBuffers Buffers, int View)> _hiding = [];
	// The cameras for which the GPU refused something.
	private readonly HashSet<ulong> _refusedHiding = [];

	/// <summary>Whether <see cref="OcclusionCulling"/> can do something: not when the CPU culls.</summary>
	public bool CanHide => _settings.Mode != CullingMode.Never && !_isRefused && _device.DrawsIndirectly && _device.CanPrepass;

	/// <summary>Whether that failed for a camera. It is not tried again before the component was gone.</summary>
	public bool IsHidingRefused(ulong camera) => _refusedHiding.Contains(camera);

	/// <summary>In each frame, with the cameras that have the component.</summary>
	public void ForgetRefused(Query<Empty, With<OcclusionCulling>> hiding)
	{
		// Not with RemoveWhere: its lambda is allocated in each frame.
		foreach (var camera in _refusedHiding)
		{
			if (!hiding.Contains(camera))
				_refusedHiding.Remove(camera);
		}
	}

	private void AddHiding(Assets<Shader> shaders)
	{
		if (!_device.CanPrepass)
			return;
		var hide = shaders.Add(new() { ImportName = "tinyecs::occlusion_culling", Source = PyramidShader.Hide });
		var make = shaders.Add(new() { ImportName = "tinyecs::depth_pyramid", Source = PyramidShader.Make });
		_early = new(hide, 0, -1);
		_halves = new(make, 0, -1);
	}

	// Made for the first camera that has it.
	private void MakeHiding()
	{
		if (_hideLayout.IsNotNull)
			return;
		_hideLayout = _device.CreateLayout("occlusion culling",
		[
			new(0, BindingKind.Uniform, ShaderStages.Compute, HiddenView.UsedSize, HasOffset: true), new(1, BindingKind.Storage, ShaderStages.Compute), new(2, BindingKind.Storage, ShaderStages.Compute),
			new(3, BindingKind.StorageWrite, ShaderStages.Compute), new(4, BindingKind.StorageWrite, ShaderStages.Compute), new(5, BindingKind.Storage, ShaderStages.Compute),
		]);
		BindingLayout step = new(0, BindingKind.Uniform, ShaderStages.Compute, PyramidShader.StepSize, HasOffset: true), pyramid = new(1, BindingKind.StorageWrite, ShaderStages.Compute);
		_halvesLayout = _device.CreateLayout("depth pyramid", [step, pyramid]);
		_depthLayout = _device.CreateLayout("depth pyramid of depth", [step, pyramid, new(2, BindingKind.DepthTexture, ShaderStages.Compute)]);
		_samplesLayout = _device.CreateLayout("depth pyramid of samples", [step, pyramid, new(2, BindingKind.MultisampledDepthTexture, ShaderStages.Compute)]);
		_early = _early with { Layout = _pipelines.AddLayout([_hideLayout]) };
		_late = _early with { Defines = _pipelines.AddDefines(["LATE"]) };
		_halves = _halves with { Layout = _pipelines.AddLayout([_halvesLayout]) };
		_fromDepth = _halves with { Defines = _pipelines.AddDefines(["FIRST"]), Layout = _pipelines.AddLayout([_depthLayout]) };
		_fromSamples = _halves with { Defines = _pipelines.AddDefines(["FIRST", "SAMPLES"]), Layout = _pipelines.AddLayout([_samplesLayout]) };
	}

	/// <summary>In each frame before the others: forgets what the last one began.</summary>
	public void BeginFrame() => _hiding.Clear();

	/// <summary>What a camera with <see cref="OcclusionCulling"/> needs, or null when the GPU refuses it, which is reported.</summary>
	/// <param name="camera">Its entity.</param>
	/// <param name="pyramid">What the camera has.</param>
	/// <param name="size">Of its picture.</param>
	/// <param name="depth">That of its prepass.</param>
	/// <param name="samples">Of the depth.</param>
	public DepthPyramid? PyramidOf(ulong camera, DepthPyramid? pyramid, (int, int) size, TextureViewId depth, int samples)
	{
		if (pyramid?.Size != size)
		{
			pyramid?.Dispose();
			pyramid = null;
		}
		if (!CanHide)
		{
			pyramid?.Dispose();
			return null;
		}
		MakeHiding();
		pyramid ??= new(_device, _halvesLayout, size);
		if (pyramid.TryBind(samples > 1 ? _samplesLayout : _depthLayout, depth) && _pipelines.TryGet(_early, out _earlyReady) && _pipelines.TryGet(_late, out _lateReady) && _pipelines.TryGet(_halves, out _)
			&& _pipelines.TryGet(samples > 1 ? _fromSamples : _fromDepth, out _))
			return pyramid;
		pyramid.Dispose();
		RefuseHiding(camera);
		return null;
	}

	private void RefuseHiding(ulong camera)
	{
		_refusedHiding.Add(camera);
		_device.Errors.Add("mesh culling", $"The GPU refused what {nameof(OcclusionCulling)} needs: until a camera gets it anew, what is hidden is drawn for it too.");
	}

	/// <summary>As <see cref="TryBegin"/>, and after it said yes: whether what a camera draws of the table is found once more, without what is hidden.</summary>
	/// <param name="late">Gets that: first what the prepass draws late, then all that the camera draws.</param>
	/// <param name="buffers">Those of the table: <see cref="Run"/> leaves in them for this camera what the prepass draws first.</param>
	/// <param name="table">The table.</param>
	/// <param name="number">The number of the camera among the views of the table.</param>
	/// <param name="view">That among those of the frame.</param>
	/// <param name="cameras">How many of the two in <paramref name="late"/> get <see cref="MeshTable.Before"/> too.</param>
	/// <param name="camera">Its entity.</param>
	/// <param name="pyramid">Of the camera.</param>
	public bool TryHide(CullBuffers late, CullBuffers buffers, MeshTable table, int number, int view, int cameras, ulong camera, DepthPyramid pyramid)
	{
		if (IsHidingRefused(camera) || !HasRoom(table, 2, cameras))
			return false;
		if (!late.TryReserve(table, 2, cameras, _settings.MostResults, _layouts, default) || !late.TryBindHidden(buffers, _hideLayout, number, pyramid))
		{
			late.Dispose();
			RefuseHiding(camera);
			return false;
		}
		_hiding.Add((late, view));
		return true;
	}

	/// <summary>Whether something of the frame was found for a camera with <see cref="TryHide"/>.</summary>
	public bool Hides(int view)
	{
		foreach (var (_, of) in _hiding)
		{
			if (of == view)
				return true;
		}
		return false;
	}

	// After step 1, for all of the frame.
	private void HideEarly(ComputeEncoder pass)
	{
		if (_hiding.Count == 0)
			return;
		pass.SetPipeline(_earlyReady);
		foreach (var (buffers, _) in _hiding)
			buffers.DispatchHidden(pass, isLate: false);
	}

	/// <summary>Within the schedule of a camera, once the prepass has drawn what the last frame did not hide: finds the rest by the depth of that.</summary>
	public void HideLate(int view, in PrepassView prepass)
	{
		_pipelines.TryGet(prepass.Samples > 1 ? _fromSamples : _fromDepth, out var first);
		_pipelines.TryGet(_halves, out var rest);
		var pass = _device.BeginComputePass("occlusion culling");
		prepass.Record.Pyramid!.Make(pass, first, rest);
		pass.SetPipeline(_lateReady);
		foreach (var (buffers, of) in _hiding)
		{
			if (of == view)
				buffers.DispatchHidden(pass, isLate: true);
		}
		for (var step = 1; step < Steps; step++)
		{
			pass.SetPipeline(_ready[step]);
			foreach (var (buffers, of) in _hiding)
			{
				if (of == view)
					buffers.Dispatch(pass, step);
			}
		}
		pass.End();
	}

	private void ReleaseHiding()
	{
		_device.Release(_hideLayout);
		_device.Release(_halvesLayout);
		_device.Release(_depthLayout);
		_device.Release(_samplesLayout);
		(_hideLayout, _halvesLayout, _depthLayout, _samplesLayout) = (default, default, default, default);
	}
}
