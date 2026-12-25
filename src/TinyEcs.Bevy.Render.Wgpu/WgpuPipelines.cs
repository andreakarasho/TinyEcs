using System.Text;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>Makes the pipelines of a <see cref="WgpuDevice"/>.</summary>
internal static unsafe class WgpuPipelines
{
	/// <summary>Null when a shader or the pipeline was refused, which was reported.</summary>
	public static WGPURenderPipeline Make(WgpuDevice device, string label, in PipelineDescriptor pipeline)
	{
		var hasFragment = pipeline.Fragment.Source is not null;
		var isOne = (pipeline.Vertex.Label, pipeline.Vertex.Source) == (pipeline.Fragment.Label, pipeline.Fragment.Source);
		var vertex = Module(device, pipeline.Vertex);
		var fragment = isOne ? vertex : hasFragment ? Module(device, pipeline.Fragment) : default;
		var made = vertex.IsNotNull && (fragment.IsNotNull || !hasFragment) ? Make(device, label, pipeline, vertex, fragment) : default;

		if (vertex.IsNotNull)
			wgpuShaderModuleRelease(vertex);
		if (fragment.IsNotNull && !isOne)
			wgpuShaderModuleRelease(fragment);
		return made;
	}

	/// <summary>The same, for a compute shader.</summary>
	public static WGPUComputePipeline Make(WgpuDevice device, string label, in ComputePipelineDescriptor pipeline)
	{
		var module = Module(device, pipeline.Shader);
		if (module.IsNull)
			return default;
		var name = stackalloc byte[WgpuDevice.LabelSize];
		fixed (byte* entry = "compute"u8)
		{
			var began = device.Calls.Begin(label);
			var layout = Layout(device, pipeline.Groups);
			WGPUComputePipelineDescriptor descriptor = new()
			{
				label = WgpuDevice.Label(label, name),
				layout = layout,
				compute = new() { module = module, entryPoint = new(entry, "compute"u8.Length) },
			};
			var made = wgpuDeviceCreateComputePipeline(device.Device, &descriptor);
			wgpuPipelineLayoutRelease(layout);
			wgpuShaderModuleRelease(module);
			if (device.Calls.End(began))
				return made;
			wgpuComputePipelineRelease(made);
			return default;
		}
	}

	private static WGPUPipelineLayout Layout(WgpuDevice device, BindGroupLayoutId[] layouts)
	{
		var groups = stackalloc WGPUBindGroupLayout[layouts.Length];
		for (var i = 0; i < layouts.Length; i++)
			groups[i] = WgpuDevice.Native(layouts[i]);
		WGPUPipelineLayoutDescriptor descriptor = new() { bindGroupLayoutCount = (nuint)layouts.Length, bindGroupLayouts = groups };
		return wgpuDeviceCreatePipelineLayout(device.Device, &descriptor);
	}

	private static WGPUShaderModule Module(WgpuDevice device, in ShaderStage stage)
	{
		var source = Encoding.UTF8.GetBytes(stage.Source);
		// DXC takes it for the name of a file, and refuses one with "::".
		var label = Encoding.UTF8.GetBytes(stage.Label.Replace("::", " "));
		fixed (byte* code = source)
		fixed (byte* text = label)
		{
			WGPUShaderSourceWGSL wgsl = new() { chain = new() { sType = WGPUSType.ShaderSourceWGSL }, code = new(code, source.Length) };
			WGPUShaderModuleDescriptor descriptor = new() { nextInChain = &wgsl.chain, label = new(text, label.Length) };
			// The message quotes the line at fault: its number counts the lines of the imports too.
			var began = device.Calls.Begin(stage.Label);
			var module = wgpuDeviceCreateShaderModule(device.Device, &descriptor);
			if (device.Calls.End(began))
				return module;
			wgpuShaderModuleRelease(module);
			return default;
		}
	}

