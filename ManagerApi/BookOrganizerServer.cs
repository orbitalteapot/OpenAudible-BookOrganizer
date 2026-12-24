using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ManagerApi.Endpoints;
using ManagerApi.Services;

namespace ManagerApi;

/// <summary>The web server: the API, the web page when it is there, and automatic sorting.</summary>
public static partial class BookOrganizerServer
{
    /// <summary>Runs until it is told to stop.</summary>
    /// <param name="args">Passed to the host, for its own settings.</param>
    /// <param name="serverConfig">Everything the server takes from its surroundings.</param>
    /// <returns>The exit code.</returns>
    public static int Run(string[] args, ServerConfig serverConfig)
    {
        // Pin the content root to where the binary actually lives. The default is the current working
        // directory, which is fine for the container (WORKDIR is the app) but arbitrary for the desktop
        // app, where the backend is spawned as a child process and inherits whatever directory the user
        // happened to launch from. That made "which files does the server serve" depend on how it was
        // started.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });

        // The framework logs six lines at Information for every request, and the page polls several times
        // a second during a sort: that buried the startup summary and the run results the README says to
        // read in "docker logs", and grew the log without end. Its warnings and errors still get through.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        AddServices(builder.Services, serverConfig);
        builder.WebHost.UseUrls(serverConfig.BindUrl);

        var app = builder.Build();
        using IDisposable host = app;

        // From the container and not the parameter: a test puts its own there.
        var config = app.Services.GetRequiredService<ServerConfig>();
        config.Log(app.Logger);

        using var settingsLock = SettingsFileLock.Acquire(config.SettingsPath, app.Logger);
        if (settingsLock is null)
        {
            return SettingsFileLock.InUseExitCode;
        }

        if (AddressProblem(config.BindUrl) is { } problem)
        {
            return CannotListen(problem);
        }

        UseGuards(app, config);
        UseWebPage(app);
        app.MapApi();

        try
        {
            // Not Run, which disposes of everything on its way out: on Windows there is then no log left
            // to write to, and saying what went wrong would itself fail.
            app.Start();
        }
        catch (Exception ex) when (ex is IOException or SocketException or FormatException)
        {
            // Most often a port another program has. Left to itself this ends in a crash dump, with the
            // one line that matters somewhere in it.
            return CannotListen(ex.Message);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("No server certificate was specified"))
        {
            return CannotListen("There is no certificate for https. Use http://, and a reverse proxy in front of it for https.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // With where it came from: this may be a fault in one of the services that start here as well.
            return CannotListen(ex.Message, ex);
        }

        app.WaitForShutdown();
        return 0;

        int CannotListen(string reason, Exception? cause = null)
        {
            app.Logger.LogCritical(cause, "Could not listen on {BindUrl}: {Reason}", config.BindUrl, reason);
            return 1;
        }
    }

    /// <summary>What is wrong with the addresses to listen on, or null. The web server's own words for it are for programmers.</summary>
    internal static string? AddressProblem(string bindUrl)
    {
        foreach (var url in bindUrl.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            BindingAddress address;
            try
            {
                address = BindingAddress.Parse(url);
            }
            catch (FormatException)
            {
                return NoAddress(url);
            }

            var isHttp = string.Equals(address.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            if (!isHttp)
            {
                return $"\"{url}\" has to start with http://.";
            }

            if (address.PathBase.Length > 0)
            {
                return $"\"{url}\" has to end after the port, without \"{address.PathBase}\".";
            }

            // 0 takes any port that is free.
            if (address.Port is < 0 or > 65535 || HasPortInHost(address))
            {
                return $"The port in \"{url}\" has to be a number from 1 to 65535.";
            }

            if (!address.IsUnixPipe && !address.IsNamedPipe && !IsHost(address.Host))
            {
                return NoAddress(url);
            }
        }

        return null;

        static string NoAddress(string url) => $"\"{url}\" is not an address. Use one like {ServerConfig.DefaultBindUrl}.";
    }

    /// <summary>A port that is no number, or far too large a one, is taken for a part of the host, and 80 for the port.</summary>
    internal static bool HasPortInHost(BindingAddress address) =>
        !address.IsUnixPipe && !address.IsNamedPipe && !IsHost(address.Host) &&
        address.Host.LastIndexOf(':') is > 0 and var colon && IsHost(address.Host[..colon]);

    /// <summary>
    /// Whether this is an address or a name. The web server listens on every address there is for whatever it does
    /// not know, so a mistyped 127.0.0.1 would open the page to the whole network.
    /// </summary>
    private static bool IsHost(string host) =>
        host is "*" or "+" || IPAddress.TryParse(host, out _) ||
        (Uri.CheckHostName(host) == UriHostNameType.Dns && !MistypedIpAddress().IsMatch(host));

    /// <summary>Three numbers and something else, or anything that ends in a number, which no name does.</summary>
    [GeneratedRegex(@"^([0-9]+\.){3}[^.]*$|(^|\.)[0-9]+\.?$")]
    private static partial Regex MistypedIpAddress();

    private static void AddServices(IServiceCollection services, ServerConfig serverConfig)
    {
        // Answers the service manager when that started the program, and does nothing anywhere else.
        services.AddWindowsService(options => options.ServiceName = "BookOrganizer");

        services.AddCors(options =>
        {
            options.AddDefaultPolicy(policy =>
            {
                policy.WithOrigins(LocalRequestGuard.DevServerOrigins)
                      .AllowAnyMethod()
                      .AllowAnyHeader();
            });
        });

        // Enums go over the wire as the page spells them: "running", "scheduled", "notFound".
        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        services.AddOpenApi(options => options.AddDocumentTransformer(ApiDescription.Complete));

        // Off by default outside of development, where a request that cannot be read gets an empty 400.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

        services.AddSingleton(serverConfig);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(provider => new SettingsStore(
            provider.GetRequiredService<ServerConfig>().SettingsPath,
            provider.GetRequiredService<ILogger<SettingsStore>>()));
        services.AddSingleton<SettingsService>();
        services.AddSingleton<PasswordGate>();
        services.AddSingleton<LibraryService>();
        services.AddSingleton<LibraryScanner>();
        services.AddSingleton<LibraryWatch>();
        services.AddSingleton<PreviewService>();
        services.AddSingleton<RunHistory>();
        services.AddSingleton<RunJournal>();
        AddHostedSingleton<WebhookNotifier>(services);
        AddHostedSingleton<SortService>(services);
        AddHostedSingleton<SortScheduler>(services);
        AddHostedSingleton<UpdateService>(services);
        services.AddHostedService<ParentProcessWatch>();
        AddHttpClients(services);
    }

    /// <summary>A service that both runs by itself and is asked for by others.</summary>
    private static void AddHostedSingleton<T>(IServiceCollection services) where T : class, IHostedService
    {
        services.AddSingleton<T>();
        services.AddHostedService(provider => provider.GetRequiredService<T>());
    }

    internal static void AddHttpClients(IServiceCollection services)
    {
        // Without the loggers every client gets: they write out each address in full, and a webhook's
        // address is all anyone needs to post there.
        services.AddHttpClient(WebhookNotifier.ClientName, client => client.Timeout = WebhookNotifier.Timeout)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();

        services.AddHttpClient(UpdateService.ClientName, client =>
            {
                client.Timeout = UpdateService.Timeout;
                client.MaxResponseContentBufferSize = UpdateService.MaxResponseBytes;
                client.DefaultRequestHeaders.UserAgent.ParseAdd("openaudible-book-organizer");
                client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            })
            .RemoveAllLoggers();
    }

    /// <summary>What every request has to get past before anything answers it.</summary>
    private static void UseGuards(WebApplication app, ServerConfig config)
    {
        // Before the password: a browser asks whether it may send a request without sending one along.
        app.UseCors();

        var gate = app.Services.GetRequiredService<PasswordGate>();
        var hasLoggedName = 0;
        app.Use(async (context, next) =>
        {
            // In an invisible frame, another web site could have its visitor's clicks start a sort. The page's own
            // policy cannot say this: browsers take it from a header only.
            context.Response.Headers.XFrameOptions = "DENY";
            context.Response.Headers.ContentSecurityPolicy = "frame-ancestors 'none'";

            if (!LocalRequestGuard.IsKnownName(context.Request, config))
            {
                var name = LocalRequestGuard.NameOf(context.Request);
                if (Interlocked.Exchange(ref hasLoggedName, 1) == 0)
                {
                    app.Logger.LogWarning(
                        "Refused a request for the name {Name}. If that is how you open this server, add it to {Variable}. " +
                        "Other names that are refused are not logged.", name, ServerConfig.AllowedHostsVariable);
                }

                await Refuse(context, StatusCodes.Status400BadRequest,
                    $"This organizer does not answer to the name \"{name}\". Use its IP address, or add the name to the " +
                    $"{ServerConfig.AllowedHostsVariable} environment variable and restart it.");
            }
            else if (!gate.Admits(context.Request, context.Response))
            {
                await Refuse(context, StatusCodes.Status401Unauthorized, "This organizer needs a user name and a password.");
            }
            else if (LocalRequestGuard.Refusal(context.Request, config) is { } refusal)
            {
                await Refuse(context, refusal.Status, refusal.Error);
            }
            else
            {
                if (context.Request.HasJsonContentType())
                {
                    // It is UTF-8 by now, and the framework cannot read a charset in quotes, which HTTP allows.
                    context.Request.ContentType = "application/json";
                }

                await next(context);
            }
        });

        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (BadHttpRequestException ex) when (!context.Response.HasStarted)
            {
                context.Response.StatusCode = ex.StatusCode;
                await context.Response.WriteAsJsonAsync(ErrorResponse.From(ex));
                return;
            }

            // This one the framework does not throw, and answers without a word.
            if (context.Response is { StatusCode: StatusCodes.Status413PayloadTooLarge, HasStarted: false })
            {
                await Refuse(context, StatusCodes.Status413PayloadTooLarge, "The request is too large.");
            }
        });

        static Task Refuse(HttpContext context, int status, string error)
        {
            context.Response.StatusCode = status;
            return context.Response.WriteAsJsonAsync(new ErrorResponse(error));
        }
    }

    /// <summary>
    /// The desktop app ships the backend without a wwwroot: its window loads the interface straight
    /// off disk, and the backend is only an API. Only wire up static hosting when there is something
    /// to host, rather than logging "the WebRootPath was not found" on every desktop launch and
    /// answering unknown routes with an index.html that does not exist.
    /// </summary>
    private static void UseWebPage(WebApplication app)
    {
        if (!Directory.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot")))
        {
            app.Logger.LogInformation("No wwwroot alongside the backend: serving the API only.");
            return;
        }

        var files = new StaticFileOptions { OnPrepareResponse = file => SetCaching(file.Context) };
        app.UseDefaultFiles();
        app.UseStaticFiles(files);
        app.MapFallbackToFile("index.html", files);
    }

    /// <summary>
    /// Without this a browser decides for itself how long the page is good for, and goes on showing the old one
    /// after an update. The build names its assets after what is in them, so those never change.
    /// </summary>
    internal static void SetCaching(HttpContext context) =>
        context.Response.Headers.CacheControl = context.Request.Path.StartsWithSegments("/assets")
            ? "max-age=31536000, immutable"
            : "no-cache";
}
