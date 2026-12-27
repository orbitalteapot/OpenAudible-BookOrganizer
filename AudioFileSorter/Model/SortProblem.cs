using System.Text.Json.Serialization;

namespace AudioFileSorter.Model;

/// <summary>The one that needs someone most first: where only so many problems are kept or shown, it is by this order.</summary>
public enum SortProblemKind
{
    /// <summary>The book could not be sorted.</summary>
    Failed,

    /// <summary>The book was sorted, but something about it is worth knowing.</summary>
    Warning,

    /// <summary>The book is in the export but has no file in the source folder. Most often it was never downloaded.</summary>
    NotFound
}

/// <summary>Something that went wrong with one book, worded for the person running the sort.</summary>
/// <param name="Book">The book as a person would name it: "We Are Legion (We Are Bob) — Dennis E. Taylor".</param>
/// <param name="Message">What happened, in plain language: "No audio file for this book in the source folder".</param>
public sealed record SortProblem(SortProblemKind Kind, string Book, string Message)
{
    /// <summary>It is about the whole library. However many books have something wrong with them, it is always kept.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAboutLibrary { get; init; }
}
