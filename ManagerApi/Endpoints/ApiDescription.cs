using ManagerApi.Services;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ManagerApi.Endpoints;

/// <summary>
/// Adds what holds for every request to the description of the API: the password, and what
/// <see cref="LocalRequestGuard"/> asks for. That is checked before any endpoint is reached, so the
/// endpoints themselves say nothing about it.
/// </summary>
public static class ApiDescription
{
    private const string SignIn = "basic";

    public static Task Complete(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info.Title = "OpenAudible Book Organizer";
        document.Info.Version = AppInfo.Version;
        document.Info.Description =
            "Every refusal has an ErrorResponse, which says what is wrong. Every request but a GET has to have " +
            "\"Content-Type: application/json\", or it is refused with status 415. With OABO_PASSWORD set on the server, " +
            "every request but the health check needs the name and the password (HTTP Basic). A server that only answers to " +
            "certain names (ALLOWED_HOSTS) refuses any other with status 400.";

        document.AddComponent(SignIn, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "basic",
            Description = "Only asked for when OABO_PASSWORD is set on the server. The name is \"admin\", or what OABO_USERNAME says."
        });
        document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SignIn, document)] = [] }];

        foreach (var (path, item) in document.Paths)
        {
            foreach (var (method, operation) in item.Operations ?? [])
            {
                if (path == PasswordGate.OpenPath)
                {
                    operation.Security = [];
                    continue;
                }

                AddRefusal(operation, StatusCodes.Status401Unauthorized, "The name or the password is missing or wrong.");
                if (method != HttpMethod.Get)
                {
                    AddRefusal(operation, StatusCodes.Status403Forbidden, "Sent by the page of another web site.");
                    AddRefusal(operation, StatusCodes.Status415UnsupportedMediaType, "Not sent as application/json, in UTF-8.");
                    RequireJson(operation);
                }
            }
        }

        return Task.CompletedTask;

        // An endpoint that refuses with the same status has said why itself.
        void AddRefusal(OpenApiOperation operation, int status, string reason)
        {
            operation.Responses ??= [];
            operation.Responses.TryAdd(status.ToString(), new OpenApiResponse
            {
                Description = reason,
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(nameof(ErrorResponse), document) }
                }
            });
        }
    }

    /// <summary>
    /// Says that there has to be a body, also where every field of it can be left out or nothing is read from
    /// it: a client made from the description sends the Content-Type only along with one.
    /// </summary>
    private static void RequireJson(OpenApiOperation operation)
    {
        if (operation.RequestBody is OpenApiRequestBody body)
        {
            body.Required = true;
            return;
        }

        operation.RequestBody = new OpenApiRequestBody
        {
            Description = "An empty object: there is nothing to say, but the request has to be JSON.",
            Required = true,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["application/json"] = new OpenApiMediaType { Schema = new OpenApiSchema { Type = JsonSchemaType.Object } }
            }
        };
    }
}
