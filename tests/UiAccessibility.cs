using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Widgets;
using Xunit;
using Role = TinyEcs.Bevy.UI.AccessibilityRole;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

[Collection("Ui")]
public class UiAccessibilityTests
{
	private static WidgetRig Rig(bool isRequested = true)
	{
		var rig = new WidgetRig();
		rig.App.AddPlugin(new UiAccessibilityPlugin());
		rig.App.GetResource<AccessibilityRequested>().Value = isRequested;
		return rig;
	}

	private static AccessibilityTree Tree(WidgetRig rig) => rig.App.GetResource<AccessibilityTree>();

	private static AccessibilityElement Of(WidgetRig rig, ulong entity) => Assert.Single(Tree(rig).Elements.ToArray(), e => e.Entity == entity);

	private static EntityCommands Child(Commands c, ulong parent, string? text = null)
	{
		var child = c.Spawn().Insert(WidgetRig.Row(10));
		if (text != null)
			child.Insert(new Text(text));
		c.AddChild(parent, child.Id);
		return child;
	}

	[Fact]
	public void The_example_of_the_docs()
	{
		var rig = Rig();
		rig.Spawn(commands =>
		{
			var cog = new object();
			commands.Spawn().Insert(new UiNode()).Insert(new Button()).Insert(new UiImage { ImageData = cog })
				.Insert(new AccessibleLabel("Settings"));                                       // a picture says nothing by itself
			commands.Spawn().Insert(new UiNode()).Insert(new Text("Level 3")).Insert(new Label());   // read on its own
			commands.Spawn().Insert(new UiNode()).Insert(new AccessibleLabel("Health"))
				.Insert(new AccessibilityNode { Role = AccessibilityRole.ProgressIndicator, Value = "70%" });
			// None of these is there.
			commands.Spawn().Insert(new UiNode()).Insert(new Text("Not read"));
			commands.Spawn().Insert(new UiNode()).Insert(new UiImage { ImageData = cog });
			commands.Spawn().Insert(new UiNode { Display = Display.None }).Insert(new Button());
			return 0;
		});
		Assert.Equal(new[] { (Role.Button, "Settings", null), (Role.Label, null, "Level 3"), (Role.ProgressIndicator, "Health", "70%") },
			Tree(rig).Elements.ToArray().Select(e => (e.Role, e.Label, e.Value)).ToArray());
	}

	[Fact]
	public void Nothing_is_read_until_somebody_asks()
	{
		var rig = Rig(false);
		var button = rig.Spawn(c => c.Spawn().Insert(WidgetRig.Box(0, 0)).Insert(new Button()).Id);
		Assert.Equal((0, 0u), (Tree(rig).Elements.Length, Tree(rig).Version));
		rig.App.GetResource<AccessibilityRequested>().Value = true;
		rig.Frame();
		Assert.Equal((new Vector2(0, 0), new Vector2(100, 30)), (Of(rig, button).Position, Of(rig, button).Size));
	}

	[Fact]
	public void Widgets_say_what_they_are()
	{
		var rig = Rig();
		ulong box = 0, caption = 0, slider = 0, list = 0, item = 0, password = 0, field = 0, menu = 0;
		var dialog = rig.Spawn(c =>
		{
			var root = c.Spawn().Insert(WidgetRig.Box(10, 10, 300, 300)).Insert(new UiModal()).Insert(new AccessibleLabel("Options")).Id;
			// Not in the tree itself: what is in it belongs to the dialog.
			var column = Child(c, root).Id;
			box = Child(c, column).Insert(new Checkbox()).Insert(new Button()).Insert(new Checked()).Insert(new Focusable()).Id;
			caption = Child(c, column, "Sound").Insert(new CheckboxLabel { Target = box }).Id;
			slider = Child(c, column).Insert(new Slider()).Insert(new SliderRange(10, 0)).Insert(new SliderValue(4)).Insert(new InteractionDisabled()).Id;
			list = Child(c, column).Insert(new ListBox()).Id;
			item = Child(c, list, "One").Insert(new ListItem()).Insert(new Selected()).Id;
			Child(c, item, "of two");
			password = Child(c, column, "***").Insert(new TextInput()).Insert(new MaskedText { Value = "abc", MaskChar = '*' }).Id;
			field = Child(c, column, "Ann").Insert(new TextInput()).Insert(new ReadOnlyText()).Id;
			menu = Child(c, column, "File").Insert(new MenuButton()).Id;
			return root;
		});
		Assert.Equal((Role.Dialog, "Options", AccessibilityStates.Modal, 0ul), (Of(rig, dialog).Role, Of(rig, dialog).Label, Of(rig, dialog).States, Of(rig, dialog).Parent));
		Assert.Equal((Role.CheckBox, "Sound", AccessibilityStates.Checked | AccessibilityStates.Focusable, dialog), (Of(rig, box).Role, Of(rig, box).Label, Of(rig, box).States, Of(rig, box).Parent));
		Assert.Equal((Role.Slider, (4f, 0f, 10f, 1f), AccessibilityStates.Disabled), (Of(rig, slider).Role, Of(rig, slider).Number, Of(rig, slider).States));
		Assert.Equal((Role.ListBoxOption, "One of two", AccessibilityStates.Selected, list), (Of(rig, item).Role, Of(rig, item).Label, Of(rig, item).States, Of(rig, item).Parent));
		Assert.Equal((Role.PasswordInput, null), (Of(rig, password).Role, Of(rig, password).Value));
		Assert.Equal((Role.TextInput, "Ann", AccessibilityStates.ReadOnly | AccessibilityStates.Focusable), (Of(rig, field).Role, Of(rig, field).Value, Of(rig, field).States));
		Assert.Equal((Role.Button, "File", AccessibilityStates.HasPopup), (Of(rig, menu).Role, Of(rig, menu).Label, Of(rig, menu).States));
		// Its menu is no child of it.
		rig.Run(c => c.Spawn().Insert(WidgetRig.Box(0, 0)).Insert(new MenuPopup { Owner = menu }));
		rig.Frame();
		Assert.Equal(AccessibilityStates.HasPopup | AccessibilityStates.Expanded, Of(rig, menu).States);
	}

