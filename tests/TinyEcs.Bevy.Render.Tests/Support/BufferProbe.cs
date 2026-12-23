namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Reads what is in a buffer on the GPU. A device reads only textures back, so a compute shader copies it into one, as whole numbers: every bit stays.</summary>
internal static class BufferProbe
{
	/// <summary>The first <paramref name="bytes"/> of a buffer. Between two frames, as it takes one of its own.</summary>
	/// <param name="device">One with <see cref="RenderDevice.CanCompute"/>.</param>
	/// <param name="buffer">One with <see cref="BufferUsage.Storage"/>.</param>
	/// <param name="bytes">How many: a multiple of 4.</param>
	public static byte[] Read(RenderDevice device, BufferId buffer, int bytes)
	{
		const string Label = "buffer probe";
		const int Width = 4096;
		Assert.Equal(0, bytes % 4);
		var height = (bytes / 4 + Width - 1) / Width;
		var texture = device.CreateTexture(Label, new(Width, height, TextureFormat.R32Uint, TextureUsage.Storage | TextureUsage.CopySource));
		var view = device.CreateView(Label, texture, new(TextureFormat.R32Uint));
		var layout = device.CreateLayout(Label, [new(0, BindingKind.Storage, ShaderStages.Compute), new(1, BindingKind.StorageTexture, ShaderStages.Compute, Format: TextureFormat.R32Uint)]);
		var group = device.CreateBindGroup(Label, layout, [new(0, buffer, 0, (ulong)bytes), new(1, view)]);
		var pipeline = device.CreateComputePipeline(Label, new(new(Label, null, $$"""
			@group(0) @binding(0) var<storage, read> words: array<u32>;
			@group(0) @binding(1) var written: texture_storage_2d<r32uint, write>;
			@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
				let at = id.y * {{Width}}u + id.x;
				if (at < arrayLength(&words)) {
					textureStore(written, id.xy, vec4u(words[at]));
				}
			}
			""", []), [layout]));
		device.BeginFrame();
		var pass = device.BeginComputePass(Label);
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Dispatch(Width / 8, (height + 7) / 8);
		pass.End();
		Assert.True(device.SubmitFrame());
		var read = device.ReadTexture(texture, Width, height)!;
		device.Release(pipeline);
		device.Release(group);
		device.Release(layout);
		device.Release(view);
		device.Release(texture);
		return read[..bytes];
	}
}
