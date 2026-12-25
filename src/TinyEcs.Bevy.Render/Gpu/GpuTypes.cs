namespace TinyEcs.Bevy.Render;

/// <summary>A buffer of a <see cref="RenderDevice"/>; <c>default</c> is none.</summary>
/// <param name="Value">What the device knows it by; 0 for none.</param>
public readonly record struct BufferId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it is one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>A texture of a <see cref="RenderDevice"/>; <c>default</c> is none.</summary>
/// <param name="Value">What the device knows it by; 0 for none.</param>
public readonly record struct TextureId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it is one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>A view of a texture of a <see cref="RenderDevice"/>; <c>default</c> is none.</summary>
/// <param name="Value">What the device knows it by; 0 for none.</param>
public readonly record struct TextureViewId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it is one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>A sampler of a <see cref="RenderDevice"/>; <c>default</c> is none.</summary>
/// <param name="Value">What the device knows it by; 0 for none.</param>
public readonly record struct SamplerId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it is one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>The layout of a bind group of a <see cref="RenderDevice"/>; <c>default</c> is none.</summary>
/// <param name="Value">What the device knows it by; 0 for none.</param>
public readonly record struct BindGroupLayoutId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it is one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>A bind group of a <see cref="RenderDevice"/>; <c>default</c> is none.</summary>
/// <param name="Value">What the device knows it by; 0 for none.</param>
public readonly record struct BindGroupId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it is one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>A pipeline of a <see cref="RenderDevice"/>; <c>default</c> is none.</summary>
/// <param name="Value">What the device knows it by; 0 for none.</param>
public readonly record struct PipelineId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it is one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>A pipeline of a <see cref="RenderDevice"/> with a compute shader; <c>default</c> is none.</summary>
/// <param name="Value">What the device knows it by; 0 for none.</param>
public readonly record struct ComputePipelineId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it is one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>How the pixels of a texture are stored.</summary>
public enum TextureFormat : byte
{
	/// <summary>No format.</summary>
	None,
	/// <summary>One byte.</summary>
	R8Unorm,
	/// <summary>Four bytes, taken as they are.</summary>
	Rgba8Unorm,
	/// <summary>Four bytes of sRGB: a shader reads and writes linear values.</summary>
	Rgba8UnormSrgb,
	/// <summary>As <see cref="Rgba8Unorm"/>, blue first. For windows.</summary>
	Bgra8Unorm,
	/// <summary>As <see cref="Rgba8UnormSrgb"/>, blue first. For windows.</summary>
	Bgra8UnormSrgb,
	/// <summary>A depth buffer.</summary>
	Depth32Float,
	/// <summary>Four half floats, linear: light of up to 65504. Sampled with a linear filter, drawn into and blended, also with 4 samples that are resolved.</summary>
	Rgba16Float,
	/// <summary>Two half floats, which may be negative. Drawn into, also with 4 samples. Only when <see cref="RenderDevice.CanPrepass"/>.</summary>
	Rg16Float,
	/// <summary>Four bytes: 10 bits each for red, green and blue, and 2 for alpha. Drawn into, also with 4 samples. Only when <see cref="RenderDevice.CanPrepass"/>.</summary>
	Rgb10a2Unorm,
	/// <summary>One float, written by compute shaders and read without a filter. Only when <see cref="RenderDevice.CanCompute"/>.</summary>
	R32Float,
	/// <summary>One whole number of 32 bits, written by compute shaders. Only when <see cref="RenderDevice.CanCompute"/>.</summary>
	R32Uint,
}

/// <summary>What a buffer is for. Each can be written with <see cref="RenderDevice.WriteBuffer"/>.</summary>
[Flags]
public enum BufferUsage : byte
{
	/// <summary>Vertices or instances.</summary>
	Vertex = 1,
	/// <summary>Indices of 32 bits.</summary>
	Index = 2,
	/// <summary>A <c>var&lt;uniform&gt;</c>.</summary>
	Uniform = 4,
	/// <summary>A <c>var&lt;storage&gt;</c>.</summary>
	Storage = 8,
	/// <summary>The numbers of <see cref="PassEncoder.DrawIndexedIndirect"/>. Only when <see cref="RenderDevice.CanDrawIndirect"/>.</summary>
	Indirect = 16,
}

