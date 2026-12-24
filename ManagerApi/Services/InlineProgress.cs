namespace ManagerApi.Services;

/// <summary>
/// An <see cref="IProgress{T}"/> that invokes the handler on the reporting thread instead of
/// queueing it, so reports are applied in the order they were made.
/// </summary>
internal sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
