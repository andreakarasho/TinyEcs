using System.Numerics;

namespace TinyEcs.Bevy.UI.Markup;

/// <summary>Entity trigger on a page's root after each (re)load, before <see cref="MarkupLoaded"/>: write the page's
/// live state (texts, classes, rows).</summary>
public struct MarkupFill { public ulong Document; }

/// <summary>Entity trigger on a page's root after each (re)load: wire its elements. A reload makes new ones.</summary>
public struct MarkupLoaded { public ulong Document; }

/// <summary>On every element entity of a page.</summary>
public struct MarkupElement { public ulong Handle, Document; }

/// <summary>A theme: a folder read before <see cref="Base"/>. A file under `Base` comes from the same place under
/// `Dir` when it is there.</summary>
public sealed record MarkupTheme(string Base, string Dir);

/// <summary>The sheet a page gets by asking (`body data-theme`), under its own sheets: the file at `Path` (so a
/// theme's, when it has one), else `Builtin`. Its image urls reach the image hook as `theme:/...`: relative to the
/// sheet's folder, not to the page.</summary>
public sealed record MarkupShared(string Path, string Builtin);

/// <summary>
/// UI from HTML/CSS: a page becomes a tree of UI entities (<see cref="Node"/>, paint and text components, widgets)
/// under a root entity of the host's, which is its `body`. The DOM and the sheets stay here, so `:hover` and co.
/// restyle the tree in place, and a page read from a file loads again when the file or one of its sheets changes.
///
/// Elements are handles, stable while their page lives; 0 is none. Edits apply to the DOM at once and reach the
/// entities at the next sync, before the layout. The page owns the look of its elements: code never writes their
/// <see cref="Node"/> or paint components, it sets classes, attributes and inline styles, which the cascade keeps. A
/// reload drops those edits: code writes its state again on <see cref="MarkupFill"/>.
///
/// Layout differences from a browser: there is no inline formatting context (inline content is a wrapping flex row,
/// an entity per text run), and `body` has no default margin.
/// </summary>
public sealed partial class MarkupDocuments
{
	/// <summary>Milliseconds between two looks at a page's files.</summary>
	public const float PollMs = 500;

	public MarkupHooks Hooks = new();
	/// <summary>Built-in copies of pages and sheets by path: what a file that can't be read is read from, so a file on
	/// disk overrides its built-in copy.</summary>
	public readonly Dictionary<string, string> Embedded = new();
	public MarkupTheme? Theme;
	public MarkupShared? Shared;

	private readonly Dictionary<ulong, Element> _elements = new();
	private readonly Dictionary<ulong, Element> _byEntity = new();
	private readonly List<Page> _pages = new();
	private readonly List<Page> _loaded = new();
	internal readonly Transitions Transitions = new();
	private ulong _nextHandle = 1;

	private static readonly HashSet<string> Skipped = new() { "head", "title", "meta", "link", "style", "script", "template", "noscript", "base" };

	// ── files ───────────────────────────────────────────────────────────────

	/// <summary>A path with forward slashes and its `.` and `..` resolved.</summary>
	public static string NormalizePath(string path)
	{
		path = path.Replace('\\', '/');
		if (!path.Contains("./") && !path.Contains("//") && !path.EndsWith("/.") && path != ".")
			return path;
		var parts = new List<string>();
		foreach (var p in path.Split('/'))
		{
			if (p == "." || p.Length == 0 && parts.Count > 0)
				continue;
			if (p == ".." && parts.Count > 0 && parts[^1] is not (".." or "")) parts.RemoveAt(parts.Count - 1);
			else parts.Add(p);
		}
		return string.Join('/', parts);
	}

	internal static string JoinPath(string folder, string path)
		=> NormalizePath(folder.Length == 0 || Path.IsPathRooted(path) ? path : $"{folder.TrimEnd('/', '\\')}/{path}");

	internal static string FolderOf(string path) => path.LastIndexOf('/') is var i and >= 0 ? path[..i] : "";

	/// <summary>Where `path` is read from: the theme's file when it has one.</summary>
	public string Themed(string path)
	{
		if (Theme is not { } t)
			return path;
		var from = NormalizePath(t.Base).TrimEnd('/') + "/";
		path = NormalizePath(path);
		if (!path.StartsWith(from, StringComparison.OrdinalIgnoreCase))
			return path;
		var at = JoinPath(t.Dir, path[from.Length..]);
		return File.Exists(at) ? at : path;
	}

