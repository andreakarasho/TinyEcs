#pragma warning disable 1591
#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace TinyEcs.Bevy
{
#if NET9_0_OR_GREATER
    public ref struct Filter<T0> : IFilter<Filter<T0>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0> IQueryIterator<Filter<T0>>.Current => ref this;

        static Filter<T0> IFilter<Filter<T0>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0> IQueryIterator<Filter<T0>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
            return i0;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            return i0;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0> : IFilter<Or<T0>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0> IQueryIterator<Or<T0>>.Current => ref this;

        static Or<T0> IFilter<Or<T0>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0> IQueryIterator<Or<T0>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            return i0;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            return _on0;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1> : IFilter<Filter<T0, T1>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1> IQueryIterator<Filter<T0, T1>>.Current => ref this;

        static Filter<T0, T1> IFilter<Filter<T0, T1>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1> IQueryIterator<Filter<T0, T1>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
            return i0 && i1;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            return i0 && i1;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1> : IFilter<Or<T0, T1>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1> IQueryIterator<Or<T0, T1>>.Current => ref this;

        static Or<T0, T1> IFilter<Or<T0, T1>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1> IQueryIterator<Or<T0, T1>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            return i0 || i1;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            return _on0 || _on1;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2> : IFilter<Filter<T0, T1, T2>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2> IQueryIterator<Filter<T0, T1, T2>>.Current => ref this;

        static Filter<T0, T1, T2> IFilter<Filter<T0, T1, T2>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2> IQueryIterator<Filter<T0, T1, T2>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
            return i0 && i1 && i2;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            return i0 && i1 && i2;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2> : IFilter<Or<T0, T1, T2>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2> IQueryIterator<Or<T0, T1, T2>>.Current => ref this;

        static Or<T0, T1, T2> IFilter<Or<T0, T1, T2>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2> IQueryIterator<Or<T0, T1, T2>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            return i0 || i1 || i2;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            return _on0 || _on1 || _on2;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3> : IFilter<Filter<T0, T1, T2, T3>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3> IQueryIterator<Filter<T0, T1, T2, T3>>.Current => ref this;

        static Filter<T0, T1, T2, T3> IFilter<Filter<T0, T1, T2, T3>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3> IQueryIterator<Filter<T0, T1, T2, T3>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
            return i0 && i1 && i2 && i3;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            return i0 && i1 && i2 && i3;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3> : IFilter<Or<T0, T1, T2, T3>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3> IQueryIterator<Or<T0, T1, T2, T3>>.Current => ref this;

        static Or<T0, T1, T2, T3> IFilter<Or<T0, T1, T2, T3>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3> IQueryIterator<Or<T0, T1, T2, T3>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            return i0 || i1 || i2 || i3;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            return _on0 || _on1 || _on2 || _on3;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4> : IFilter<Filter<T0, T1, T2, T3, T4>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4> IQueryIterator<Filter<T0, T1, T2, T3, T4>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4> IFilter<Filter<T0, T1, T2, T3, T4>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4> IQueryIterator<Filter<T0, T1, T2, T3, T4>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
            return i0 && i1 && i2 && i3 && i4;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4> : IFilter<Or<T0, T1, T2, T3, T4>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4> IQueryIterator<Or<T0, T1, T2, T3, T4>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4> IFilter<Or<T0, T1, T2, T3, T4>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4> IQueryIterator<Or<T0, T1, T2, T3, T4>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            return i0 || i1 || i2 || i3 || i4;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5> : IFilter<Filter<T0, T1, T2, T3, T4, T5>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5> IFilter<Filter<T0, T1, T2, T3, T4, T5>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5> : IFilter<Or<T0, T1, T2, T3, T4, T5>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5> IQueryIterator<Or<T0, T1, T2, T3, T4, T5>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5> IFilter<Or<T0, T1, T2, T3, T4, T5>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5> IQueryIterator<Or<T0, T1, T2, T3, T4, T5>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6> IFilter<Or<T0, T1, T2, T3, T4, T5, T6>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
			T8.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
			var i8 = _iter8.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype) && T8.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            var i8 = _iter8.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
            _iter8.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7, T8> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7, _on8;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            T8.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7, T8> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7, T8> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7, T8> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            var i8 = _on8 && _iter8.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7 || i8;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype) || T8.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            _on8 = _iter8.EnterChunk(chunk) && T8.Matches(chunk.Archetype);
            if (!_on8) _iter8.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7 || _on8;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
            if (_on8) _iter8.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
			T8.Build(builder);
			T9.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
			var i8 = _iter8.MoveNext();
			var i9 = _iter9.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype) && T8.Matches(archetype) && T9.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            var i8 = _iter8.EnterChunk(chunk);
            var i9 = _iter9.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
            _iter8.SkipChunk();
            _iter9.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7, _on8, _on9;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            T8.Build(branches);
            T9.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            var i8 = _on8 && _iter8.MoveNext();
            var i9 = _on9 && _iter9.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7 || i8 || i9;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype) || T8.Matches(archetype) || T9.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            _on8 = _iter8.EnterChunk(chunk) && T8.Matches(chunk.Archetype);
            if (!_on8) _iter8.SkipChunk();
            _on9 = _iter9.EnterChunk(chunk) && T9.Matches(chunk.Archetype);
            if (!_on9) _iter9.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7 || _on8 || _on9;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
            if (_on8) _iter8.SkipChunk();
            if (_on9) _iter9.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
			T8.Build(builder);
			T9.Build(builder);
			T10.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
			var i8 = _iter8.MoveNext();
			var i9 = _iter9.MoveNext();
			var i10 = _iter10.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype) && T8.Matches(archetype) && T9.Matches(archetype) && T10.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            var i8 = _iter8.EnterChunk(chunk);
            var i9 = _iter9.EnterChunk(chunk);
            var i10 = _iter10.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
            _iter8.SkipChunk();
            _iter9.SkipChunk();
            _iter10.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7, _on8, _on9, _on10;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            T8.Build(branches);
            T9.Build(branches);
            T10.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            var i8 = _on8 && _iter8.MoveNext();
            var i9 = _on9 && _iter9.MoveNext();
            var i10 = _on10 && _iter10.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7 || i8 || i9 || i10;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype) || T8.Matches(archetype) || T9.Matches(archetype) || T10.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            _on8 = _iter8.EnterChunk(chunk) && T8.Matches(chunk.Archetype);
            if (!_on8) _iter8.SkipChunk();
            _on9 = _iter9.EnterChunk(chunk) && T9.Matches(chunk.Archetype);
            if (!_on9) _iter9.SkipChunk();
            _on10 = _iter10.EnterChunk(chunk) && T10.Matches(chunk.Archetype);
            if (!_on10) _iter10.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7 || _on8 || _on9 || _on10;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
            if (_on8) _iter8.SkipChunk();
            if (_on9) _iter9.SkipChunk();
            if (_on10) _iter10.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
			T8.Build(builder);
			T9.Build(builder);
			T10.Build(builder);
			T11.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
			var i8 = _iter8.MoveNext();
			var i9 = _iter9.MoveNext();
			var i10 = _iter10.MoveNext();
			var i11 = _iter11.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype) && T8.Matches(archetype) && T9.Matches(archetype) && T10.Matches(archetype) && T11.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            var i8 = _iter8.EnterChunk(chunk);
            var i9 = _iter9.EnterChunk(chunk);
            var i10 = _iter10.EnterChunk(chunk);
            var i11 = _iter11.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
            _iter8.SkipChunk();
            _iter9.SkipChunk();
            _iter10.SkipChunk();
            _iter11.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7, _on8, _on9, _on10, _on11;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            T8.Build(branches);
            T9.Build(branches);
            T10.Build(branches);
            T11.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            var i8 = _on8 && _iter8.MoveNext();
            var i9 = _on9 && _iter9.MoveNext();
            var i10 = _on10 && _iter10.MoveNext();
            var i11 = _on11 && _iter11.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7 || i8 || i9 || i10 || i11;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype) || T8.Matches(archetype) || T9.Matches(archetype) || T10.Matches(archetype) || T11.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            _on8 = _iter8.EnterChunk(chunk) && T8.Matches(chunk.Archetype);
            if (!_on8) _iter8.SkipChunk();
            _on9 = _iter9.EnterChunk(chunk) && T9.Matches(chunk.Archetype);
            if (!_on9) _iter9.SkipChunk();
            _on10 = _iter10.EnterChunk(chunk) && T10.Matches(chunk.Archetype);
            if (!_on10) _iter10.SkipChunk();
            _on11 = _iter11.EnterChunk(chunk) && T11.Matches(chunk.Archetype);
            if (!_on11) _iter11.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7 || _on8 || _on9 || _on10 || _on11;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
            if (_on8) _iter8.SkipChunk();
            if (_on9) _iter9.SkipChunk();
            if (_on10) _iter10.SkipChunk();
            if (_on11) _iter11.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
		where T12 : struct, IFilter<T12>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
		private T12 _iter12;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
			_iter12 = T12.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
			T8.Build(builder);
			T9.Build(builder);
			T10.Build(builder);
			T11.Build(builder);
			T12.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
			var i8 = _iter8.MoveNext();
			var i9 = _iter9.MoveNext();
			var i10 = _iter10.MoveNext();
			var i11 = _iter11.MoveNext();
			var i12 = _iter12.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11 && i12;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            AppendTypes(builder, T12.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            AppendTypes(builder, T12.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
			_iter12.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype) && T8.Matches(archetype) && T9.Matches(archetype) && T10.Matches(archetype) && T11.Matches(archetype) && T12.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            var i8 = _iter8.EnterChunk(chunk);
            var i9 = _iter9.EnterChunk(chunk);
            var i10 = _iter10.EnterChunk(chunk);
            var i11 = _iter11.EnterChunk(chunk);
            var i12 = _iter12.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11 && i12;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
            _iter8.SkipChunk();
            _iter9.SkipChunk();
            _iter10.SkipChunk();
            _iter11.SkipChunk();
            _iter12.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
		where T12 : struct, IFilter<T12>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
		private T12 _iter12;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7, _on8, _on9, _on10, _on11, _on12;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
			_iter12 = T12.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            T8.Build(branches);
            T9.Build(branches);
            T10.Build(branches);
            T11.Build(branches);
            T12.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            var i8 = _on8 && _iter8.MoveNext();
            var i9 = _on9 && _iter9.MoveNext();
            var i10 = _on10 && _iter10.MoveNext();
            var i11 = _on11 && _iter11.MoveNext();
            var i12 = _on12 && _iter12.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7 || i8 || i9 || i10 || i11 || i12;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            AppendTypes(builder, T12.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            AppendTypes(builder, T12.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
			_iter12.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype) || T8.Matches(archetype) || T9.Matches(archetype) || T10.Matches(archetype) || T11.Matches(archetype) || T12.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            _on8 = _iter8.EnterChunk(chunk) && T8.Matches(chunk.Archetype);
            if (!_on8) _iter8.SkipChunk();
            _on9 = _iter9.EnterChunk(chunk) && T9.Matches(chunk.Archetype);
            if (!_on9) _iter9.SkipChunk();
            _on10 = _iter10.EnterChunk(chunk) && T10.Matches(chunk.Archetype);
            if (!_on10) _iter10.SkipChunk();
            _on11 = _iter11.EnterChunk(chunk) && T11.Matches(chunk.Archetype);
            if (!_on11) _iter11.SkipChunk();
            _on12 = _iter12.EnterChunk(chunk) && T12.Matches(chunk.Archetype);
            if (!_on12) _iter12.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7 || _on8 || _on9 || _on10 || _on11 || _on12;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
            if (_on8) _iter8.SkipChunk();
            if (_on9) _iter9.SkipChunk();
            if (_on10) _iter10.SkipChunk();
            if (_on11) _iter11.SkipChunk();
            if (_on12) _iter12.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
		where T12 : struct, IFilter<T12>, IQueryFilterAccess, allows ref struct
		where T13 : struct, IFilter<T13>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
		private T12 _iter12;
		private T13 _iter13;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
			_iter12 = T12.CreateIterator(iterator);
			_iter13 = T13.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
			T8.Build(builder);
			T9.Build(builder);
			T10.Build(builder);
			T11.Build(builder);
			T12.Build(builder);
			T13.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
			var i8 = _iter8.MoveNext();
			var i9 = _iter9.MoveNext();
			var i10 = _iter10.MoveNext();
			var i11 = _iter11.MoveNext();
			var i12 = _iter12.MoveNext();
			var i13 = _iter13.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11 && i12 && i13;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            AppendTypes(builder, T12.ReadComponents);
            AppendTypes(builder, T13.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            AppendTypes(builder, T12.WriteComponents);
            AppendTypes(builder, T13.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
			_iter12.SetTicks(lastRun, thisRun);
			_iter13.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype) && T8.Matches(archetype) && T9.Matches(archetype) && T10.Matches(archetype) && T11.Matches(archetype) && T12.Matches(archetype) && T13.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            var i8 = _iter8.EnterChunk(chunk);
            var i9 = _iter9.EnterChunk(chunk);
            var i10 = _iter10.EnterChunk(chunk);
            var i11 = _iter11.EnterChunk(chunk);
            var i12 = _iter12.EnterChunk(chunk);
            var i13 = _iter13.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11 && i12 && i13;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
            _iter8.SkipChunk();
            _iter9.SkipChunk();
            _iter10.SkipChunk();
            _iter11.SkipChunk();
            _iter12.SkipChunk();
            _iter13.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
		where T12 : struct, IFilter<T12>, IQueryFilterAccess, allows ref struct
		where T13 : struct, IFilter<T13>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
		private T12 _iter12;
		private T13 _iter13;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7, _on8, _on9, _on10, _on11, _on12, _on13;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
			_iter12 = T12.CreateIterator(iterator);
			_iter13 = T13.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            T8.Build(branches);
            T9.Build(branches);
            T10.Build(branches);
            T11.Build(branches);
            T12.Build(branches);
            T13.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            var i8 = _on8 && _iter8.MoveNext();
            var i9 = _on9 && _iter9.MoveNext();
            var i10 = _on10 && _iter10.MoveNext();
            var i11 = _on11 && _iter11.MoveNext();
            var i12 = _on12 && _iter12.MoveNext();
            var i13 = _on13 && _iter13.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7 || i8 || i9 || i10 || i11 || i12 || i13;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            AppendTypes(builder, T12.ReadComponents);
            AppendTypes(builder, T13.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            AppendTypes(builder, T12.WriteComponents);
            AppendTypes(builder, T13.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
			_iter12.SetTicks(lastRun, thisRun);
			_iter13.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype) || T8.Matches(archetype) || T9.Matches(archetype) || T10.Matches(archetype) || T11.Matches(archetype) || T12.Matches(archetype) || T13.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            _on8 = _iter8.EnterChunk(chunk) && T8.Matches(chunk.Archetype);
            if (!_on8) _iter8.SkipChunk();
            _on9 = _iter9.EnterChunk(chunk) && T9.Matches(chunk.Archetype);
            if (!_on9) _iter9.SkipChunk();
            _on10 = _iter10.EnterChunk(chunk) && T10.Matches(chunk.Archetype);
            if (!_on10) _iter10.SkipChunk();
            _on11 = _iter11.EnterChunk(chunk) && T11.Matches(chunk.Archetype);
            if (!_on11) _iter11.SkipChunk();
            _on12 = _iter12.EnterChunk(chunk) && T12.Matches(chunk.Archetype);
            if (!_on12) _iter12.SkipChunk();
            _on13 = _iter13.EnterChunk(chunk) && T13.Matches(chunk.Archetype);
            if (!_on13) _iter13.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7 || _on8 || _on9 || _on10 || _on11 || _on12 || _on13;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
            if (_on8) _iter8.SkipChunk();
            if (_on9) _iter9.SkipChunk();
            if (_on10) _iter10.SkipChunk();
            if (_on11) _iter11.SkipChunk();
            if (_on12) _iter12.SkipChunk();
            if (_on13) _iter13.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
		where T12 : struct, IFilter<T12>, IQueryFilterAccess, allows ref struct
		where T13 : struct, IFilter<T13>, IQueryFilterAccess, allows ref struct
		where T14 : struct, IFilter<T14>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
		private T12 _iter12;
		private T13 _iter13;
		private T14 _iter14;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
			_iter12 = T12.CreateIterator(iterator);
			_iter13 = T13.CreateIterator(iterator);
			_iter14 = T14.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
			T8.Build(builder);
			T9.Build(builder);
			T10.Build(builder);
			T11.Build(builder);
			T12.Build(builder);
			T13.Build(builder);
			T14.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
			var i8 = _iter8.MoveNext();
			var i9 = _iter9.MoveNext();
			var i10 = _iter10.MoveNext();
			var i11 = _iter11.MoveNext();
			var i12 = _iter12.MoveNext();
			var i13 = _iter13.MoveNext();
			var i14 = _iter14.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11 && i12 && i13 && i14;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            AppendTypes(builder, T12.ReadComponents);
            AppendTypes(builder, T13.ReadComponents);
            AppendTypes(builder, T14.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            AppendTypes(builder, T12.WriteComponents);
            AppendTypes(builder, T13.WriteComponents);
            AppendTypes(builder, T14.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
			_iter12.SetTicks(lastRun, thisRun);
			_iter13.SetTicks(lastRun, thisRun);
			_iter14.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype) && T8.Matches(archetype) && T9.Matches(archetype) && T10.Matches(archetype) && T11.Matches(archetype) && T12.Matches(archetype) && T13.Matches(archetype) && T14.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            var i8 = _iter8.EnterChunk(chunk);
            var i9 = _iter9.EnterChunk(chunk);
            var i10 = _iter10.EnterChunk(chunk);
            var i11 = _iter11.EnterChunk(chunk);
            var i12 = _iter12.EnterChunk(chunk);
            var i13 = _iter13.EnterChunk(chunk);
            var i14 = _iter14.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11 && i12 && i13 && i14;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
            _iter8.SkipChunk();
            _iter9.SkipChunk();
            _iter10.SkipChunk();
            _iter11.SkipChunk();
            _iter12.SkipChunk();
            _iter13.SkipChunk();
            _iter14.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
		where T12 : struct, IFilter<T12>, IQueryFilterAccess, allows ref struct
		where T13 : struct, IFilter<T13>, IQueryFilterAccess, allows ref struct
		where T14 : struct, IFilter<T14>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
		private T12 _iter12;
		private T13 _iter13;
		private T14 _iter14;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7, _on8, _on9, _on10, _on11, _on12, _on13, _on14;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
			_iter12 = T12.CreateIterator(iterator);
			_iter13 = T13.CreateIterator(iterator);
			_iter14 = T14.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            T8.Build(branches);
            T9.Build(branches);
            T10.Build(branches);
            T11.Build(branches);
            T12.Build(branches);
            T13.Build(branches);
            T14.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            var i8 = _on8 && _iter8.MoveNext();
            var i9 = _on9 && _iter9.MoveNext();
            var i10 = _on10 && _iter10.MoveNext();
            var i11 = _on11 && _iter11.MoveNext();
            var i12 = _on12 && _iter12.MoveNext();
            var i13 = _on13 && _iter13.MoveNext();
            var i14 = _on14 && _iter14.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7 || i8 || i9 || i10 || i11 || i12 || i13 || i14;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            AppendTypes(builder, T12.ReadComponents);
            AppendTypes(builder, T13.ReadComponents);
            AppendTypes(builder, T14.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            AppendTypes(builder, T12.WriteComponents);
            AppendTypes(builder, T13.WriteComponents);
            AppendTypes(builder, T14.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
			_iter12.SetTicks(lastRun, thisRun);
			_iter13.SetTicks(lastRun, thisRun);
			_iter14.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype) || T8.Matches(archetype) || T9.Matches(archetype) || T10.Matches(archetype) || T11.Matches(archetype) || T12.Matches(archetype) || T13.Matches(archetype) || T14.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            _on8 = _iter8.EnterChunk(chunk) && T8.Matches(chunk.Archetype);
            if (!_on8) _iter8.SkipChunk();
            _on9 = _iter9.EnterChunk(chunk) && T9.Matches(chunk.Archetype);
            if (!_on9) _iter9.SkipChunk();
            _on10 = _iter10.EnterChunk(chunk) && T10.Matches(chunk.Archetype);
            if (!_on10) _iter10.SkipChunk();
            _on11 = _iter11.EnterChunk(chunk) && T11.Matches(chunk.Archetype);
            if (!_on11) _iter11.SkipChunk();
            _on12 = _iter12.EnterChunk(chunk) && T12.Matches(chunk.Archetype);
            if (!_on12) _iter12.SkipChunk();
            _on13 = _iter13.EnterChunk(chunk) && T13.Matches(chunk.Archetype);
            if (!_on13) _iter13.SkipChunk();
            _on14 = _iter14.EnterChunk(chunk) && T14.Matches(chunk.Archetype);
            if (!_on14) _iter14.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7 || _on8 || _on9 || _on10 || _on11 || _on12 || _on13 || _on14;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
            if (_on8) _iter8.SkipChunk();
            if (_on9) _iter9.SkipChunk();
            if (_on10) _iter10.SkipChunk();
            if (_on11) _iter11.SkipChunk();
            if (_on12) _iter12.SkipChunk();
            if (_on13) _iter13.SkipChunk();
            if (_on14) _iter14.SkipChunk();
        }
    }

    public ref struct Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> : IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
		where T12 : struct, IFilter<T12>, IQueryFilterAccess, allows ref struct
		where T13 : struct, IFilter<T13>, IQueryFilterAccess, allows ref struct
		where T14 : struct, IFilter<T14>, IQueryFilterAccess, allows ref struct
		where T15 : struct, IFilter<T15>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
		private T12 _iter12;
		private T13 _iter13;
		private T14 _iter14;
		private T15 _iter15;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Filter(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
			_iter12 = T12.CreateIterator(iterator);
			_iter13 = T13.CreateIterator(iterator);
			_iter14 = T14.CreateIterator(iterator);
			_iter15 = T15.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            T0.Build(builder);
			T1.Build(builder);
			T2.Build(builder);
			T3.Build(builder);
			T4.Build(builder);
			T5.Build(builder);
			T6.Build(builder);
			T7.Build(builder);
			T8.Build(builder);
			T9.Build(builder);
			T10.Build(builder);
			T11.Build(builder);
			T12.Build(builder);
			T13.Build(builder);
			T14.Build(builder);
			T15.Build(builder);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>.Current => ref this;

        static Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> IFilter<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Filter<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>.MoveNext()
        {
            var i0 = _iter0.MoveNext();
			var i1 = _iter1.MoveNext();
			var i2 = _iter2.MoveNext();
			var i3 = _iter3.MoveNext();
			var i4 = _iter4.MoveNext();
			var i5 = _iter5.MoveNext();
			var i6 = _iter6.MoveNext();
			var i7 = _iter7.MoveNext();
			var i8 = _iter8.MoveNext();
			var i9 = _iter9.MoveNext();
			var i10 = _iter10.MoveNext();
			var i11 = _iter11.MoveNext();
			var i12 = _iter12.MoveNext();
			var i13 = _iter13.MoveNext();
			var i14 = _iter14.MoveNext();
			var i15 = _iter15.MoveNext();
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11 && i12 && i13 && i14 && i15;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            AppendTypes(builder, T12.ReadComponents);
            AppendTypes(builder, T13.ReadComponents);
            AppendTypes(builder, T14.ReadComponents);
            AppendTypes(builder, T15.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            AppendTypes(builder, T12.WriteComponents);
            AppendTypes(builder, T13.WriteComponents);
            AppendTypes(builder, T14.WriteComponents);
            AppendTypes(builder, T15.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
			_iter12.SetTicks(lastRun, thisRun);
			_iter13.SetTicks(lastRun, thisRun);
			_iter14.SetTicks(lastRun, thisRun);
			_iter15.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) && T1.Matches(archetype) && T2.Matches(archetype) && T3.Matches(archetype) && T4.Matches(archetype) && T5.Matches(archetype) && T6.Matches(archetype) && T7.Matches(archetype) && T8.Matches(archetype) && T9.Matches(archetype) && T10.Matches(archetype) && T11.Matches(archetype) && T12.Matches(archetype) && T13.Matches(archetype) && T14.Matches(archetype) && T15.Matches(archetype);

        // Every sub filter is told, whatever the others answer: an Or picks its branches here.
        public bool EnterChunk(in QueryIterator chunk)
        {
            var i0 = _iter0.EnterChunk(chunk);
            var i1 = _iter1.EnterChunk(chunk);
            var i2 = _iter2.EnterChunk(chunk);
            var i3 = _iter3.EnterChunk(chunk);
            var i4 = _iter4.EnterChunk(chunk);
            var i5 = _iter5.EnterChunk(chunk);
            var i6 = _iter6.EnterChunk(chunk);
            var i7 = _iter7.EnterChunk(chunk);
            var i8 = _iter8.EnterChunk(chunk);
            var i9 = _iter9.EnterChunk(chunk);
            var i10 = _iter10.EnterChunk(chunk);
            var i11 = _iter11.EnterChunk(chunk);
            var i12 = _iter12.EnterChunk(chunk);
            var i13 = _iter13.EnterChunk(chunk);
            var i14 = _iter14.EnterChunk(chunk);
            var i15 = _iter15.EnterChunk(chunk);
            return i0 && i1 && i2 && i3 && i4 && i5 && i6 && i7 && i8 && i9 && i10 && i11 && i12 && i13 && i14 && i15;
        }

        public void SkipChunk()
        {
            _iter0.SkipChunk();
            _iter1.SkipChunk();
            _iter2.SkipChunk();
            _iter3.SkipChunk();
            _iter4.SkipChunk();
            _iter5.SkipChunk();
            _iter6.SkipChunk();
            _iter7.SkipChunk();
            _iter8.SkipChunk();
            _iter9.SkipChunk();
            _iter10.SkipChunk();
            _iter11.SkipChunk();
            _iter12.SkipChunk();
            _iter13.SkipChunk();
            _iter14.SkipChunk();
            _iter15.SkipChunk();
        }
    }

    /// <summary>
    /// Passes the rows that at least one of its filters passes (bevy_ecs's <c>Or</c>):
    /// <c>Or&lt;Changed&lt;Position&gt;, Changed&lt;Rotation&gt;&gt;</c>. A <c>Filter</c> inside it is a branch of
    /// several conditions; <c>Optional</c> and <c>MarkChanged</c> have no meaning as a branch.
    /// </summary>
    public ref struct Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> : IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>, IQueryFilterAccess
        where T0 : struct, IFilter<T0>, IQueryFilterAccess, allows ref struct
		where T1 : struct, IFilter<T1>, IQueryFilterAccess, allows ref struct
		where T2 : struct, IFilter<T2>, IQueryFilterAccess, allows ref struct
		where T3 : struct, IFilter<T3>, IQueryFilterAccess, allows ref struct
		where T4 : struct, IFilter<T4>, IQueryFilterAccess, allows ref struct
		where T5 : struct, IFilter<T5>, IQueryFilterAccess, allows ref struct
		where T6 : struct, IFilter<T6>, IQueryFilterAccess, allows ref struct
		where T7 : struct, IFilter<T7>, IQueryFilterAccess, allows ref struct
		where T8 : struct, IFilter<T8>, IQueryFilterAccess, allows ref struct
		where T9 : struct, IFilter<T9>, IQueryFilterAccess, allows ref struct
		where T10 : struct, IFilter<T10>, IQueryFilterAccess, allows ref struct
		where T11 : struct, IFilter<T11>, IQueryFilterAccess, allows ref struct
		where T12 : struct, IFilter<T12>, IQueryFilterAccess, allows ref struct
		where T13 : struct, IFilter<T13>, IQueryFilterAccess, allows ref struct
		where T14 : struct, IFilter<T14>, IQueryFilterAccess, allows ref struct
		where T15 : struct, IFilter<T15>, IQueryFilterAccess, allows ref struct
    {
        private QueryIterator _iterator;
        private T0 _iter0;
		private T1 _iter1;
		private T2 _iter2;
		private T3 _iter3;
		private T4 _iter4;
		private T5 _iter5;
		private T6 _iter6;
		private T7 _iter7;
		private T8 _iter8;
		private T9 _iter9;
		private T10 _iter10;
		private T11 _iter11;
		private T12 _iter12;
		private T13 _iter13;
		private T14 _iter14;
		private T15 _iter15;
        // The branches that can pass a row of the current chunk. The others already skipped it.
        private bool _on0, _on1, _on2, _on3, _on4, _on5, _on6, _on7, _on8, _on9, _on10, _on11, _on12, _on13, _on14, _on15;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Or(QueryIterator iterator)
        {
            _iterator = iterator;
            _iter0 = T0.CreateIterator(iterator);
			_iter1 = T1.CreateIterator(iterator);
			_iter2 = T2.CreateIterator(iterator);
			_iter3 = T3.CreateIterator(iterator);
			_iter4 = T4.CreateIterator(iterator);
			_iter5 = T5.CreateIterator(iterator);
			_iter6 = T6.CreateIterator(iterator);
			_iter7 = T7.CreateIterator(iterator);
			_iter8 = T8.CreateIterator(iterator);
			_iter9 = T9.CreateIterator(iterator);
			_iter10 = T10.CreateIterator(iterator);
			_iter11 = T11.CreateIterator(iterator);
			_iter12 = T12.CreateIterator(iterator);
			_iter13 = T13.CreateIterator(iterator);
			_iter14 = T14.CreateIterator(iterator);
			_iter15 = T15.CreateIterator(iterator);
        }

        public static void Build(QueryBuilder builder)
        {
            var branches = builder.World.QueryBuilder();
            T0.Build(branches);
            T1.Build(branches);
            T2.Build(branches);
            T3.Build(branches);
            T4.Build(branches);
            T5.Build(branches);
            T6.Build(branches);
            T7.Build(branches);
            T8.Build(branches);
            T9.Build(branches);
            T10.Build(branches);
            T11.Build(branches);
            T12.Build(branches);
            T13.Build(branches);
            T14.Build(branches);
            T15.Build(branches);
            builder.Where(Matches, branches);
        }

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        ref Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>.Current => ref this;

        static Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> IFilter<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>.CreateIterator(QueryIterator iterator)
        {
            return new(iterator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        readonly Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15> IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>.GetEnumerator()
        {
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool IQueryIterator<Or<T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>>.MoveNext()
        {
            var i0 = _on0 && _iter0.MoveNext();
            var i1 = _on1 && _iter1.MoveNext();
            var i2 = _on2 && _iter2.MoveNext();
            var i3 = _on3 && _iter3.MoveNext();
            var i4 = _on4 && _iter4.MoveNext();
            var i5 = _on5 && _iter5.MoveNext();
            var i6 = _on6 && _iter6.MoveNext();
            var i7 = _on7 && _iter7.MoveNext();
            var i8 = _on8 && _iter8.MoveNext();
            var i9 = _on9 && _iter9.MoveNext();
            var i10 = _on10 && _iter10.MoveNext();
            var i11 = _on11 && _iter11.MoveNext();
            var i12 = _on12 && _iter12.MoveNext();
            var i13 = _on13 && _iter13.MoveNext();
            var i14 = _on14 && _iter14.MoveNext();
            var i15 = _on15 && _iter15.MoveNext();
            return i0 || i1 || i2 || i3 || i4 || i5 || i6 || i7 || i8 || i9 || i10 || i11 || i12 || i13 || i14 || i15;
        }

        private static Type[] BuildReadComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.ReadComponents);
            AppendTypes(builder, T1.ReadComponents);
            AppendTypes(builder, T2.ReadComponents);
            AppendTypes(builder, T3.ReadComponents);
            AppendTypes(builder, T4.ReadComponents);
            AppendTypes(builder, T5.ReadComponents);
            AppendTypes(builder, T6.ReadComponents);
            AppendTypes(builder, T7.ReadComponents);
            AppendTypes(builder, T8.ReadComponents);
            AppendTypes(builder, T9.ReadComponents);
            AppendTypes(builder, T10.ReadComponents);
            AppendTypes(builder, T11.ReadComponents);
            AppendTypes(builder, T12.ReadComponents);
            AppendTypes(builder, T13.ReadComponents);
            AppendTypes(builder, T14.ReadComponents);
            AppendTypes(builder, T15.ReadComponents);
            return builder.ToArray();
        }

        private static Type[] BuildWriteComponents()
        {
            var builder = new List<Type>();
            AppendTypes(builder, T0.WriteComponents);
            AppendTypes(builder, T1.WriteComponents);
            AppendTypes(builder, T2.WriteComponents);
            AppendTypes(builder, T3.WriteComponents);
            AppendTypes(builder, T4.WriteComponents);
            AppendTypes(builder, T5.WriteComponents);
            AppendTypes(builder, T6.WriteComponents);
            AppendTypes(builder, T7.WriteComponents);
            AppendTypes(builder, T8.WriteComponents);
            AppendTypes(builder, T9.WriteComponents);
            AppendTypes(builder, T10.WriteComponents);
            AppendTypes(builder, T11.WriteComponents);
            AppendTypes(builder, T12.WriteComponents);
            AppendTypes(builder, T13.WriteComponents);
            AppendTypes(builder, T14.WriteComponents);
            AppendTypes(builder, T15.WriteComponents);
            return builder.ToArray();
        }

        private static readonly Type[] s_readComponents = BuildReadComponents();
        private static readonly Type[] s_writeComponents = BuildWriteComponents();

        public static ReadOnlySpan<Type> ReadComponents => s_readComponents;
        public static ReadOnlySpan<Type> WriteComponents => s_writeComponents;

        private static void AppendTypes(List<Type> builder, ReadOnlySpan<Type> types)
        {
            foreach (var type in types)
            {
                builder.Add(type);
            }
        }

        public void SetTicks(uint lastRun, uint thisRun)
        {
            _iter0.SetTicks(lastRun, thisRun);
			_iter1.SetTicks(lastRun, thisRun);
			_iter2.SetTicks(lastRun, thisRun);
			_iter3.SetTicks(lastRun, thisRun);
			_iter4.SetTicks(lastRun, thisRun);
			_iter5.SetTicks(lastRun, thisRun);
			_iter6.SetTicks(lastRun, thisRun);
			_iter7.SetTicks(lastRun, thisRun);
			_iter8.SetTicks(lastRun, thisRun);
			_iter9.SetTicks(lastRun, thisRun);
			_iter10.SetTicks(lastRun, thisRun);
			_iter11.SetTicks(lastRun, thisRun);
			_iter12.SetTicks(lastRun, thisRun);
			_iter13.SetTicks(lastRun, thisRun);
			_iter14.SetTicks(lastRun, thisRun);
			_iter15.SetTicks(lastRun, thisRun);
        }

        public static bool Matches(Archetype archetype) => T0.Matches(archetype) || T1.Matches(archetype) || T2.Matches(archetype) || T3.Matches(archetype) || T4.Matches(archetype) || T5.Matches(archetype) || T6.Matches(archetype) || T7.Matches(archetype) || T8.Matches(archetype) || T9.Matches(archetype) || T10.Matches(archetype) || T11.Matches(archetype) || T12.Matches(archetype) || T13.Matches(archetype) || T14.Matches(archetype) || T15.Matches(archetype);

        public bool EnterChunk(in QueryIterator chunk)
        {
            _on0 = _iter0.EnterChunk(chunk) && T0.Matches(chunk.Archetype);
            if (!_on0) _iter0.SkipChunk();
            _on1 = _iter1.EnterChunk(chunk) && T1.Matches(chunk.Archetype);
            if (!_on1) _iter1.SkipChunk();
            _on2 = _iter2.EnterChunk(chunk) && T2.Matches(chunk.Archetype);
            if (!_on2) _iter2.SkipChunk();
            _on3 = _iter3.EnterChunk(chunk) && T3.Matches(chunk.Archetype);
            if (!_on3) _iter3.SkipChunk();
            _on4 = _iter4.EnterChunk(chunk) && T4.Matches(chunk.Archetype);
            if (!_on4) _iter4.SkipChunk();
            _on5 = _iter5.EnterChunk(chunk) && T5.Matches(chunk.Archetype);
            if (!_on5) _iter5.SkipChunk();
            _on6 = _iter6.EnterChunk(chunk) && T6.Matches(chunk.Archetype);
            if (!_on6) _iter6.SkipChunk();
            _on7 = _iter7.EnterChunk(chunk) && T7.Matches(chunk.Archetype);
            if (!_on7) _iter7.SkipChunk();
            _on8 = _iter8.EnterChunk(chunk) && T8.Matches(chunk.Archetype);
            if (!_on8) _iter8.SkipChunk();
            _on9 = _iter9.EnterChunk(chunk) && T9.Matches(chunk.Archetype);
            if (!_on9) _iter9.SkipChunk();
            _on10 = _iter10.EnterChunk(chunk) && T10.Matches(chunk.Archetype);
            if (!_on10) _iter10.SkipChunk();
            _on11 = _iter11.EnterChunk(chunk) && T11.Matches(chunk.Archetype);
            if (!_on11) _iter11.SkipChunk();
            _on12 = _iter12.EnterChunk(chunk) && T12.Matches(chunk.Archetype);
            if (!_on12) _iter12.SkipChunk();
            _on13 = _iter13.EnterChunk(chunk) && T13.Matches(chunk.Archetype);
            if (!_on13) _iter13.SkipChunk();
            _on14 = _iter14.EnterChunk(chunk) && T14.Matches(chunk.Archetype);
            if (!_on14) _iter14.SkipChunk();
            _on15 = _iter15.EnterChunk(chunk) && T15.Matches(chunk.Archetype);
            if (!_on15) _iter15.SkipChunk();
            return _on0 || _on1 || _on2 || _on3 || _on4 || _on5 || _on6 || _on7 || _on8 || _on9 || _on10 || _on11 || _on12 || _on13 || _on14 || _on15;
        }

        public void SkipChunk()
        {
            if (_on0) _iter0.SkipChunk();
            if (_on1) _iter1.SkipChunk();
            if (_on2) _iter2.SkipChunk();
            if (_on3) _iter3.SkipChunk();
            if (_on4) _iter4.SkipChunk();
            if (_on5) _iter5.SkipChunk();
            if (_on6) _iter6.SkipChunk();
            if (_on7) _iter7.SkipChunk();
            if (_on8) _iter8.SkipChunk();
            if (_on9) _iter9.SkipChunk();
            if (_on10) _iter10.SkipChunk();
            if (_on11) _iter11.SkipChunk();
            if (_on12) _iter12.SkipChunk();
            if (_on13) _iter13.SkipChunk();
            if (_on14) _iter14.SkipChunk();
            if (_on15) _iter15.SkipChunk();
        }
    }

#endif
}

#pragma warning restore 1591