	private static WGPURenderPipeline Make(WgpuDevice device, string label, in PipelineDescriptor pipeline, WGPUShaderModule vertex, WGPUShaderModule fragment)
	{
		var name = Encoding.UTF8.GetBytes(label);
		var buffers = pipeline.Buffers;

		var attributeCount = 0;
		foreach (var buffer in buffers)
			attributeCount += buffer.Attributes.Length;
		var attributes = stackalloc WGPUVertexAttribute[attributeCount];
		var layouts = stackalloc WGPUVertexBufferLayout[buffers.Length];
		var next = attributes;
		for (var i = 0; i < buffers.Length; i++)
		{
			var buffer = buffers[i];
			layouts[i] = new() { stepMode = buffer.PerInstance ? WGPUVertexStepMode.Instance : WGPUVertexStepMode.Vertex, arrayStride = (ulong)buffer.Stride, attributeCount = (nuint)buffer.Attributes.Length, attributes = next };
			foreach (var attribute in buffer.Attributes)
				*next++ = new(Format(attribute.Format), (ulong)attribute.Offset, (uint)attribute.Location);
		}

		WGPUBlendComponent over = new() { operation = WGPUBlendOperation.Add, srcFactor = WGPUBlendFactor.One, dstFactor = WGPUBlendFactor.OneMinusSrcAlpha };
		WGPUBlendState blend = new() { color = over, alpha = over };
		if (pipeline.Blend == BlendMode.BlendStraightWithDepth)
			blend.color.srcFactor = WGPUBlendFactor.SrcAlpha;
		if (pipeline.Custom is { } custom)
			blend = new() { color = Native(custom.Color), alpha = Native(custom.Alpha) };
		var depthUse = pipeline.Custom?.Depth ?? pipeline.Blend switch
		{
			BlendMode.Opaque or BlendMode.DepthOnly => DepthUse.TestAndWrite,
			BlendMode.BlendWithDepth or BlendMode.BlendStraightWithDepth => DepthUse.Test,
			_ => DepthUse.None,
		};
		WGPUStencilFaceState stencil = new()
		{
			compare = WGPUCompareFunction.Always, failOp = WGPUStencilOperation.Keep, depthFailOp = WGPUStencilOperation.Keep, passOp = WGPUStencilOperation.Keep,
		};
		WGPUDepthStencilState depth = new()
		{
			format = WGPUTextureFormat.Depth32Float,
			depthWriteEnabled = depthUse == DepthUse.TestAndWrite ? WGPUOptionalBool.True : WGPUOptionalBool.False,
			depthCompare = depthUse == DepthUse.Unused ? WGPUCompareFunction.Always : WGPUCompareFunction.GreaterEqual,
			depthBias = pipeline.DepthBias,
			depthBiasSlopeScale = pipeline.Lines ? 1 : 0,
			stencilFront = stencil,
			stencilBack = stencil,
		};

		fixed (byte* text = name)
		fixed (byte* vertexEntry = "vertex"u8, fragmentEntry = "fragment"u8)
		{
			var began = device.Calls.Begin(label);
			var layout = Layout(device, pipeline.Groups);

			var targets = stackalloc WGPUColorTargetState[2];
			targets[0] = new()
			{
				format = WgpuDevice.Native(pipeline.Format),
				blend = pipeline.Custom is not null || pipeline.Blend is BlendMode.Blend or BlendMode.BlendWithDepth or BlendMode.BlendStraightWithDepth ? &blend : null,
				writeMask = WGPUColorWriteMask.All,
			};
			targets[1] = new() { format = WgpuDevice.Native(pipeline.SecondFormat), writeMask = WGPUColorWriteMask.All };
			var targetCount = pipeline.Blend == BlendMode.DepthOnly ? 0u : pipeline.SecondFormat == TextureFormat.None ? 1u : 2;
			WGPUFragmentState fragmentState = new() { module = fragment, entryPoint = new(fragmentEntry, "fragment"u8.Length), targetCount = targetCount, targets = targets };
			WGPUPrimitiveStateExtras lines = new() { chain = new() { sType = (WGPUSType)WGPUNativeSType.PrimitiveStateExtras }, polygonMode = WGPUPolygonMode.Line };
			WGPURenderPipelineDescriptor descriptor = new()
			{
				label = new(text, name.Length),
				layout = layout,
				vertex = new() { module = vertex, entryPoint = new(vertexEntry, "vertex"u8.Length), bufferCount = (nuint)buffers.Length, buffers = layouts },
				primitive = new()
				{
					nextInChain = pipeline.Lines ? &lines.chain : null,
					topology = WGPUPrimitiveTopology.TriangleList,
					frontFace = pipeline.Mirrored ? WGPUFrontFace.CW : WGPUFrontFace.CCW,
					cullMode = pipeline.Cull switch { CullMode.Front => WGPUCullMode.Front, CullMode.Back => WGPUCullMode.Back, _ => WGPUCullMode.None },
					unclippedDepth = pipeline.ClampsDepth,
				},
				depthStencil = depthUse != DepthUse.None ? &depth : null,
				multisample = new() { count = (uint)pipeline.Samples, mask = ~0u },
				fragment = fragment.IsNotNull ? &fragmentState : null,
			};
			var made = wgpuDeviceCreateRenderPipeline(device.Device, &descriptor);
			wgpuPipelineLayoutRelease(layout);
			if (device.Calls.End(began))
				return made;
			wgpuRenderPipelineRelease(made);
			return default;
		}
	}

