using System.Numerics;
using TinyEcs.Bevy.Input;

namespace TinyEcs.Bevy.UI.Widgets;

/// <summary>
/// <see cref="Button"/> behaviour: a <see cref="UiClick"/> on the button or any of its
/// descendants emits a bubbling <see cref="Activate"/> on it; Enter / Space while it holds
/// <see cref="InputFocus"/> click it. <see cref="InteractionDisabled"/> buttons
/// never activate. The keys are claimed through <see cref="UiKeyCapture"/>, so a
/// focused button's Enter does not also reach the host's hotkeys.
/// </summary>
public sealed class ButtonPlugin : IPlugin
{
	public void Build(App app)
	{
		app.AddPlugin(new UiFocusPlugin());
		WidgetTree.CaptureKeysOn<Button>(app, UiKeys.Activate);

		app.AddObserver<On<UiClick>, Commands, Query<Data<Button>>, Query<Data<InteractionDisabled>>, Query<Data<TinyEcs.Parent>>, Query<Data<Holding>>>(
			(t, commands, buttons, disabled, parents, held) =>
			{
				var button = WidgetTree.Nearest(t.EntityId, buttons, parents);
				if (button == 0 || disabled.Contains(button))
					return;
				if (held.TryGet(button, out var row))
				{
					var (_, h) = row;
					if (h.Ref.Repeated)
						return;
				}
				EmitActivate(commands, button);
			});

		// Enter / Space on a focused button dispatch a click, as a DOM <button> does: every UiClick handler gets
		// keyboard activation, and the click observer above emits the Activate. A button that is a checkbox or a
		// radio toggles on Space only (its own widget's observer): Enter is the form's.
		app.AddObserver<On<FocusedKey>, Commands, Query<Data<Button>>, Query<Data<InteractionDisabled>>, Query<Data<ComputedNode>>, Query<Data<Checkbox>>, Query<Data<RadioButton>>>(
			(t, commands, buttons, disabled, boxes, checkboxes, radios) =>
			{
				if (!IsActivateKey(t.Event) || !buttons.Contains(t.EntityId) || disabled.Contains(t.EntityId)
					|| checkboxes.Contains(t.EntityId) || radios.Contains(t.EntityId))
					return;
				var at = Vector2.Zero;
				if (boxes.TryGet(t.EntityId, out var row))
				{
					var (_, box) = row;
					at = box.Ref.Position + box.Ref.Size / 2;
				}
				commands.Entity(t.EntityId).EmitTrigger(new UiClick { Position = at }, propagate: true);
			});

		app.AddSystem((Commands commands, Res<Time.Real> time, Res<UiPointer> pointer,
				Query<Data<Interaction>, Filter<With<RepeatOnHold>, With<Button>, Without<InteractionDisabled>>> buttons,
				Query<Data<Holding, Interaction>> holding) => RepeatHeld(commands, time, pointer, buttons, holding))
			.InStage(Stage.Update).Build();
	}

	/// On a held <see cref="RepeatOnHold"/> button: when it next fires (ms), and whether it did.
	private struct Holding
	{
		public float Next;
		public bool Repeated;
	}

	private static void RepeatHeld(
		Commands commands,
		Res<Time.Real> time,
		Res<UiPointer> pointer,
		Query<Data<Interaction>, Filter<With<RepeatOnHold>, With<Button>, Without<InteractionDisabled>>> buttons,
		Query<Data<Holding, Interaction>> holding)
	{
		var now = time.Value.Total;
		foreach (var (ent, interaction) in buttons)
		{
			// Interaction is the last layout's: the button held now is also the pointer held now.
			if (!pointer.Value.Down || interaction.Ref != Interaction.Pressed)
				continue;
			if (!holding.TryGet(ent.Ref, out var row))
			{
				commands.Entity(ent.Ref).Insert(new Holding { Next = now + RepeatOnHold.DelayMs });
				continue;
			}
			var (_, h, _) = row;
			if (now < h.Ref.Next)
				continue;
			EmitActivate(commands, ent.Ref);
			commands.Entity(ent.Ref).Insert(new Holding { Next = now + RepeatOnHold.EveryMs, Repeated = true });
		}
		// Released or dragged off: the hold ends a frame after, so the release's click still sees it.
		foreach (var (ent, _, interaction) in holding)
			if (interaction.Ref != Interaction.Pressed)
				commands.Entity(ent.Ref).Remove<Holding>();
	}

	// ActivateDone is queued right behind Activate: it runs once every Activate
	// observer (entity-scoped ones included) has, so a follow-up that despawns
	// the button — a menu closing on its item — cannot pre-empt the handlers.
	private static void EmitActivate(Commands commands, ulong button)
	{
		var e = commands.Entity(button);
		e.EmitTrigger(new Activate { Entity = button }, propagate: true);
		e.EmitTrigger(new ActivateDone());
	}

	/// A native checkbox's / radio's key: Enter submits its form.
	internal static bool IsToggleKey(in FocusedKey key) => key.Key == KeyCode.Space && !key.Ctrl && !key.Alt;

	internal static bool IsActivateKey(in FocusedKey key)
		=> (key.Key == KeyCode.Enter || key.Key == KeyCode.Space) && !key.Ctrl && !key.Alt;
}

/// <summary>On a <see cref="Button"/>: held down, it keeps activating (a spin button's step, a scroll arrow) while the
/// press stays on it. A press that repeated activates no more on its release; a short one clicks as usual.</summary>
public struct RepeatOnHold
{
	internal const float DelayMs = 400, EveryMs = 60;
}

/// <summary>Follows every <see cref="Activate"/> once all its observers ran.</summary>
internal struct ActivateDone;
