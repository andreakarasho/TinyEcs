#pragma warning disable 1591
#nullable enable

using System;

namespace TinyEcs.Bevy;

public static partial class EntityCommandsObserverExtensions
{
	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1>(this EntityCommands entity, Action<TTrigger, T1> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			callback(trigger, p1);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2>(this EntityCommands entity, Action<TTrigger, T1, T2> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			callback(trigger, p1, p2);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3>(this EntityCommands entity, Action<TTrigger, T1, T2, T3> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			callback(trigger, p1, p2, p3);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); p8.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			if (entityApp is not null) p8.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var p9 = new T9();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); p8.Initialize(entityApp); p9.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			if (entityApp is not null) p8.Fetch(entityApp);
			if (entityApp is not null) p9.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var p9 = new T9();
		var p10 = new T10();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); p8.Initialize(entityApp); p9.Initialize(entityApp); p10.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			if (entityApp is not null) p8.Fetch(entityApp);
			if (entityApp is not null) p9.Fetch(entityApp);
			if (entityApp is not null) p10.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var p9 = new T9();
		var p10 = new T10();
		var p11 = new T11();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); p8.Initialize(entityApp); p9.Initialize(entityApp); p10.Initialize(entityApp); p11.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			if (entityApp is not null) p8.Fetch(entityApp);
			if (entityApp is not null) p9.Fetch(entityApp);
			if (entityApp is not null) p10.Fetch(entityApp);
			if (entityApp is not null) p11.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var p9 = new T9();
		var p10 = new T10();
		var p11 = new T11();
		var p12 = new T12();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); p8.Initialize(entityApp); p9.Initialize(entityApp); p10.Initialize(entityApp); p11.Initialize(entityApp); p12.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			if (entityApp is not null) p8.Fetch(entityApp);
			if (entityApp is not null) p9.Fetch(entityApp);
			if (entityApp is not null) p10.Fetch(entityApp);
			if (entityApp is not null) p11.Fetch(entityApp);
			if (entityApp is not null) p12.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var p9 = new T9();
		var p10 = new T10();
		var p11 = new T11();
		var p12 = new T12();
		var p13 = new T13();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); p8.Initialize(entityApp); p9.Initialize(entityApp); p10.Initialize(entityApp); p11.Initialize(entityApp); p12.Initialize(entityApp); p13.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			if (entityApp is not null) p8.Fetch(entityApp);
			if (entityApp is not null) p9.Fetch(entityApp);
			if (entityApp is not null) p10.Fetch(entityApp);
			if (entityApp is not null) p11.Fetch(entityApp);
			if (entityApp is not null) p12.Fetch(entityApp);
			if (entityApp is not null) p13.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var p9 = new T9();
		var p10 = new T10();
		var p11 = new T11();
		var p12 = new T12();
		var p13 = new T13();
		var p14 = new T14();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); p8.Initialize(entityApp); p9.Initialize(entityApp); p10.Initialize(entityApp); p11.Initialize(entityApp); p12.Initialize(entityApp); p13.Initialize(entityApp); p14.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			if (entityApp is not null) p8.Fetch(entityApp);
			if (entityApp is not null) p9.Fetch(entityApp);
			if (entityApp is not null) p10.Fetch(entityApp);
			if (entityApp is not null) p11.Fetch(entityApp);
			if (entityApp is not null) p12.Fetch(entityApp);
			if (entityApp is not null) p13.Fetch(entityApp);
			if (entityApp is not null) p14.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

	/// <summary>
	/// Register an entity-specific observer with system parameters.
	/// The observer reacts to triggers on this specific entity only.
	/// Commands parameters are automatically applied after the observer executes.
	/// </summary>
	public static EntityCommands Observe<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this EntityCommands entity, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
	{
		// Use ObserveWithWorld to get World access, then fetch system parameters
		var entityApp = entity.OwningApp;
		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var p9 = new T9();
		var p10 = new T10();
		var p11 = new T11();
		var p12 = new T12();
		var p13 = new T13();
		var p14 = new T14();
		var p15 = new T15();
		var commands = entityApp is null ? [] : Commands.FindIn(() => { p1.Initialize(entityApp); p2.Initialize(entityApp); p3.Initialize(entityApp); p4.Initialize(entityApp); p5.Initialize(entityApp); p6.Initialize(entityApp); p7.Initialize(entityApp); p8.Initialize(entityApp); p9.Initialize(entityApp); p10.Initialize(entityApp); p11.Initialize(entityApp); p12.Initialize(entityApp); p13.Initialize(entityApp); p14.Initialize(entityApp); p15.Initialize(entityApp); });
		return entity.ObserveWithWorld<TTrigger>((w, trigger) =>
		{
			if (entityApp is not null) p1.Fetch(entityApp);
			if (entityApp is not null) p2.Fetch(entityApp);
			if (entityApp is not null) p3.Fetch(entityApp);
			if (entityApp is not null) p4.Fetch(entityApp);
			if (entityApp is not null) p5.Fetch(entityApp);
			if (entityApp is not null) p6.Fetch(entityApp);
			if (entityApp is not null) p7.Fetch(entityApp);
			if (entityApp is not null) p8.Fetch(entityApp);
			if (entityApp is not null) p9.Fetch(entityApp);
			if (entityApp is not null) p10.Fetch(entityApp);
			if (entityApp is not null) p11.Fetch(entityApp);
			if (entityApp is not null) p12.Fetch(entityApp);
			if (entityApp is not null) p13.Fetch(entityApp);
			if (entityApp is not null) p14.Fetch(entityApp);
			if (entityApp is not null) p15.Fetch(entityApp);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14, p15);

			if (commands.Length > 0)
			{
				foreach (var c in commands)
					c.Apply();
				w.FlushObservers();
			}
		}, runIf);
	}

}