	[Fact]
	public void The_version_goes_on_with_a_change_alone()
	{
		var rig = Rig();
		ulong text = 0;
		var button = rig.Spawn(c =>
		{
			var id = c.Spawn().Insert(WidgetRig.Box(0, 0)).Insert(new Button()).Insert(new Focusable()).Id;
			text = Child(c, id, "Play").Id;
			Child(c, id, "now");
			return id;
		});
		rig.Frame();
		var tree = Tree(rig);
		var version = tree.Version;
		var name = Of(rig, button).Label;
		for (var i = 0; i < 100; i++)
			rig.Frame();
		Assert.Equal(version, tree.Version);
		Assert.Same(name, Of(rig, button).Label);

		rig.Run(c => c.Entity(text).Insert(new Text("Stop")));
		Assert.Equal((version + 1, "Stop now"), (tree.Version, Of(rig, button).Label));
		rig.Focus.Set(button);
		rig.Frame();
		Assert.Equal((version + 2, button), (tree.Version, tree.Focus));
		rig.Run(c => c.Entity(button).Despawn());
		rig.Frame();
		Assert.Equal((0, 0ul), (tree.Elements.Length, tree.Focus));
	}

	[Fact]
	public void A_warm_frame_allocates_nothing()
	{
		var rig = Rig();
		var (world, tree) = (rig.World, Tree(rig));
		rig.Spawn(c =>
		{
			for (var i = 0; i < 20; i++)
			{
				var button = c.Spawn().Insert(WidgetRig.Box(0, i)).Insert(new Button()).Id;
				Child(c, button, "Play");
				Child(c, button, "now");
			}
			return 0;
		});
		long Bytes(bool isRequested)
		{
			rig.App.GetResource<AccessibilityRequested>().Value = isRequested;
			for (var i = 0; i < 50; i++)
				rig.App.Update();
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 50; i++)
				rig.App.Update();
			return GC.GetAllocatedBytesForCurrentThread() - before;
		}
		var without = Bytes(false);
		Assert.Equal(without, Bytes(true));
		Assert.Equal(20, tree.Elements.Length);
	}

	[Fact]
	public void What_is_asked_for_is_done()
	{
		var rig = Rig();
		var activated = new List<ulong>();
		var values = new List<float>();
		rig.App.AddObserver<On<Activate>>(t => activated.Add(t.Event.Entity));
		rig.App.AddObserver<On<ValueChange<float>>>(t => values.Add(t.Event.Value));
		ulong off = 0, slider = 0, bare = 0;
		var button = rig.Spawn(c =>
		{
			off = c.Spawn().Insert(WidgetRig.Box(0, 40)).Insert(new Button()).Insert(new Focusable()).Insert(new InteractionDisabled()).Id;
			slider = c.Spawn().Insert(WidgetRig.Box(0, 80)).Insert(new Slider()).Insert(new SliderRange(0, 10)).Insert(new SliderValue(9)).Insert(new SliderStep(2)).Id;
			bare = c.Spawn().Insert(WidgetRig.Box(0, 120)).Id;
			return c.Spawn().Insert(WidgetRig.Box(0, 0)).Insert(new Button()).Insert(new Focusable()).Id;
		});
		void Ask(ulong target, AccessibilityAction action, float value = 0)
		{
			rig.App.SendEvent(new ActionRequest { Target = target, Action = action, Value = value });
			rig.Frame();
			rig.Frame();
		}
		Ask(button, AccessibilityAction.Click);
		Ask(off, AccessibilityAction.Click);
		Ask(123456, AccessibilityAction.Click);
		Assert.Equal([button], activated);

		Ask(button, AccessibilityAction.Focus);
		Assert.Equal(button, rig.Focus.Entity);
		Ask(off, AccessibilityAction.Focus);
		Ask(bare, AccessibilityAction.Focus);
		Assert.Equal(button, rig.Focus.Entity);

		Ask(slider, AccessibilityAction.Increment);
		Ask(slider, AccessibilityAction.Decrement);
		Ask(slider, AccessibilityAction.SetValue, 3);
		Ask(slider, AccessibilityAction.SetValue, float.NaN);
		Ask(button, AccessibilityAction.Increment);
		Assert.Equal([10, 7, 3], values);
	}

	[Fact]
	public void A_page_names_its_controls()
	{
		var rig = new PageRig("""
			<label id="l" for="a">First name</label><input id="a" placeholder="Ann">
			<input id="b" placeholder="Your town">
			<button id="c" aria-label="Close">x</button>
			<img id="d" src="x.png" alt="A tree">
			<button id="e">Go</button>
			""");
		rig.App.AddPlugin(new UiAccessibilityPlugin());
		rig.App.GetResource<AccessibilityRequested>().Value = true;
		rig.Update(2);
		string?[] Names() => [.. rig.App.GetResource<AccessibilityTree>().Elements.ToArray().Select(e => e.Label)];
		Assert.Equal(["First name", "Your town", "Close", "A tree", "Go"], Names());
		rig.Docs.SetAttr(rig["c"], "aria-label", "Shut");
		rig.Docs.RemoveAttr(rig["b"], "placeholder");
		rig.Update(2);
		Assert.Equal(["First name", null, "Shut", "A tree", "Go"], Names());
		// A name of nothing is none, and a label may change what it says.
		rig.Docs.SetAttr(rig["a"], "aria-label", "");
		rig.Docs.SetText(rig["l"], "Last name");
		rig.Update(2);
		Assert.Equal(["Last name", null, "Shut", "A tree", "Go"], Names());
		rig.Docs.Remove(rig["l"]);
		rig.Update(2);
		Assert.Equal("Ann", Names()[0]);
	}

	/// The names are looked for again when one may be another, not at each text that a page writes.
	[Fact]
	public void A_page_that_writes_a_text_does_not_name_its_controls_anew()
	{
		var labels = Bytes(true);
		Assert.InRange(labels, 0, Bytes(false) * 1.2);

		static long Bytes(bool areLabels)
		{
			var tag = areLabels ? "label" : "div";
			var rig = new PageRig("<div id=\"t\">0</div>" + string.Concat(Enumerable.Range(0, 200).Select(i => $"<{tag} for=\"i{i}\">Name {i}</{tag}><input id=\"i{i}\">")));
			for (var i = 0; i < 20; i++)
				Write(i);
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 20; i++)
				Write(i);
			return GC.GetAllocatedBytesForCurrentThread() - before;

			void Write(int i)
			{
				rig.Docs.SetText(rig["t"], i % 2 == 0 ? "a" : "b");
				rig.Update();
			}
		}
	}

	[Theory]
	[InlineData("shown", true)]
	[InlineData("hidden", false)]
	[InlineData("parent hidden", false)]
	[InlineData("behind a dialog", false)]
	[InlineData("in the dialog", true)]
	public void Only_what_a_pointer_could_reach_does_what_is_asked(string where, bool does)
	{
		var rig = Rig();
		var clicks = 0;
		var button = rig.Spawn(c =>
		{
			var root = c.Spawn().Insert(WidgetRig.Box(0, 0) with { Display = where == "parent hidden" ? Display.None : Display.Flex }).Id;
			var button = Child(c, root, "x").Insert(new Button()).Insert(new Focusable());
			if (where == "hidden")
				button.Insert(new UiNode { Display = Display.None });
			if (where.Contains("dialog"))
			{
				var dialog = c.Spawn().Insert(WidgetRig.Box(200, 0)).Insert(new UiModal()).Id;
				if (where == "in the dialog")
					c.AddChild(dialog, root);
			}
			button.Observe<On<UiClick>>(_ => clicks++);
			return button.Id;
		});
		foreach (var action in new[] { AccessibilityAction.Click, AccessibilityAction.Focus })
			rig.App.SendEvent(new ActionRequest { Target = button, Action = action });
		rig.Frame();
		Assert.Equal((does ? 1 : 0, does ? button : 0), (clicks, rig.Focus.Entity));
	}
}