	/// <summary>The file of an image the page asks for, for a <see cref="MarkupHooks.Image"/> that reads files.</summary>
	public string ImageFile(in ImageRequest image)
		=> Themed(Shared is { } s && image.Src.StartsWith("theme:/", StringComparison.Ordinal)
			? JoinPath(FolderOf(NormalizePath(s.Path)), image.Src["theme:/".Length..])
			: JoinPath(image.Base, image.Src));

	/// The theme's file, else the file on disk, else its built-in copy.
	private string? Read(string path)
	{
		var at = Themed(path);
		try
		{
			if (File.Exists(at))
				return File.ReadAllText(at);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			CssValue.WarnOnce($"{at}: {e.Message}");
		}
		return Embedded.GetValueOrDefault(path);
	}

	private long Stamp(string path)
	{
		try
		{
			var f = new FileInfo(Themed(path));
			return f.Exists ? f.LastWriteTimeUtc.Ticks : 0;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			return 0;
		}
	}

	/// <summary>Opens the page at <paramref name="path"/> into <paramref name="root"/>, which becomes its body, and
	/// keeps it in step with its files. A page that lacks one of the <paramref name="required"/> ids (or one its
	/// built-in copy marks `data-required`) is replaced by the built-in copy. Returns the document. Root 0: it waits for
	/// <see cref="Attach(ulong, ulong)"/>.</summary>
	public ulong Open(ulong root, string path, params string[] required)
	{
		var page = Create(root);
		page.File = NormalizePath(path);
		page.Required = required;
		Load(page);
		return page.Handle;
	}

	/// <summary>Puts a page opened without a root into its root.</summary>
	public void Attach(ulong document, ulong root)
	{
		if (PageOf(document) is not { Root: 0 } p)
			return;
		p.Root = root;
		if (p.Body != null)
		{
			p.Body.Entity = root;
			_byEntity[root] = p.Body;
		}
	}

	/// <summary>Opens `html` into <paramref name="root"/>; relative sheets and images resolve against
	/// <paramref name="folder"/>. Tag soup is fine.</summary>
	public ulong OpenHtml(ulong root, string html, string folder = ".")
	{
		var page = Create(root);
		Build(page, html, NormalizePath(folder), new(), false);
		_loaded.Add(page);
		return page.Handle;
	}

	private Page Create(ulong root)
	{
		_pages.FindAll(p => root != 0 && p.Root == root).ForEach(Close);
		var page = new Page(root) { Handle = _nextHandle++ };
		_pages.Add(page);
		return page;
	}

	/// <summary>Every page file loads again at the next look: the theme changed.</summary>
	public void Reload()
	{
		foreach (var p in _pages)
		{
			p.Stamps.Clear();
			p.NextPoll = 0;
		}
	}

	private void Load(Page page)
	{
		var path = page.File!;
		if (Read(path) is not { } html)
		{
			CssValue.WarnOnce($"{path} can't be read{(page.Dom == null ? "" : " (keeping the previous tree)")}");
			// Stamped too: it waits for the next change instead of retrying at each look.
			if (page.Dom == null)
				Build(page, "", FolderOf(path), new() { path }, false);
			StampAll(page);
			return;
		}
		var folder = FolderOf(path);
		Build(page, html, folder, new() { path }, false);
		if (Embedded.TryGetValue(path, out var builtin) && builtin != html)
		{
			var marked = HtmlParser.ParseDocument(builtin).SelfAndDescendants().Where(e => e.Attr("data-required") != null).Select(e => e.Id);
			if (page.Required.Concat(marked).FirstOrDefault(id => id != null && !page.Ids.ContainsKey(id)) is { } missing)
			{
				CssValue.WarnOnce($"{path} has no #{missing} (using the built-in copy)");
				Build(page, builtin, folder, new() { path }, true);
			}
		}
		StampAll(page);
		if (!_loaded.Contains(page))
			_loaded.Add(page);
	}

	private void StampAll(Page page)
	{
		if (!page.Sources.Contains(page.File!))
			page.Sources.Insert(0, page.File!);
		page.Stamps = page.Sources.ConvertAll(p => (p, Stamp(p)));
	}

	/// Loads the pages whose files changed, forgets those whose root is gone, then asks the pages loaded since for
	/// their content.
	internal void Poll(Commands commands, float now)
	{
		for (var i = _pages.Count - 1; i >= 0; i--)
		{
			var p = _pages[i];
			if (p.Root != 0 && !commands.Exists(p.Root))
			{
				Close(p);
				continue;
			}
			if (p.File == null || now < p.NextPoll)
				continue;
			p.NextPoll = now + PollMs;
			if (p.Stamps.Count == 0 || p.Stamps.Exists(s => Stamp(s.Path) != s.Stamp))
				Load(p);
		}
		foreach (var p in _loaded)
			if (p.Alive && p.Root != 0)
			{
				commands.Entity(p.Root).EmitTrigger(new MarkupFill { Document = p.Handle });
				commands.Entity(p.Root).EmitTrigger(new MarkupLoaded { Document = p.Handle });
			}
		_loaded.RemoveAll(p => !p.Alive || p.Root != 0);
	}