/// <summary>What a texture is for.</summary>
[Flags]
public enum TextureUsage : byte
{
	/// <summary>Shaders read it.</summary>
	Sampled = 1,
	/// <summary>Passes draw into it.</summary>
	Target = 2,
	/// <summary>It is copied from.</summary>
	CopySource = 4,
	/// <summary>It is copied to, also by <see cref="RenderDevice.WriteTexture"/>.</summary>
	CopyTarget = 8,
	/// <summary>Compute shaders write it. Only when <see cref="RenderDevice.CanCompute"/>.</summary>
	Storage = 16,
}

/// <summary>The stages of a shader that see a binding.</summary>
[Flags]
public enum ShaderStages : byte
{
	/// <summary>The vertex shader.</summary>
	Vertex = 1,
	/// <summary>The fragment shader.</summary>
	Fragment = 2,
	/// <summary>The compute shader. Only when <see cref="RenderDevice.CanCompute"/>.</summary>
	Compute = 4,
}

/// <summary>What a binding is.</summary>
public enum BindingKind : byte
{
	/// <summary>A <c>var&lt;uniform&gt;</c>.</summary>
	Uniform,
	/// <summary>A <c>var&lt;storage, read&gt;</c>.</summary>
	Storage,
	/// <summary>A <c>texture_2d&lt;f32&gt;</c>.</summary>
	Texture,
	/// <summary>A <c>sampler</c>.</summary>
	Sampler,
	/// <summary>A <c>texture_depth_2d_array</c>.</summary>
	DepthTextureArray,
	/// <summary>A <c>sampler_comparison</c>.</summary>
	ComparisonSampler,
	/// <summary>A <c>texture_depth_cube_array</c>. Only when <see cref="RenderDevice.CanReadCubeArrays"/>.</summary>
	DepthCubeArray,
	/// <summary>A <c>texture_cube&lt;f32&gt;</c>.</summary>
	CubeTexture,
	/// <summary>A <c>texture_depth_2d</c>. Only when <see cref="RenderDevice.CanPrepass"/>.</summary>
	DepthTexture,
	/// <summary>A <c>texture_depth_multisampled_2d</c>. Only when <see cref="RenderDevice.CanPrepass"/>.</summary>
	MultisampledDepthTexture,
	/// <summary>A <c>texture_multisampled_2d&lt;f32&gt;</c>. Only when <see cref="RenderDevice.CanPrepass"/>.</summary>
	MultisampledTexture,
	/// <summary>A <c>texture_storage_2d</c> with <c>write</c>, of one level, seen by the compute shader alone. Only when <see cref="RenderDevice.CanCompute"/>.</summary>
	StorageTexture,
	/// <summary>A <c>texture_2d&lt;f32&gt;</c> of <see cref="TextureFormat.R32Float"/>, read with <c>textureLoad</c> only. Only when <see cref="RenderDevice.CanCompute"/>.</summary>
	UnfilteredTexture,
	/// <summary>A <c>texture_2d&lt;u32&gt;</c>, read with <c>textureLoad</c> only. Only when <see cref="RenderDevice.CanCompute"/>.</summary>
	UintTexture,
	/// <summary>
	/// A <c>var&lt;storage, read_write&gt;</c>, seen by the compute shader alone, only when <see cref="RenderDevice.CanDrawIndirect"/>, or by the fragment shader alone, only when
	/// <see cref="RenderDevice.CanWriteInFragments"/>.
	/// </summary>
	StorageWrite,
	/// <summary>A <c>texture_2d_array&lt;f32&gt;</c>.</summary>
	TextureArray,
	/// <summary>A <c>texture_cube_array&lt;f32&gt;</c>. Only when <see cref="RenderDevice.CanReadCubeArrays"/>.</summary>
	CubeTextureArray,
}

/// <summary>What a view shows of the layers of a texture.</summary>
public enum ViewKind : byte
{
	/// <summary>One of them: any texture of a shader that is no array and no cube, also one of depth or with several samples, or what a pass draws into.</summary>
	Single,
	/// <summary>All of them: a <c>texture_depth_2d_array</c> or, of colours, a <c>texture_2d_array&lt;f32&gt;</c>.</summary>
	Array,
	/// <summary>
	/// All of them, six for each cube: a <c>texture_depth_cube_array</c> or, of colours, a <c>texture_cube_array&lt;f32&gt;</c>. The sides of a cube are +X, -X, +Y, -Y, +Z and -Z, as every graphics library has
	/// them: in a left-handed space, where +X is on the right and +Y up for who looks along +Z. Only when <see cref="RenderDevice.CanReadCubeArrays"/>.
	/// </summary>
	CubeArray,
	/// <summary>Its six layers as one cube: a <c>texture_cube</c>, with the sides of a <see cref="CubeArray"/>. Every GPU can read it.</summary>
	Cube,
}

