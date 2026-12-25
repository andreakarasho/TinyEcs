namespace TaffySharp;

/// <summary>Lists that a layout is done with, for the next one on the same thread.</summary>
internal static class ListPool<T>
{
    [ThreadStatic] private static Stack<List<T>>? s_free;

    public static List<T> Rent() => s_free is { Count: > 0 } free ? free.Pop() : new List<T>();

    /// <summary>Only a list that nothing else holds: the next one to rent it fills it.</summary>
    public static void Return(List<T> list)
    {
        list.Clear();
        (s_free ??= new Stack<List<T>>()).Push(list);
    }
}