	/// <summary>Forgets a page. Its entities are its root's, which the host despawns.</summary>
	public void Close(ulong document)
	{
		if (PageOf(document) is { } p)
			Close(p);
	}

	private void Close(Page page)
	{
		if (page.Dom != null)
			Forget(page.Html);
		page.Alive = false;
		_pages.Remove(page);
	}

	// ── building ────────────────────────────────────────────────────────────

	/// Builds `html` into the page, replacing what it held. `builtin`: the required-id fallback, whose sheets are
	/// the built-in ones too (the old page's sheet on disk doesn't style the new page).
	private void Build(Page page, string html, string folder, List<string> sources, bool builtin)
	{
		var old = page.Dom == null ? null : page.Body;
		if (old != null)
		{
			// The root outlives the rebuild; everything under it goes.
			page.Dead.AddRange(old.Kids);
			Forget(page.Html);
		}
		page.Dom = HtmlParser.ParseDocument(html);
		page.Base = folder;
		page.Sources = sources;
		page.Ids.Clear();
		page.Templates.Clear();

		// (the css, its folder, that folder relative to the page)
		var sheets = new List<(string Css, string Folder, string? Rel)>();
		var body = page.Dom;
		foreach (var el in page.Dom.SelfAndDescendants())
		{
			if (el.Tag == "style") sheets.Add((el.TextContent(), folder, null));
			else if (el.Tag == "body" && body == page.Dom) body = el;
			else if (el.Tag == "template" && el.Id is { } id) page.Templates.TryAdd(id, el);
			else if (el.Tag == "link" && el.Attr("href") is { } href && (el.Attr("rel") ?? "").Split(' ').Any(r => CssValue.Is(r, "stylesheet")))
			{
				var path = JoinPath(folder, href);
				var css = builtin && Embedded.TryGetValue(path, out var own) ? own : Read(path);
				if (css != null) sheets.Add((css, FolderOf(path), href.LastIndexOf('/') is var i and >= 0 ? href[..i] : null));
				else CssValue.WarnOnce($"stylesheet {path} can't be read");
				sources.Add(path);
			}
		}
		var shared = Shared is { } s && body.Attr("data-theme") != null ? NormalizePath(s.Path) : null;
		string? sharedCss = null;
		if (shared != null)
		{
			sharedCss = Read(shared) ?? Shared!.Builtin;
			sources.Add(shared);
		}
		// Every sheet's variables first: one sheet can use what another defines (the page's over the theme's).
		page.Vars = CssSheet.PageVars((sharedCss == null ? [] : new[] { sharedCss }).Concat(sheets.Select(x => x.Css)));
		var rules = new List<Rule>(UserAgentRules);
		var faces = new List<(CssAtRule Rule, string Folder)>();
		if (sharedCss != null)
		{
			var first = rules.Count;
			foreach (var r in CssSheet.Parse(sharedCss, 1, page.Vars, rules))
				faces.Add((r, FolderOf(shared!)));
			CssSheet.RebaseUrls(rules, first, "theme:");
		}
		foreach (var (css, at, rel) in sheets)
		{
			var first = rules.Count;
			foreach (var r in CssSheet.Parse(css, 2, page.Vars, rules))
				faces.Add((r, at));
			if (rel != null)
				CssSheet.RebaseUrls(rules, first, rel);
		}
		// The faces register before any element resolves its font.
		if (Hooks.FontFace is { } hook)
			foreach (var (rule, at) in faces)
				if (rule.Name == "font-face" && hook(rule, at) is { } file && !sources.Contains(file))
					sources.Add(file);
		page.Rules = new StyleRules(rules);
		CssCheck.Report(page.File ?? folder, rules.Where(r => r.Origin > 0).SelectMany(r => r.Decls), Hooks);

		page.Html = Attach(page, page.Dom, null);
		page.Body = body.Element!;
		page.Body.Entity = page.Root;
		if (page.Root != 0)
			_byEntity[page.Root] = page.Body;
		if (old != null)
			Adopt(page.Body, old);
		(page.OrderDirty, page.Dirty, page.Full, page.StatesMoved, page.LinksDirty, page.NamesDirty) = (true, true, true, true, true, true);
	}

	private static readonly List<Rule> UserAgentRules = ParseUserAgent();

