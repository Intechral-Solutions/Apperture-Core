using System.Diagnostics.CodeAnalysis;

namespace Apperture.Management.Client;

/// <summary>What came of reading one item.</summary>
public enum ItemReadStatus
{
    /// <summary>The item was read.</summary>
    Found,

    /// <summary>The server has no such item, or hides that it exists (404).</summary>
    Missing,

    /// <summary>The person may not read it (403).</summary>
    Forbidden,

    /// <summary>The read did not finish: a network fault, a timeout, a server error or an unreadable answer.</summary>
    Failed,
}

/// <summary>The outcome of reading one item. Reading an item never throws for an answer the server gave.</summary>
public sealed class ItemRead<T>
    where T : class
{
    internal ItemRead(ItemReadStatus status, T? item, Exception? error)
    {
        Status = status;
        Item = item;
        Error = error;
    }

    public ItemReadStatus Status { get; }

    /// <summary>The item. Null unless <see cref="Status"/> is <see cref="ItemReadStatus.Found"/>.</summary>
    public T? Item { get; }

    /// <summary>Why the read was refused or failed. For logs and tools, never for a page: it can hold raw server text.</summary>
    public Exception? Error { get; }

    [MemberNotNullWhen(true, nameof(Item))]
    public bool IsFound => Status == ItemReadStatus.Found;
}

/// <summary>Makes <see cref="ItemRead{T}"/> values.</summary>
public static class ItemRead
{
    public static ItemRead<T> Found<T>(T item)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(item);
        return new(ItemReadStatus.Found, item, error: null);
    }

    public static ItemRead<T> Missing<T>()
        where T : class => new(ItemReadStatus.Missing, item: null, error: null);

    public static ItemRead<T> Forbidden<T>(Exception? error = null)
        where T : class => new(ItemReadStatus.Forbidden, item: null, error);

    public static ItemRead<T> Failed<T>(Exception? error = null)
        where T : class => new(ItemReadStatus.Failed, item: null, error);
}