/// <summary>What a vertex attribute is in the buffer.</summary>
public enum VertexFormat : byte
{
	/// <summary>An <c>f32</c>.</summary>
	Float32,
	/// <summary>A <c>vec2f</c>.</summary>
	Float32x2,
	/// <summary>A <c>vec3f</c>.</summary>
	Float32x3,
	/// <summary>A <c>vec4f</c>.</summary>
	Float32x4,
	/// <summary>A <c>u32</c>.</summary>
	Uint32,
	/// <summary>Four bytes, each from 0 to 1 in the shader: a colour.</summary>
	Unorm8x4,
	/// <summary>Four numbers of 16 bits: a <c>vec4u</c>.</summary>
	Uint16x4,
	/// <summary>Four numbers of 16 bits, each from 0 to 1 in the shader: a <c>vec4f</c>.</summary>
	Unorm16x4,
}

/// <summary>How a pipeline blends and uses depth.</summary>
public enum BlendMode : byte
{
	/// <summary>Covers what is below; tests and writes depth. For the opaque and alpha mask phases.</summary>
	Opaque,
	/// <summary>Premultiplied alpha; tests depth. For the transparent phase.</summary>
	BlendWithDepth,
	/// <summary>Premultiplied alpha, in a pass without a depth buffer.</summary>
	Blend,
	/// <summary>Covers what is below, in a pass without a depth buffer.</summary>
	Replace,
	/// <summary>As <see cref="BlendWithDepth"/>, for a shader that returns straight alpha; what is drawn is premultiplied all the same.</summary>
	BlendStraightWithDepth,
	/// <summary>Tests and writes depth, in a pass without a colour target.</summary>
	DepthOnly,
}

/// <summary>What a colour is multiplied with before it is blended. Source is what the shader gives, target what is there already.</summary>
public enum BlendFactor : byte
{
	/// <summary>1.</summary>
	One,
	/// <summary>0.</summary>
	Zero,
	/// <summary>The source, each channel with its own.</summary>
	Source,
	/// <summary>1 minus the source.</summary>
	OneMinusSource,
	/// <summary>The alpha of the source.</summary>
	SourceAlpha,
	/// <summary>1 minus the alpha of the source.</summary>
	OneMinusSourceAlpha,
	/// <summary>The target, each channel with its own.</summary>
	Target,
	/// <summary>1 minus the target.</summary>
	OneMinusTarget,
	/// <summary>The alpha of the target.</summary>
	TargetAlpha,
	/// <summary>1 minus the alpha of the target.</summary>
	OneMinusTargetAlpha,
}

/// <summary>What is made of source and target, each multiplied with its factor.</summary>
public enum BlendOperation : byte
{
	/// <summary>Their sum.</summary>
	Add,
	/// <summary>Source minus target.</summary>
	Subtract,
	/// <summary>Target minus source.</summary>
	ReverseSubtract,
	/// <summary>The larger one. Both factors have to be <see cref="BlendFactor.One"/>.</summary>
	Max,
	/// <summary>The smaller one. Both factors have to be <see cref="BlendFactor.One"/>.</summary>
	Min,
}

/// <summary>What a pipeline does with the depth buffer.</summary>
public enum DepthUse : byte
{
	/// <summary>Its passes have none.</summary>
	None,
	/// <summary>Its passes have one, which it leaves alone.</summary>
	Unused,
	/// <summary>It draws what is not behind it.</summary>
	Test,
	/// <summary>It draws what is not behind it, and writes its own depth.</summary>
	TestAndWrite,
}

/// <summary>How the colour or the alpha is blended.</summary>
/// <param name="Source">Factor of what the shader gives.</param>
/// <param name="Target">Factor of what is there already.</param>
/// <param name="Operation">What is made of the two.</param>
public readonly record struct BlendPart(BlendFactor Source, BlendFactor Target, BlendOperation Operation = BlendOperation.Add);

