using System.Runtime.CompilerServices;

namespace TinyEcs.Bevy.Render;

/// <summary>The side of a triangle that is not drawn. Its front is where its corners go round counter-clockwise.</summary>
public enum CullMode : byte
{
	/// <summary>Both sides are drawn.</summary>
	None,
	/// <summary>Only the back is drawn.</summary>
	Front,
	/// <summary>Only the front is drawn.</summary>
	Back,
}

/// <summary>What a pipeline is made from. The numbers are places in tables of <see cref="PipelineCache"/>.</summary>
/// <param name="Vertex">Its <c>@vertex fn vertex</c>.</param>
/// <param name="Fragment">Its <c>@fragment fn fragment</c>; <c>default</c> for none, with <see cref="BlendMode.DepthOnly"/>.</param>
/// <param name="Defines">From <see cref="PipelineCache.AddDefines"/>; 0 for none.</param>
/// <param name="VertexLayout">From <see cref="PipelineCache.AddLayout"/>.</param>
/// <param name="Format">Format of the colour target; <see cref="TextureFormat.None"/> without one.</param>
/// <param name="Samples">Samples per pixel of the targets.</param>
/// <param name="Blend">How it blends and uses depth.</param>
/// <param name="Cull">The side that is not drawn.</param>
/// <param name="Mirrored">Whether what is drawn is mirrored: its fronts go round clockwise then.</param>
/// <param name="DepthBias">Steps of depth that it is moved towards the camera.</param>
/// <param name="ClampsDepth">As <see cref="PipelineDescriptor.ClampsDepth"/>.</param>
/// <param name="Second">As <see cref="PipelineDescriptor.SecondFormat"/>.</param>
/// <param name="Lines">As <see cref="PipelineDescriptor.Lines"/>.</param>
internal readonly record struct PipelineKey(Handle<Shader> Vertex, Handle<Shader> Fragment, int Defines, int VertexLayout, TextureFormat Format, int Samples, BlendMode Blend,
	CullMode Cull = CullMode.None, bool Mirrored = false, int DepthBias = 0, bool ClampsDepth = false, TextureFormat Second = TextureFormat.None, bool Lines = false);

/// <summary>As <see cref="PipelineKey"/>, for a compute shader.</summary>
/// <param name="Shader">Its <c>@compute fn compute</c>.</param>
/// <param name="Defines">From <see cref="PipelineCache.AddDefines"/>; 0 for none.</param>
/// <param name="Layout">From <see cref="PipelineCache.AddLayout"/>, without vertex buffers.</param>
internal readonly record struct ComputeKey(Handle<Shader> Shader, int Defines, int Layout);

/// <summary>Resource of the render app: builds each pipeline when it is first asked for, and again when a shader of it changes.</summary>
internal sealed class PipelineCache(RenderDevice device) : IDisposable
{
	/// <summary>Format of the depth buffer.</summary>
	public const TextureFormat DepthFormat = TextureFormat.Depth32Float;

	private sealed class Entry
	{
		public PipelineId Pipeline;
		// Instead of the other, for a ComputeKey.
		public ComputePipelineId Compute;
		// Built or tried: a failed one waits for a change of a shader.
		public bool Tried;
		public readonly HashSet<string> Imports = [];
	}

	private readonly Dictionary<PipelineKey, Entry> _pipelines = [];
	private readonly Dictionary<ComputeKey, Entry> _computes = [];
	private readonly Dictionary<Handle<Shader>, (string Source, string? ImportName)> _shaders = [];
	private readonly Dictionary<string, string> _imports = [];
	private readonly List<string[]> _defines = [[]];
	private readonly Dictionary<(Handle<Shader> Shader, int Defines), bool> _returning = [];
	private readonly List<(BindGroupLayoutId[] Groups, VertexBuffer[] Buffers)> _layouts = [];

	/// <summary>Number of pipelines, those that failed included.</summary>
	public int Count => _pipelines.Count + _computes.Count;

