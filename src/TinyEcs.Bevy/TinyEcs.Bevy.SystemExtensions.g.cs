#pragma warning disable 1591
#nullable enable

using System;

namespace TinyEcs.Bevy;

public static class SystemExtensions
{
	// ============================================================================
	// AddSystem Extensions - Fluent API (returns ISystemStageSelector)
	// ============================================================================

	public static ISystemStageSelector AddSystem<T1>(this App app, Action<T1> systemFn)
		where T1 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2>(this App app, Action<T1, T2> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3>(this App app, Action<T1, T2, T3> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4>(this App app, Action<T1, T2, T3, T4> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5>(this App app, Action<T1, T2, T3, T4, T5> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6>(this App app, Action<T1, T2, T3, T4, T5, T6> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7>(this App app, Action<T1, T2, T3, T4, T5, T6, T7> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	public static ISystemStageSelector AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new() where T16 : ISystemParam, new()
	{
		return app.AddSystem(SystemFunctionAdapters.Create(systemFn));
	}

	// ============================================================================
	// AddSystem Extensions - Direct Stage API (returns App)
	// ============================================================================

	public static App AddSystem<T1>(this App app, Stage stage, Action<T1> systemFn)
		where T1 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2>(this App app, Stage stage, Action<T1, T2> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3>(this App app, Stage stage, Action<T1, T2, T3> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4>(this App app, Stage stage, Action<T1, T2, T3, T4> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5>(this App app, Stage stage, Action<T1, T2, T3, T4, T5> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	public static App AddSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(this App app, Stage stage, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new() where T16 : ISystemParam, new()
	{
		return app.AddSystem(stage, SystemFunctionAdapters.Create(systemFn));
	}

	// ============================================================================
	// Systems on demand: RegisterSystem, with an input too, and RunSystemOnce
	// ============================================================================

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1>(this App app, Action<T1> systemFn)
		where T1 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1>(this App app, Action<T1> systemFn)
		where T1 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2>(this App app, Action<T1, T2> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2>(this App app, Action<T1, T2> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3>(this App app, Action<T1, T2, T3> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3>(this App app, Action<T1, T2, T3> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4>(this App app, Action<T1, T2, T3, T4> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4>(this App app, Action<T1, T2, T3, T4> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5>(this App app, Action<T1, T2, T3, T4, T5> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5>(this App app, Action<T1, T2, T3, T4, T5> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6>(this App app, Action<T1, T2, T3, T4, T5, T6> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6>(this App app, Action<T1, T2, T3, T4, T5, T6> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7>(this App app, Action<T1, T2, T3, T4, T5, T6, T7> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7>(this App app, Action<T1, T2, T3, T4, T5, T6, T7> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8, T9>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new() where T16 : ISystemParam, new()
		=> app.RegisterSystem(SystemFunctionAdapters.Create(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(this App app, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new() where T16 : ISystemParam, new()
		=> app.RunSystemOnce(SystemFunctionAdapters.Create(systemFn));

	/// <summary>Registers a system that is run with an input: <see cref="App.RunSystemWith"/>, <see cref="Commands.RunSystemWith"/>.</summary>
	public static SystemId<TIn> RegisterSystem<TIn>(this App app, Action<In<TIn>> systemFn)
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, new ParameterizedSystem(_ => systemFn(input)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1>(this App app, Action<In<TIn>, T1> systemFn)
		where T1 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1) => systemFn(input, p1)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2>(this App app, Action<In<TIn>, T1, T2> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2) => systemFn(input, p1, p2)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3>(this App app, Action<In<TIn>, T1, T2, T3> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3) => systemFn(input, p1, p2, p3)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4>(this App app, Action<In<TIn>, T1, T2, T3, T4> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4) => systemFn(input, p1, p2, p3, p4)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5) => systemFn(input, p1, p2, p3, p4, p5)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6) => systemFn(input, p1, p2, p3, p4, p5, p6)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7) => systemFn(input, p1, p2, p3, p4, p5, p6, p7)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7, T8>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7, T8> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8) => systemFn(input, p1, p2, p3, p4, p5, p6, p7, p8)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7, T8, T9>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7, T8, T9> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8, T9 p9) => systemFn(input, p1, p2, p3, p4, p5, p6, p7, p8, p9)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8, T9 p9, T10 p10) => systemFn(input, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8, T9 p9, T10 p10, T11 p11) => systemFn(input, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8, T9 p9, T10 p10, T11 p11, T12 p12) => systemFn(input, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8, T9 p9, T10 p10, T11 p11, T12 p12, T13 p13) => systemFn(input, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8, T9 p9, T10 p10, T11 p11, T12 p12, T13 p13, T14 p14) => systemFn(input, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14)), systemFn);
	}

	/// <inheritdoc cref="RegisterSystem{TIn}(App, Action{In{TIn}})"/>
	public static SystemId<TIn> RegisterSystem<TIn, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this App app, Action<In<TIn>, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> systemFn)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
	{
		var input = new In<TIn>();
		return app.RegisterSystem(input, SystemFunctionAdapters.Create((T1 p1, T2 p2, T3 p3, T4 p4, T5 p5, T6 p6, T7 p7, T8 p8, T9 p9, T10 p10, T11 p11, T12 p12, T13 p13, T14 p14, T15 p15) => systemFn(input, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14, p15)), systemFn);
	}

	// ============================================================================
	// RunIf Extensions - ISystemConfigurator
	// ============================================================================

	public static ISystemConfigurator RunIf<T1>(this ISystemConfigurator configurator, Func<T1, bool> condition)
		where T1 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2>(this ISystemConfigurator configurator, Func<T1, T2, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3>(this ISystemConfigurator configurator, Func<T1, T2, T3, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	public static ISystemConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(this ISystemConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new() where T16 : ISystemParam, new()
		=> configurator.RunIf(((SystemConfigurator)configurator).App.When(condition));

	// ============================================================================
	// RunIf Extensions - SetConfigurator
	// ============================================================================

	public static SetConfigurator RunIf<T1>(this SetConfigurator configurator, Func<T1, bool> condition)
		where T1 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2>(this SetConfigurator configurator, Func<T1, T2, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3>(this SetConfigurator configurator, Func<T1, T2, T3, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4>(this SetConfigurator configurator, Func<T1, T2, T3, T4, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

	public static SetConfigurator RunIf<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(this SetConfigurator configurator, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new() where T16 : ISystemParam, new()
		=> configurator.RunIf(configurator.App.When(condition));

}

/// <summary>
/// <c>app.When((Res&lt;Paused&gt; p) => !p.Value.On)</c>: a run condition with system parameters, for what
/// takes a plain <c>Func&lt;World, bool&gt;</c>, as the <c>runIf</c> of an observer. Make it once, where the
/// plugin builds, and share it.
/// </summary>
public static class ConditionExtensions
{
	public static Func<World, bool> When<T1>(this App app, Func<T1, bool> condition)
		where T1 : ISystemParam, new()
	{
		var p1 = new T1();
		p1.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app);
			return condition(p1);
		}, p1).Holds;
	}

	public static Func<World, bool> When<T1, T2>(this App app, Func<T1, T2, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2();
		p1.Initialize(app); p2.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app);
			return condition(p1, p2);
		}, p1, p2).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3>(this App app, Func<T1, T2, T3, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app);
			return condition(p1, p2, p3);
		}, p1, p2, p3).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4>(this App app, Func<T1, T2, T3, T4, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app);
			return condition(p1, p2, p3, p4);
		}, p1, p2, p3, p4).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5>(this App app, Func<T1, T2, T3, T4, T5, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app);
			return condition(p1, p2, p3, p4, p5);
		}, p1, p2, p3, p4, p5).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6>(this App app, Func<T1, T2, T3, T4, T5, T6, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6);
		}, p1, p2, p3, p4, p5, p6).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7);
		}, p1, p2, p3, p4, p5, p6, p7).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8);
		}, p1, p2, p3, p4, p5, p6, p7, p8).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8, T9>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8(); var p9 = new T9();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app); p9.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8, p9);
		}, p1, p2, p3, p4, p5, p6, p7, p8, p9).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8(); var p9 = new T9(); var p10 = new T10();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app); p9.Fetch(app); p10.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8, p9, p10);
		}, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8(); var p9 = new T9(); var p10 = new T10(); var p11 = new T11();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app); p9.Fetch(app); p10.Fetch(app); p11.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11);
		}, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8(); var p9 = new T9(); var p10 = new T10(); var p11 = new T11(); var p12 = new T12();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app); p9.Fetch(app); p10.Fetch(app); p11.Fetch(app); p12.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12);
		}, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8(); var p9 = new T9(); var p10 = new T10(); var p11 = new T11(); var p12 = new T12(); var p13 = new T13();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app); p13.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app); p9.Fetch(app); p10.Fetch(app); p11.Fetch(app); p12.Fetch(app); p13.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13);
		}, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8(); var p9 = new T9(); var p10 = new T10(); var p11 = new T11(); var p12 = new T12(); var p13 = new T13(); var p14 = new T14();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app); p13.Initialize(app); p14.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app); p9.Fetch(app); p10.Fetch(app); p11.Fetch(app); p12.Fetch(app); p13.Fetch(app); p14.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14);
		}, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8(); var p9 = new T9(); var p10 = new T10(); var p11 = new T11(); var p12 = new T12(); var p13 = new T13(); var p14 = new T14(); var p15 = new T15();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app); p13.Initialize(app); p14.Initialize(app); p15.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app); p9.Fetch(app); p10.Fetch(app); p11.Fetch(app); p12.Fetch(app); p13.Fetch(app); p14.Fetch(app); p15.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14, p15);
		}, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14, p15).Holds;
	}

	public static Func<World, bool> When<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>(this App app, Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, bool> condition)
		where T1 : ISystemParam, new() where T2 : ISystemParam, new() where T3 : ISystemParam, new() where T4 : ISystemParam, new() where T5 : ISystemParam, new() where T6 : ISystemParam, new() where T7 : ISystemParam, new() where T8 : ISystemParam, new() where T9 : ISystemParam, new() where T10 : ISystemParam, new() where T11 : ISystemParam, new() where T12 : ISystemParam, new() where T13 : ISystemParam, new() where T14 : ISystemParam, new() where T15 : ISystemParam, new() where T16 : ISystemParam, new()
	{
		var p1 = new T1(); var p2 = new T2(); var p3 = new T3(); var p4 = new T4(); var p5 = new T5(); var p6 = new T6(); var p7 = new T7(); var p8 = new T8(); var p9 = new T9(); var p10 = new T10(); var p11 = new T11(); var p12 = new T12(); var p13 = new T13(); var p14 = new T14(); var p15 = new T15(); var p16 = new T16();
		p1.Initialize(app); p2.Initialize(app); p3.Initialize(app); p4.Initialize(app); p5.Initialize(app); p6.Initialize(app); p7.Initialize(app); p8.Initialize(app); p9.Initialize(app); p10.Initialize(app); p11.Initialize(app); p12.Initialize(app); p13.Initialize(app); p14.Initialize(app); p15.Initialize(app); p16.Initialize(app);
		return new RunCondition(() =>
		{
			p1.Fetch(app); p2.Fetch(app); p3.Fetch(app); p4.Fetch(app); p5.Fetch(app); p6.Fetch(app); p7.Fetch(app); p8.Fetch(app); p9.Fetch(app); p10.Fetch(app); p11.Fetch(app); p12.Fetch(app); p13.Fetch(app); p14.Fetch(app); p15.Fetch(app); p16.Fetch(app);
			return condition(p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14, p15, p16);
		}, p1, p2, p3, p4, p5, p6, p7, p8, p9, p10, p11, p12, p13, p14, p15, p16).Holds;
	}

}
