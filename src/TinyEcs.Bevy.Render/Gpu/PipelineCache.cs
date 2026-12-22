using System.Text;
using WebGPU;
using static WebGPU.WebGPU;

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
/// <param name="Fragment">Its <c>@fragment fn fragment</c>.</param>
/// <param name="Defines">From <see cref="PipelineCache.AddDefines"/>; 0 for none.</param>
/// <param name="VertexLayout">From <see cref="PipelineCache.AddLayout"/>.</param>
/// <param name="Format">Format of the colour target.</param>
/// <param name="Samples">Samples per pixel of the targets.</param>
/// <param name="Blend">One of the constants of <see cref="PipelineCache"/>: how it blends and uses depth.</param>
/// <param name="Cull">The side that is not drawn.</param>
/// <param name="Mirrored">Whether what is drawn is mirrored: its fronts go round clockwise then.</param>
/// <param name="DepthBias">Steps of depth that it is moved towards the camera.</param>
internal readonly record struct PipelineKey(Handle<Shader> Vertex, Handle<Shader> Fragment, int Defines, int VertexLayout, WGPUTextureFormat Format, int Samples, int Blend,
	CullMode Cull = CullMode.None, bool Mirrored = false, int DepthBias = 0);

/// <summary>One vertex buffer of a pipeline.</summary>
internal readonly record struct VertexBuffer(int Stride, WGPUVertexStepMode Step, WGPUVertexAttribute[] Attributes);

/// <summary>Resource of the render app: builds each pipeline when it is first asked for, and again when a shader of it changes.</summary>
internal sealed unsafe class PipelineCache(RenderDevice device) : IDisposable
{
	/// <summary>Values of <see cref="PipelineKey.Blend"/>.</summary>
	public const int
		/// <summary>Covers what is below; tests and writes depth. For the opaque and alpha mask phases.</summary>
		Opaque = 0,
		/// <summary>Premultiplied alpha; tests depth. For the transparent phase.</summary>
		BlendWithDepth = 1,
		/// <summary>Premultiplied alpha, in a pass without a depth buffer.</summary>
		Blend = 2,
		/// <summary>Covers what is below, in a pass without a depth buffer.</summary>
		Replace = 3,
		/// <summary>As <see cref="BlendWithDepth"/>, for a shader that returns straight alpha; what is drawn is premultiplied all the same.</summary>
		BlendStraightWithDepth = 4;

	/// <summary>Format of the depth buffer.</summary>
	public const WGPUTextureFormat DepthFormat = WGPUTextureFormat.Depth32Float;

	private sealed class Entry
	{
		public WGPURenderPipeline Pipeline;
		// Built or tried: a failed one waits for a change of a shader.
		public bool Tried;
		public readonly HashSet<string> Imports = [];
	}

	private readonly Dictionary<PipelineKey, Entry> _pipelines = [];
	private readonly Dictionary<Handle<Shader>, (string Source, string? ImportName)> _shaders = [];
	private readonly Dictionary<string, string> _imports = [];
	private readonly List<string[]> _defines = [[]];
	private readonly List<(WGPUBindGroupLayout[] Groups, VertexBuffer[] Buffers)> _layouts = [];

	/// <summary>Number of pipelines, those that failed included.</summary>
	public int Count => _pipelines.Count;

	/// <summary>Adds a set of names for <c>#ifdef</c>; the result goes into <see cref="PipelineKey.Defines"/>.</summary>
	public int AddDefines(params string[] defines)
	{
		_defines.Add(defines);
		return _defines.Count - 1;
	}

	/// <summary>Adds the bind groups and vertex buffers of a pipeline; the result goes into <see cref="PipelineKey.VertexLayout"/>.</summary>
	/// <param name="groups">From <c>@group(0)</c>, which is <see cref="ViewUniforms.Layout"/> in a camera's pass. They stay the caller's.</param>
	/// <param name="buffers">From vertex buffer 0.</param>
	public int AddLayout(WGPUBindGroupLayout[] groups, params VertexBuffer[] buffers)
	{
		_layouts.Add((groups, buffers));
		return _layouts.Count - 1;
	}