	/// <summary>Adds a set of names for <c>#ifdef</c>; the result goes into <see cref="PipelineKey.Defines"/>.</summary>
	public int AddDefines(params string[] defines)
	{
		_defines.Add(defines);
		return _defines.Count - 1;
	}

	/// <summary>Adds the bind groups and vertex buffers of a pipeline; the result goes into <see cref="PipelineKey.VertexLayout"/>.</summary>
	/// <param name="groups">From <c>@group(0)</c>, which is <see cref="ViewUniforms.Layout"/> in a camera's pass. They stay the caller's.</param>
	/// <param name="buffers">From vertex buffer 0.</param>
	public int AddLayout(BindGroupLayoutId[] groups, params VertexBuffer[] buffers)
	{
		_layouts.Add((groups, buffers));
		return _layouts.Count - 1;
	}

	/// <summary>False when a shader of it is missing or failed, which was reported: what needs it is skipped.</summary>
	public bool TryGet(in PipelineKey key, out PipelineId pipeline)
	{
		if (!_pipelines.TryGetValue(key, out var entry))
			_pipelines.Add(key, entry = new());
		if (!entry.Tried)
		{
			entry.Tried = true;
			entry.Pipeline = Build(key, entry.Imports);
		}
		pipeline = entry.Pipeline;
		return pipeline.IsNotNull;
	}

	/// <summary>As the other, for a compute shader. Only when <see cref="RenderDevice.CanCompute"/>.</summary>
	[OverloadResolutionPriority(-1)] // TryGet(new(...), out var pipeline) means the other
	public bool TryGet(in ComputeKey key, out ComputePipelineId pipeline)
	{
		if (!_computes.TryGetValue(key, out var entry))
			_computes.Add(key, entry = new());
		if (!entry.Tried)
		{
			entry.Tried = true;
			entry.Compute = Build(key, entry.Imports);
		}
		pipeline = entry.Compute;
		return pipeline.IsNotNull;
	}

	/// <summary>
	/// Whether the <c>fragment</c> of a shader returns something. A GPU may take one that does not for a pass with colours, and write anything. True for a shader that is
	/// missing or cannot be put together: <see cref="TryGet"/> says so.
	/// </summary>
	public bool ReturnsSomething(Handle<Shader> shader, int defines)
	{
		if (_returning.TryGetValue((shader, defines), out var returns))
			return returns;
		returns = true;
		if (_shaders.TryGetValue(shader, out var found))
		{
			try
			{
				returns = ShaderPreprocessor.ReturnsSomething(ShaderPreprocessor.Process(found.Source, _imports, _defines[defines]), "fragment");
			}
			catch (InvalidDataException) { }
		}
		_returning.Add((shader, defines), returns);
		return returns;
	}

	public void Prepare(ExtractedAssets<Shader> extracted)
	{
		if (extracted.Changed.Count == 0 && extracted.Removed.Count == 0)
			return;
		_returning.Clear();

		foreach (var handle in extracted.Removed)
		{
			if (_shaders.Remove(handle, out var old))
				Forget(handle, old.ImportName);
			// No pass of this frame has begun, and those of the last were sent. No other shader gets its handle.
			foreach (var key in _pipelines.Keys)
			{
				if (key.Vertex == handle || key.Fragment == handle)
					_pipelines.Remove(key);
			}
			foreach (var key in _computes.Keys)
			{
				if (key.Shader == handle)
					_computes.Remove(key);
			}
		}
		for (var i = 0; i < extracted.Changed.Count; i++)
		{
			var (handle, shader) = (extracted.Changed[i], extracted.Values[i]);
			if (_shaders.TryGetValue(handle, out var old))
				Forget(handle, old.ImportName);
			_shaders[handle] = (shader.Source, shader.ImportName);
			Forget(handle, shader.ImportName);
		}

		_imports.Clear();
		foreach (var (source, name) in _shaders.Values)
		{
			if (name is not null)
				_imports[name] = source;
		}
	}