/// <summary>What no <see cref="BlendMode"/> does.</summary>
/// <param name="Color">How red, green and blue are blended.</param>
/// <param name="Alpha">How alpha is blended.</param>
/// <param name="Depth">What it does with the depth buffer.</param>
public readonly record struct CustomBlend(BlendPart Color, BlendPart Alpha, DepthUse Depth = DepthUse.None);

/// <summary>A 2D texture to make. One with <see cref="TextureFormat.Rgba8Unorm"/> or <see cref="TextureFormat.Rgba8UnormSrgb"/> can be viewed as both.</summary>
/// <param name="Width">In pixels.</param>
/// <param name="Height">In pixels.</param>
/// <param name="Format">How its pixels are stored.</param>
/// <param name="Usage">All that it is for.</param>
/// <param name="MipLevels">Its levels, each half as wide and high as the one before.</param>
/// <param name="Samples">Samples per pixel.</param>
/// <param name="Layers">Pictures of that size that it has.</param>
public readonly record struct TextureDescriptor(int Width, int Height, TextureFormat Format, TextureUsage Usage, int MipLevels = 1, int Samples = 1, int Layers = 1);

/// <summary>A view of a texture to make.</summary>
/// <param name="Format">What its pixels are taken for.</param>
/// <param name="Level">The mip level it shows; all when null. A pass may read one level of a texture while it draws into another.</param>
/// <param name="Kind">Whether it shows one layer or all of them, and as what.</param>
/// <param name="Layer">Which one, for <see cref="ViewKind.Single"/>. A pass may draw into one layer that others of the frame, before or after it, draw into or read.</param>
public readonly record struct ViewDescriptor(TextureFormat Format, int? Level = null, ViewKind Kind = ViewKind.Single, int Layer = 0);

/// <summary>A sampler to make.</summary>
/// <param name="Filter">Between pixels.</param>
/// <param name="U">Past the left and right edge.</param>
/// <param name="V">Past the upper and lower edge.</param>
/// <param name="Mipmaps">Whether it mixes the two nearest mip levels, instead of taking the nearest. With <see cref="ImageFilter.Linear"/> it is anisotropic too, where the GPU can: sharp on what is seen at a flat angle.</param>
/// <param name="Compares">Whether it is a <c>sampler_comparison</c>: 1 where the given depth is greater than or equal to that of the texture, else 0, and with <see cref="ImageFilter.Linear"/> the mean of the four nearest pixels.</param>
public readonly record struct SamplerDescriptor(ImageFilter Filter, ImageAddressMode U, ImageAddressMode V, bool Mipmaps, bool Compares = false);

/// <summary>One binding of a bind group's layout.</summary>
/// <param name="Slot">Its <c>@binding</c>.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Stages">Where it is seen.</param>
/// <param name="Size">Of a buffer: the bytes that there are at least. A shader that wants more has no pipeline.</param>
/// <param name="HasOffset">Of a buffer: whether the offset is given when the group is set. One binding of a layout has it at most.</param>
/// <param name="Format">Of a <see cref="BindingKind.StorageTexture"/>, that of its view too: <see cref="TextureFormat.R32Float"/> or <see cref="TextureFormat.R32Uint"/>.</param>
public readonly record struct BindingLayout(uint Slot, BindingKind Kind, ShaderStages Stages, int Size = 0, bool HasOffset = false, TextureFormat Format = TextureFormat.None);

/// <summary>What a bind group has at one binding: a buffer, a view or a sampler.</summary>
public readonly record struct Binding
{
	/// <summary>Its <c>@binding</c>.</summary>
	public uint Slot { get; }
	/// <summary>The buffer; none when it is something else.</summary>
	public BufferId Buffer { get; }
	/// <summary>Where the part of the buffer begins, in bytes: a multiple of 256.</summary>
	public ulong Offset { get; }
	/// <summary>The bytes of that part, of a storage buffer a multiple of 4; the rest of the buffer when null.</summary>
	public ulong? Size { get; }
	/// <summary>The view; none when it is something else.</summary>
	public TextureViewId View { get; }
	/// <summary>The sampler; none when it is something else.</summary>
	public SamplerId Sampler { get; }

	/// <summary>A part of a buffer.</summary>
	public Binding(uint slot, BufferId buffer, ulong offset = 0, ulong? size = null) => (Slot, Buffer, Offset, Size) = (slot, buffer, offset, size);

	/// <summary>A texture.</summary>
	public Binding(uint slot, TextureViewId view) => (Slot, View) = (slot, view);

	/// <summary>A sampler.</summary>
	public Binding(uint slot, SamplerId sampler) => (Slot, Sampler) = (slot, sampler);
}