	/// <summary>False when a shader of it is missing or failed, which was reported: what needs it is skipped.</summary>
	public bool TryGet(in PipelineKey key, out WGPURenderPipeline pipeline)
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

	public void Prepare(ExtractedAssets<Shader> extracted)
	{
		if (extracted.Changed.Count == 0 && extracted.Removed.Count == 0)
			return;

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
		_pipelines.Clear();
	}

	// Every pipeline made from the shader is made again when next asked for.
	private void Forget(Handle<Shader> shader, string? import)
	{
		foreach (var (key, entry) in _pipelines)
		{
			if (key.Vertex == shader || key.Fragment == shader || (import is not null && entry.Imports.Contains(import)))
				Release(entry);
		}
	}

	private static void Release(Entry entry)
	{
		if (entry.Pipeline.IsNotNull)
			wgpuRenderPipelineRelease(entry.Pipeline);
		entry.Pipeline = default;
		entry.Tried = false;
	}

	private WGPURenderPipeline Build(in PipelineKey key, HashSet<string> imports)
	{
		imports.Clear();
		// A shader that is not there, as any missing asset, draws nothing and is no error.
		if (!_shaders.ContainsKey(key.Vertex) || !_shaders.ContainsKey(key.Fragment))
			return default;
		foreach (var group in _layouts[key.VertexLayout].Groups)
		{
			if (!group.IsNull)
				continue;
			device.Errors.Add($"pipeline of {Name(key.Fragment)}", "a bind group of it has no layout: it failed, or was not built before AddLayout");
			return default;
		}

		var vertex = Module(key.Vertex, key.Defines, imports);
		var fragment = key.Fragment == key.Vertex ? vertex : Module(key.Fragment, key.Defines, imports);
		var pipeline = vertex.IsNotNull && fragment.IsNotNull ? Build(key, vertex, fragment) : default;

		if (vertex.IsNotNull)
			wgpuShaderModuleRelease(vertex);
		if (fragment.IsNotNull && key.Fragment != key.Vertex)
			wgpuShaderModuleRelease(fragment);
		return pipeline;
	}

	private string Name(Handle<Shader> shader) => $"shader {_shaders[shader].ImportName ?? $"{shader.Index} (generation {shader.Generation})"}";

	private WGPUShaderModule Module(Handle<Shader> shader, int defines, HashSet<string> imports)
	{
		var name = Name(shader);
		byte[] source;
		// Of its own: an import is expanded once in each shader.
		var included = new HashSet<string>();
		try
		{
			source = Encoding.UTF8.GetBytes(ShaderPreprocessor.Process(_shaders[shader].Source, _imports, _defines[defines], included));
		}
		catch (InvalidDataException e)
		{
			device.Errors.Add(name, e);
			return default;
		}
		finally
		{
			imports.UnionWith(included);
		}

		var label = Encoding.UTF8.GetBytes(name);
		fixed (byte* code = source)
		fixed (byte* text = label)
		{
			WGPUShaderSourceWGSL wgsl = new() { chain = new() { sType = WGPUSType.ShaderSourceWGSL }, code = new(code, source.Length) };
			WGPUShaderModuleDescriptor descriptor = new() { nextInChain = &wgsl.chain, label = new(text, label.Length) };
			// The message quotes the line at fault: its number counts the lines of the imports too.
			var began = device.Errors.Begin(name);
			var module = wgpuDeviceCreateShaderModule(device.Device, &descriptor);
			if (device.Errors.End(began))
				return module;
			wgpuShaderModuleRelease(module);
			return default;
		}
	}

