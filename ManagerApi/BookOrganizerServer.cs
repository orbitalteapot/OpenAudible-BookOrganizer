using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManagerApi.Endpoints;
using ManagerApi.Services;
using Microsoft.AspNetCore.HostFiltering;

namespace ManagerApi;

/// <summary>The web server: the API, the web page when it is there, and automatic sorting.</summary>
public static class BookOrganizerServer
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

        UseGuards(app, config);
        var servesWebUi = UseWebPage(app);
        app.MapApi();
        if (servesWebUi)
        {
            app.MapFallbackToFile("index.html");
        }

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
            app.Logger.LogCritical("Could not listen on {BindUrl}: {Reason}", config.BindUrl, ex.Message);
            return 1;
        }

        app.WaitForShutdown();
        return 0;
    }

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
        services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "OpenAudible Book Organizer";
            document.Info.Version = AppInfo.Version;
            return Task.CompletedTask;
        }));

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

        // The desktop backend only answers to its own names, so a web site cannot rebind one of its own
        // to 127.0.0.1 and read the library. Read from the registered ServerConfig, so a test's own applies.
        services.AddOptions<HostFilteringOptions>().Configure<ServerConfig>((options, config) =>
        {
            if (config.IsLoopbackOnly)
            {
                options.AllowedHosts = LocalRequestGuard.AllowedHosts;
            }
        });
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
        app.Use(async (context, next) =>
        {
            if (!gate.Admits(context.Request, context.Response))
            {
                await Refuse(context, StatusCodes.Status401Unauthorized, "This organizer needs a user name and a password.");
            }
            else if (LocalRequestGuard.Refusal(context.Request, checkOrigin: config.IsLoopbackOnly) is { } refusal)
            {
                await Refuse(context, refusal.Status, refusal.Error);
            }
            else
            {
                await next(context);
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
    private static bool UseWebPage(WebApplication app)
    {
        var servesWebUi = Directory.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot"));
        if (servesWebUi)
        {
            app.UseDefaultFiles();
            app.UseStaticFiles();
        }
        else
        {
            app.Logger.LogInformation("No wwwroot alongside the backend: serving the API only.");
        }

        return servesWebUi;
    }
}
