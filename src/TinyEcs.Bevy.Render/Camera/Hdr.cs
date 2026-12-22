namespace TinyEcs.Bevy.Render;

/// <summary>
/// Makes a camera, 2D or 3D, keep light that is brighter than white until its <see cref="Tonemapping"/>, which it then applies once to
/// each pixel of the finished picture: to the clear colour, sprites and unlit materials too. It takes twice the memory for its colours.
/// </summary>
public struct Hdr;
