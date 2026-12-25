using System.Text;

namespace ManagerApi.Cli;

/// <summary>Where the commands write, and what can be done there. Tests put text writers in its place.</summary>
/// <param name="Out">For the result.</param>
/// <param name="Error">For everything that is not the result.</param>
internal sealed record CliConsole(TextWriter Out, TextWriter Error)
{
    private const int DefaultWidth = 80;

    /// <summary>A person is looking at <see cref="Out"/>, which can be drawn over and colored.</summary>
    public bool OutIsTerminal { get; init; }

    /// <summary>The same for <see cref="Error"/>.</summary>
    public bool ErrorIsTerminal { get; init; }

    public bool UsesColor { get; init; }

    public Func<int> Width { get; init; } = () => DefaultWidth;

    /// <param name="read">Looks up an environment variable.</param>
    public static CliConsole ForThisProcess(Func<string, string?> read)
    {
        var canRedraw = read("TERM") != "dumb";
        return new CliConsole(new CarefreeWriter(Console.Out), new CarefreeWriter(Console.Error))
        {
            OutIsTerminal = canRedraw && !Console.IsOutputRedirected,
            ErrorIsTerminal = canRedraw && !Console.IsErrorRedirected,
            // See no-color.org: set to anything at all, it turns color off.
            UsesColor = canRedraw && !Console.IsOutputRedirected && string.IsNullOrEmpty(read("NO_COLOR")),
            Width = WindowWidth
        };
    }

    /// <summary>Writes to <see cref="Out"/>, in color where that is wanted.</summary>
    public void Write(string text, ConsoleColor? color = null)
    {
        if (color is null || !UsesColor)
        {
            Out.Write(text);
            return;
        }

        Console.ForegroundColor = color.Value;
        Out.Write(text);
        Console.ResetColor();
    }

    /// <summary>
    /// <paramref name="text"/> without the characters a terminal takes for commands. Titles and paths come
    /// from outside, and one could otherwise move the cursor, change what was printed before, or worse.
    /// </summary>
    public static string Clean(string text)
    {
        if (!text.Any(char.IsControl))
        {
            return text;
        }

        var clean = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            clean.Append(char.IsControl(character) ? ' ' : character);
        }

        return clean.ToString();
    }

    /// <summary>
    /// Writes whatever <paramref name="write"/> does, as far as that goes. A terminal that was closed or a log
    /// on a full disk is no reason to stop a sort, or to report one that worked as failed.
    /// </summary>
    /// <returns>False when it could not be written.</returns>
    public static bool Try(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception ex) when (CarefreeWriter.IsLost(ex))
        {
            return false;
        }
    }

    private static int WindowWidth()
    {
        try
        {
            return Console.WindowWidth is var width and > 0 ? width : DefaultWidth;
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
        {
            return DefaultWidth;
        }
    }
}

/// <summary>
/// Writes to <paramref name="writer"/> as long as that takes it, and drops the rest: what a command did, and the
/// exit code that tells, do not depend on whether anyone could read about it.
/// </summary>
internal sealed class CarefreeWriter(TextWriter writer) : TextWriter
{
    public override Encoding Encoding => writer.Encoding;

    /// <summary>Whether it was the output that failed: a full disk, a closed terminal or pipe, or an output closed from the start.</summary>
    public static bool IsLost(Exception ex) => ex is IOException or UnauthorizedAccessException;

    public override void Write(char value) => Try(() => writer.Write(value));

    public override void Write(string? value) => Try(() => writer.Write(value));

    public override void WriteLine() => Try(writer.WriteLine);

    public override void WriteLine(string? value) => Try(() => writer.WriteLine(value));

    public override void Flush() => Try(writer.Flush);

    private static void Try(Action write) => CliConsole.Try(write);
}

/// <summary>Passes on what the shared services warn about, without the category and stack trace a server's log has.</summary>
internal sealed class WarningLogger<T>(TextWriter writer) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Warning and not LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            writer.WriteLine($"Warning: {CliConsole.Clean(formatter(state, exception))}");
        }
    }
}