	private WGPURenderPipeline Build(in PipelineKey key, WGPUShaderModule vertex, WGPUShaderModule fragment)
	{
		var name = key.Vertex == key.Fragment ? $"pipeline of {Name(key.Vertex)}" : $"pipeline of {Name(key.Vertex)} and {Name(key.Fragment)}";
		var label = Encoding.UTF8.GetBytes(name);
		var (groups, buffers) = _layouts[key.VertexLayout];

		var attributeCount = 0;
		foreach (var buffer in buffers)
			attributeCount += buffer.Attributes.Length;
		var attributes = stackalloc WGPUVertexAttribute[attributeCount];
		var layouts = stackalloc WGPUVertexBufferLayout[buffers.Length];
		var next = attributes;
		for (var i = 0; i < buffers.Length; i++)
		{
			var buffer = buffers[i];
			layouts[i] = new() { stepMode = buffer.Step, arrayStride = (ulong)buffer.Stride, attributeCount = (nuint)buffer.Attributes.Length, attributes = next };
			foreach (var attribute in buffer.Attributes)
				*next++ = attribute;
		}

		WGPUBlendComponent over = new() { operation = WGPUBlendOperation.Add, srcFactor = WGPUBlendFactor.One, dstFactor = WGPUBlendFactor.OneMinusSrcAlpha };
		WGPUBlendState blend = new() { color = over, alpha = over };
		if (key.Blend == BlendStraightWithDepth)
			blend.color.srcFactor = WGPUBlendFactor.SrcAlpha;
		WGPUStencilFaceState stencil = new()
		{
			compare = WGPUCompareFunction.Always, failOp = WGPUStencilOperation.Keep, depthFailOp = WGPUStencilOperation.Keep, passOp = WGPUStencilOperation.Keep,
		};
		WGPUDepthStencilState depth = new()
		{
			format = DepthFormat,
			depthWriteEnabled = key.Blend == Opaque ? WGPUOptionalBool.True : WGPUOptionalBool.False,
			depthCompare = WGPUCompareFunction.GreaterEqual,
			depthBias = key.DepthBias,
			stencilFront = stencil,
			stencilBack = stencil,
		};

		fixed (byte* text = label)
		fixed (byte* vertexEntry = "vertex"u8, fragmentEntry = "fragment"u8)
		fixed (WGPUBindGroupLayout* bindGroups = groups)
		{
			var began = device.Errors.Begin(name);
			WGPUPipelineLayoutDescriptor layoutDescriptor = new() { bindGroupLayoutCount = (nuint)groups.Length, bindGroupLayouts = bindGroups };
			var layout = wgpuDeviceCreatePipelineLayout(device.Device, &layoutDescriptor);

			WGPUColorTargetState target = new()
			{
				format = key.Format,
				blend = key.Blend is Blend or BlendWithDepth or BlendStraightWithDepth ? &blend : null,
				writeMask = WGPUColorWriteMask.All,
			};
			WGPUFragmentState fragmentState = new() { module = fragment, entryPoint = new(fragmentEntry, "fragment"u8.Length), targetCount = 1, targets = &target };
			WGPURenderPipelineDescriptor descriptor = new()
			{
				label = new(text, label.Length),
				layout = layout,
				vertex = new() { module = vertex, entryPoint = new(vertexEntry, "vertex"u8.Length), bufferCount = (nuint)buffers.Length, buffers = layouts },
				primitive = new()
				{
					topology = WGPUPrimitiveTopology.TriangleList,
					frontFace = key.Mirrored ? WGPUFrontFace.CW : WGPUFrontFace.CCW,
					cullMode = key.Cull switch { CullMode.Front => WGPUCullMode.Front, CullMode.Back => WGPUCullMode.Back, _ => WGPUCullMode.None },
				},
				depthStencil = key.Blend is Opaque or BlendWithDepth or BlendStraightWithDepth ? &depth : null,
				multisample = new() { count = (uint)key.Samples, mask = ~0u },
				fragment = &fragmentState,
			};
			var pipeline = wgpuDeviceCreateRenderPipeline(device.Device, &descriptor);
			wgpuPipelineLayoutRelease(layout);
			if (device.Errors.End(began))
				return pipeline;
			wgpuRenderPipelineRelease(pipeline);
			return default;
		}
	}
}