	private static WGPUBlendComponent Native(in BlendPart part) => new() { operation = Native(part.Operation), srcFactor = Native(part.Source), dstFactor = Native(part.Target) };

	private static WGPUBlendFactor Native(BlendFactor factor) => factor switch
	{
		BlendFactor.One => WGPUBlendFactor.One,
		BlendFactor.Source => WGPUBlendFactor.Src,
		BlendFactor.OneMinusSource => WGPUBlendFactor.OneMinusSrc,
		BlendFactor.SourceAlpha => WGPUBlendFactor.SrcAlpha,
		BlendFactor.OneMinusSourceAlpha => WGPUBlendFactor.OneMinusSrcAlpha,
		BlendFactor.Target => WGPUBlendFactor.Dst,
		BlendFactor.OneMinusTarget => WGPUBlendFactor.OneMinusDst,
		BlendFactor.TargetAlpha => WGPUBlendFactor.DstAlpha,
		BlendFactor.OneMinusTargetAlpha => WGPUBlendFactor.OneMinusDstAlpha,
		_ => WGPUBlendFactor.Zero,
	};

	private static WGPUBlendOperation Native(BlendOperation operation) => operation switch
	{
		BlendOperation.Subtract => WGPUBlendOperation.Subtract,
		BlendOperation.ReverseSubtract => WGPUBlendOperation.ReverseSubtract,
		BlendOperation.Max => WGPUBlendOperation.Max,
		BlendOperation.Min => WGPUBlendOperation.Min,
		_ => WGPUBlendOperation.Add,
	};

	private static WGPUVertexFormat Format(VertexFormat format) => format switch
	{
		VertexFormat.Float32 => WGPUVertexFormat.Float32,
		VertexFormat.Float32x2 => WGPUVertexFormat.Float32x2,
		VertexFormat.Float32x3 => WGPUVertexFormat.Float32x3,
		VertexFormat.Float32x4 => WGPUVertexFormat.Float32x4,
		VertexFormat.Unorm8x4 => WGPUVertexFormat.Unorm8x4,
		VertexFormat.Uint16x4 => WGPUVertexFormat.Uint16x4,
		VertexFormat.Unorm16x4 => WGPUVertexFormat.Unorm16x4,
		_ => WGPUVertexFormat.Uint32,
	};
}
