using AudioFileSorter.Model;

namespace AudioFileSorter.Tests;

/// <summary>Has something happen at a moment of a copy that a test could not hit from outside.</summary>
internal sealed class HookedFiles(LibraryManifest manifest) : LiveFiles(manifest)
{
    /// <summary>Called with the destination before anything is copied to it.</summary>
    public Action<string>? OnCopy { get; init; }

    /// <summary>Called with the destination once it has been decided that the copy may replace the file there.</summary>
    public Action<string>? OnReplacing { get; init; }

    /// <summary>Called with the destination once the copy is made, before it replaces the file there.</summary>
    public Action<string>? OnReplace { get; init; }

    public override Task<ContentStamp?> CopyAsync(string source, string destination, Func<bool>? mayReplace, CancellationToken cancellationToken)
    {
        OnCopy?.Invoke(destination);
        return base.CopyAsync(source, destination, mayReplace is null ? null : MayReplace, cancellationToken);

        bool MayReplace()
        {
            OnReplace?.Invoke(destination);
            var may = mayReplace();
            OnReplacing?.Invoke(destination);
            return may;
        }
    }
}
