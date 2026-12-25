using AudioFileSorter.Model;

namespace AudioFileSorter;

/// <summary>
/// A sort was started with paths that <see cref="SortPathValidator"/> rejects, or its destination went away while it ran.
/// </summary>
public sealed class SortPathException(SortPathProblem problem) : Exception(problem.Message)
{
    public SortPathProblem Problem { get; } = problem;
}
