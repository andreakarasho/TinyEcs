#pragma warning disable 1591
#nullable enable

using System;

namespace TinyEcs.Bevy;

public static partial class AppObserverExtensions
{
	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1>(this App app, Action<TTrigger, T1> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var commands = Commands.FindIn(() => { p1.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			callback(trigger, p1);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2>(this App app, Action<TTrigger, T1, T2> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var p2 = new T2();
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			callback(trigger, p1, p2);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3>(this App app, Action<TTrigger, T1, T2, T3> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			callback(trigger, p1, p2, p3);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4>(this App app, Action<TTrigger, T1, T2, T3, T4> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			callback(trigger, p1, p2, p3, p4);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5>(this App app, Action<TTrigger, T1, T2, T3, T4, T5> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			p8.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var p1 = new T1();
		var p2 = new T2();
		var p3 = new T3();
		var p4 = new T4();
		var p5 = new T5();
		var p6 = new T6();
		var p7 = new T7();
		var p8 = new T8();
		var p9 = new T9();
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			p8.Fetch(app);
			p9.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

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
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			p8.Fetch(app);
			p9.Fetch(app);
			p10.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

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
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			p8.Fetch(app);
			p9.Fetch(app);
			p10.Fetch(app);
			p11.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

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
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			p8.Fetch(app);
			p9.Fetch(app);
			p10.Fetch(app);
			p11.Fetch(app);
			p12.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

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
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app); p13.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			p8.Fetch(app);
			p9.Fetch(app);
			p10.Fetch(app);
			p11.Fetch(app);
			p12.Fetch(app);
			p13.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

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
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app); p13.Initialize(app); p14.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			p8.Fetch(app);
			p9.Fetch(app);
			p10.Fetch(app);
			p11.Fetch(app);
			p12.Fetch(app);
			p13.Fetch(app);
			p14.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

	/// <summary>
	/// Register an observer with system parameters
	/// </summary>
	public static App AddObserver<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this App app, Action<TTrigger, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
	{
		var world = app.GetWorld();

		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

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
		var commands = Commands.FindIn(() => { p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app); p13.Initialize(app); p14.Initialize(app); p15.Initialize(app); });
		world.RegisterObserver<TTrigger>((w, trigger) =>
		{
			p1.Fetch(app);
			p2.Fetch(app);
			p3.Fetch(app);
			p4.Fetch(app);
			p5.Fetch(app);
			p6.Fetch(app);
			p7.Fetch(app);
			p8.Fetch(app);
			p9.Fetch(app);
			p10.Fetch(app);
			p11.Fetch(app);
			p12.Fetch(app);
			p13.Fetch(app);
			p14.Fetch(app);
			p15.Fetch(app);
			callback(trigger, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14, p15);
			foreach (var c in commands)
				c.Apply();
		}, runIf);

		return app;
	}

}
