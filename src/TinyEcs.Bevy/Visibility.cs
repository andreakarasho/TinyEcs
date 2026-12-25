namespace TinyEcs.Bevy;

/// <summary>
/// Component: whether an entity is drawn, in the world or as a node of the UI. With a renderer an entity of the world gets an <c>InheritedVisibility</c> and a
/// <c>ViewVisibility</c> too. Write it in place through a query's <c>.Ref</c>: no <c>SetChanged</c>
/// is needed.
/// </summary>
public enum Visibility : byte
{
	/// <summary>As its parent; shown when it has none, or one without a <see cref="Visibility"/>.</summary>
	Inherited,
	/// <summary>Not drawn, nor are its children, but for those that are <see cref="Visible"/>.</summary>
	Hidden,
	/// <summary>Drawn, even under a hidden parent.</summary>
	Visible,
}
