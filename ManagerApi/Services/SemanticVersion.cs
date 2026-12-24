using System.Globalization;
using System.Text.RegularExpressions;

namespace ManagerApi.Services;

/// <summary>A version as this project's releases are named: "4.1.0", or "4.1.0-beta.1" for a pre-release.</summary>
public sealed partial record SemanticVersion(int Major, int Minor, int Patch, string? PreRelease) : IComparable<SemanticVersion>
{
    public bool IsPreRelease => PreRelease is not null;

    public (int Major, int Minor, int Patch) Core => (Major, Minor, Patch);

    /// <summary>The version in <paramref name="text"/>, or null when it is not exactly one.</summary>
    public static SemanticVersion? Parse(string? text)
    {
        var match = Pattern().Match(text ?? "");
        return match.Success
            ? new SemanticVersion(Number("major"), Number("minor"), Number("patch"), match.Groups["pre"] is { Success: true } pre ? pre.Value : null)
            : null;

        int Number(string group) => int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);
    }

    /// <summary>By the rules of semver.org: a pre-release comes before the version it leads up to, and "beta.10" after "beta.9".</summary>
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = Core.CompareTo(other.Core);
        if (core != 0 || PreRelease == other.PreRelease)
        {
            return core;
        }

        return PreRelease is null ? 1 : other.PreRelease is null ? -1 : ComparePreReleases(PreRelease.Split('.'), other.PreRelease.Split('.'));
    }

    private static int ComparePreReleases(string[] a, string[] b)
    {
        foreach (var (first, second) in a.Zip(b))
        {
            var isNumber = TryNumber(first, out var firstNumber);
            var isOtherNumber = TryNumber(second, out var secondNumber);
            var result = isNumber && isOtherNumber ? firstNumber.CompareTo(secondNumber)
                : isNumber ? -1
                : isOtherNumber ? 1
                : string.CompareOrdinal(first, second);
            if (result != 0)
            {
                return result;
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    private static bool TryNumber(string text, out long number) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);

    public override string ToString() => $"{Major}.{Minor}.{Patch}{(PreRelease is null ? "" : $"-{PreRelease}")}";

    [GeneratedRegex(@"\A(?<major>0|[1-9][0-9]{0,5})\.(?<minor>0|[1-9][0-9]{0,5})\.(?<patch>0|[1-9][0-9]{0,5})(-(?<pre>[0-9A-Za-z][0-9A-Za-z.-]{0,63}))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
