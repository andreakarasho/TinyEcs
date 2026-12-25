namespace TinyEcs.Bevy.Render;

/// <summary>The pixels of a texture on their way from the GPU: see <see cref="RenderDevice.BeginReadTexture"/>. Dispose it when it is done, or before, to give it up.</summary>
public abstract class TextureRead : IDisposable
{
	/// <summary>Whether it has ended, for which it does not wait.</summary>
	/// <param name="pixels">As <see cref="RenderDevice.ReadTexture"/> gives them, or null when there are none. To be taken once.</param>
	public abstract bool IsDone(out byte[]? pixels);

	/// <summary>Lets go of it.</summary>
	public abstract void Dispose();
}

/// <summary>One that has ended already.</summary>
internal sealed class EndedRead(byte[]? pixels) : TextureRead
{
	public override bool IsDone(out byte[]? result)
	{
		result = pixels;
		return true;
	}

	public override void Dispose() { }
}