/// <summary>An input of the vertex shader.</summary>
/// <param name="Format">What it is in the buffer.</param>
/// <param name="Offset">Where it begins in each vertex, in bytes.</param>
/// <param name="Location">Its <c>@location</c>.</param>
public readonly record struct VertexAttribute(VertexFormat Format, int Offset, int Location);

/// <summary>One vertex buffer of a pipeline.</summary>
/// <param name="Stride">Bytes from one vertex or instance to the next. With 0 it is the same for all of them.</param>
/// <param name="PerInstance">Whether it goes on with each instance, not with each vertex.</param>
/// <param name="Attributes">What is in it.</param>
public readonly record struct VertexBuffer(int Stride, bool PerInstance, VertexAttribute[] Attributes);

/// <summary>One stage of a pipeline. Its function is called <c>vertex</c>, <c>fragment</c> or <c>compute</c>.</summary>
/// <param name="Label">Names it in errors.</param>
/// <param name="Name">The <see cref="Shader.ImportName"/> of the asset, for a device that has its own version of the shader.</param>
/// <param name="Source">The finished WGSL: without <c>#import</c> and <c>#ifdef</c>.</param>
/// <param name="Defines">What was defined for <c>#ifdef</c>.</param>
public readonly record struct ShaderStage(string Label, string? Name, string Source, string[] Defines);

/// <summary>A pipeline to make. It draws triangles, or their edges, into one colour target or two, or with <see cref="BlendMode.DepthOnly"/> into a depth buffer alone.</summary>
/// <param name="Vertex">The vertex shader.</param>
/// <param name="Fragment">The fragment shader. With <see cref="BlendMode.DepthOnly"/> it only discards, if anything, and may return a sample mask; <c>default</c> is none.</param>
/// <param name="Groups">The layouts of its bind groups, from <c>@group(0)</c>. With one that is none there is no pipeline, which is reported.</param>
/// <param name="Buffers">Its vertex buffers, from 0.</param>
/// <param name="Format">Format of the colour target; <see cref="TextureFormat.None"/> without one.</param>
/// <param name="Samples">Samples per pixel of the targets.</param>
/// <param name="Blend">How it blends and uses depth, which is <see cref="TextureFormat.Depth32Float"/> and greater when nearer.</param>
/// <param name="Cull">The side that is not drawn.</param>
/// <param name="Mirrored">Whether what is drawn is mirrored: its fronts go round clockwise then.</param>
/// <param name="DepthBias">Steps of depth that it is moved towards the camera.</param>
/// <param name="ClampsDepth">Whether what is in front of the near plane or beyond the far one is drawn with the depth of that plane, not cut off. Only when <see cref="RenderDevice.CanClampDepth"/>.</param>
/// <param name="Custom">Used instead of <paramref name="Blend"/>, which only says then that there is a colour target.</param>
/// <param name="SecondFormat">Format of <see cref="PassDescriptor.Second"/>, which gets <c>@location(1)</c> and never blends; <see cref="TextureFormat.None"/> without one. Only when <see cref="RenderDevice.CanPrepass"/>.</param>
/// <param name="Lines">Whether only the edges of its triangles are drawn, one pixel wide, and moved towards the camera by the slope of the triangle beside <paramref name="DepthBias"/>. Only when <see cref="RenderDevice.CanDrawLines"/>.</param>
public readonly record struct PipelineDescriptor(ShaderStage Vertex, ShaderStage Fragment, BindGroupLayoutId[] Groups, VertexBuffer[] Buffers,
	TextureFormat Format, int Samples, BlendMode Blend, CullMode Cull, bool Mirrored, int DepthBias, bool ClampsDepth = false,
	CustomBlend? Custom = null, TextureFormat SecondFormat = TextureFormat.None, bool Lines = false);

/// <summary>A pipeline with a compute shader to make.</summary>
/// <param name="Shader">The shader.</param>
/// <param name="Groups">The layouts of its bind groups, from <c>@group(0)</c>. With one that is none there is no pipeline, which is reported.</param>
public readonly record struct ComputePipelineDescriptor(ShaderStage Shader, BindGroupLayoutId[] Groups);