	private static List<Rule> ParseUserAgent()
	{
		var rules = new List<Rule>();
		CssSheet.Parse(StyleRules.UserAgent, 0, new(), rules);
		return rules;
	}

	/// What the root entity still has of the body it was.
	private void Adopt(Element body, Element old)
	{
		(body.Node, body.Interactive, body.RadioGroup, body.ClipToParent, body.PointerNone, body.Scrolls) = (old.Node, old.Interactive, old.RadioGroup, old.ClipToParent, old.PointerNone, old.Scrolls);
		(body.Background, body.Border, body.Sides, body.Radius, body.Shadow, body.Backdrop, body.ZIndex) = (old.Background, old.Border, old.Sides, old.Radius, old.Shadow, old.Backdrop, old.ZIndex);
		(body.Gradient, body.Template, body.Placement, body.PlacementNames, body.Bar, body.BarColors) = (old.Gradient, old.Template, old.Placement, old.PlacementNames, old.Bar, old.BarColors);
		(body.Overlay, body.Imaged) = (old.Overlay, old.Imaged);
	}

	/// Makes `dom` and what it holds live, under `parent`.
	private Element Attach(Page page, DomNode dom, Element? parent, ulong handle = 0, bool ids = true, bool clone = false)
	{
		var e = new Element(page, dom, handle != 0 ? handle : _nextHandle++)
		{
			Parent = parent,
			Clone = clone,
			Kind = dom.Tag switch { "br" => ElementKind.Br, "img" => ElementKind.Img, _ => ElementKind.Plain },
			Disabled = dom.Attr("disabled") != null,
			Checked = dom.Attr("checked") != null,
		};
		dom.Element = e;
		_elements[e.Handle] = e;
		if (dom.Attr("style") is { } style)
			CssCheck.Report(page.File ?? page.Base, e.Inline = CssSheet.ParseDecls(style, page.Vars), Hooks);
		if (ids && dom.Id is { } id)
			page.Ids.TryAdd(id, e);
		if (dom.Tag == "input")
		{
			var type = InputType(dom);
			if (type == "range") e.Kind = ElementKind.Range;
			else if (TextTypes.Contains(type))
			{
				e.Kind = ElementKind.TextInput;
				e.Value = dom.Attr("value") ?? "";
			}
			else if (type is not ("checkbox" or "radio"))
				CssValue.WarnOnce($"unsupported <input type={type}>");
		}
		else if (dom.Tag == "textarea")
		{
			e.Kind = ElementKind.TextInput;
			e.Value = dom.TextContent();
		}
		else if (dom.Tag is "select" or "table" or "canvas" or "video" or "iframe" or "svg")
			CssValue.WarnOnce($"<{dom.Tag}> has no widget, laid out as a box");
		if (e.Kind == ElementKind.Range)
			e.Number = InitialNumber(dom);
		// A field's content is its value.
		if (e.Kind != ElementKind.TextInput)
			foreach (var c in dom.Children)
				if (c.IsElement && !Skipped.Contains(c.Tag))
					Attach(page, c, e, c.Tag == "body" && dom == page.Dom ? page.Handle : 0, ids, clone && ids);
		page.LinksDirty |= dom.Tag is "label" or "input";
		return e;
	}

	/// Drops an element and what it holds from the lookups.
	private void Forget(Element e)
	{
		foreach (var c in e.Children)
			Forget(c);
		_elements.Remove(e.Handle);
		_byEntity.Remove(e.Entity);
		if (e.Part != 0)
			_byEntity.Remove(e.Part);
		if (e.Dom.Id is { } id && e.Page.Ids.GetValueOrDefault(id) == e)
			e.Page.Ids.Remove(id);
		e.Page.LinksDirty |= e.Dom.Tag is "label" or "input";
		e.Dom.Element = null;
	}

	internal static readonly HashSet<string> TextTypes = new() { "text", "password", "search", "email", "number", "url", "tel" };

	internal static string InputType(DomNode d) => d.Attr("type")?.ToLowerInvariant() ?? "text";

	private static float Number(DomNode d, string name, float fallback) => CssValue.Float(d.Attr(name)?.Trim(), out var f) ? f : fallback;

	/// HTML's defaults: 0..100.
	private static Widgets.SliderRange RangeOf(DomNode d) => new(Number(d, "min", 0), Number(d, "max", 100));

	private static float InitialNumber(DomNode d)
	{
		var range = RangeOf(d);
		return range.Clamp(Number(d, "value", (range.Start + range.End) / 2));
	}

	private Element? Find(ulong handle) => _elements.GetValueOrDefault(handle);

	private Page? PageOf(ulong handle) => Find(handle)?.Page;
}