	public void Dispose()
	{
		foreach (var entry in _pipelines.Values)
			Release(entry);
		foreach (var entry in _computes.Values)
			Release(entry);
		_pipelines.Clear();
		_computes.Clear();
	}

	// Every pipeline made from the shader is made again when next asked for.
	private void Forget(Handle<Shader> shader, string? import)
	{
		foreach (var (key, entry) in _pipelines)
		{
			if (key.Vertex == shader || key.Fragment == shader || (import is not null && entry.Imports.Contains(import)))
				Release(entry);
		}
		foreach (var (key, entry) in _computes)
		{
			if (key.Shader == shader || (import is not null && entry.Imports.Contains(import)))
				Release(entry);
		}
	}

	private void Release(Entry entry)
	{
		device.Release(entry.Pipeline);
		device.Release(entry.Compute);
		(entry.Pipeline, entry.Compute) = (default, default);
		entry.Tried = false;
	}

	private PipelineId Build(in PipelineKey key, HashSet<string> imports)
	{
		imports.Clear();
		// A shader that is not there, as any missing asset, draws nothing and is no error.
		var hasFragment = key.Fragment != default || key.Blend != BlendMode.DepthOnly;
		if (!_shaders.ContainsKey(key.Vertex) || hasFragment && !_shaders.ContainsKey(key.Fragment))
			return default;
		var (groups, buffers) = _layouts[key.VertexLayout];
		if (!HasLayouts(groups, hasFragment ? key.Fragment : key.Vertex))
			return default;

		var isOne = !hasFragment || key.Fragment == key.Vertex;
		var vertex = Stage(key.Vertex, key.Defines, imports);
		var fragment = isOne ? vertex : Stage(key.Fragment, key.Defines, imports);
		if (vertex is not { } first || fragment is not { } second)
			return default;
		if (!hasFragment)
			second = default;
		return device.CreatePipeline(isOne ? $"pipeline of {first.Label}" : $"pipeline of {first.Label} and {second.Label}",
			new(first, second, groups, buffers, key.Format, key.Samples, key.Blend, key.Cull, key.Mirrored, key.DepthBias, key.ClampsDepth, SecondFormat: key.Second, Lines: key.Lines));
	}

	private ComputePipelineId Build(in ComputeKey key, HashSet<string> imports)
	{
		imports.Clear();
		if (!_shaders.ContainsKey(key.Shader))
			return default;
		var groups = _layouts[key.Layout].Groups;
		return HasLayouts(groups, key.Shader) && Stage(key.Shader, key.Defines, imports) is { } shader
			? device.CreateComputePipeline($"pipeline of {shader.Label}", new(shader, groups))
			: default;
	}

	// Whether none of the groups lacks its layout, which is reported.
	private bool HasLayouts(BindGroupLayoutId[] groups, Handle<Shader> shader)
	{
		if (!groups.Contains(default))
			return true;
		device.Errors.Add($"pipeline of {Name(shader)}", "a bind group of it has no layout: it failed, or was not built before AddLayout");
		return false;
	}

	/// <summary>What a shader is called in errors. It is there.</summary>
	public string Name(Handle<Shader> shader) => $"shader {_shaders[shader].ImportName ?? $"{shader.Index} (generation {shader.Generation})"}";

	// Null when it cannot be put together, which was reported.
	private ShaderStage? Stage(Handle<Shader> shader, int defines, HashSet<string> imports)
	{
		var name = Name(shader);
		var (source, importName) = _shaders[shader];
		// Of its own: an import is expanded once in each shader.
		var included = new HashSet<string>();
		try
		{
			return new(name, importName, ShaderPreprocessor.Process(source, _imports, _defines[defines], included), _defines[defines]);
		}
		catch (InvalidDataException e)
		{
			device.Errors.Add(name, e);
			return null;
		}
		finally
		{
			imports.UnionWith(included);
		}
	}
}
