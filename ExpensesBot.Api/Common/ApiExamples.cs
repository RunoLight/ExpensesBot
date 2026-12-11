using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace ExpensesBot.Api.Common;

/// <summary>
/// What the generated OpenAPI document can't infer: worked examples, the Idempotency-Key
/// contract, and the answers every route may give (401 without credentials, 429 with
/// Retry-After over the rate limit, problem details for errors).
/// </summary>
public static class ApiExamples
{
    private const string ProblemJson = "application/problem+json";

    public static Task AddAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken ct)
    {
        document.Info.Title = "ExpensesBot API";
        document.Info.Description = Description;

        foreach (var (path, item) in document.Paths)
        {
            if (!path.StartsWith("/api/", StringComparison.Ordinal) || item.Operations is null)
                continue;

            foreach (var (_, operation) in item.Operations)
            {
                operation.Responses ??= new OpenApiResponses();
                operation.Responses.TryAdd("401", new OpenApiResponse { Description = "No credentials, or Telegram's signature didn't check out." });
                operation.Responses.TryAdd("429", TooManyRequests());
            }
        }

        if (Operation(document, "/api/v1/transactions", HttpMethod.Post) is { } create)
            DescribeCreateTransaction(create);

        return Task.CompletedTask;
    }

    private const string Description =
        """
        The API behind the ExpensesBot Mini App and the bot. Amounts are integers in minor units
        (`150000` AMD minor = 1 500.00 AMD); dates are UTC.

        **Try it here:** with the public demo on, the `Demo` scheme (`Authorization: demo en`) is
        selected, and every GET answers from a made-up household. Writes answer 403.

        **Limits:** one token bucket per user (per address before sign-in and for the demo): a burst
        of 60 requests, refilled at 120 a minute. Over it: 429 with `Retry-After`.

        **Errors** are RFC 9457 problem details, in the caller's language.
        """;

    private static OpenApiOperation? Operation(OpenApiDocument document, string path, HttpMethod method) =>
        document.Paths.TryGetValue(path, out var item) && item.Operations is { } operations &&
        operations.TryGetValue(method, out var operation)
            ? operation
            : null;

    private static void DescribeCreateTransaction(OpenApiOperation operation)
    {
        operation.Summary = "Record a transaction";
        operation.Description =
            "Send an `Idempotency-Key` to make retries safe: the same key with the same body returns the transaction " +
            "created the first time (201, same id) instead of a duplicate; the same key with a different body is 422.";

        if (operation.Parameters?.FirstOrDefault(p => p.Name == "Idempotency-Key") is OpenApiParameter key)
        {
            key.Description = "Any string up to 100 characters, unique per transaction you mean to create; a UUID is fine.";
            key.Example = JsonValue.Create("3f8e6c1a-5b7d-4c2e-9a10-7d4b2e6f9c31");
        }

        if (operation.RequestBody?.Content?.TryGetValue("application/json", out var body) == true)
        {
            body.Example = JsonNode.Parse(
                """
                { "amountMinor": 150000, "currency": "AMD", "categoryId": 3, "note": "Coffee with Anna", "type": 0 }
                """);
        }

        operation.Responses ??= new OpenApiResponses();

        // The generator can't see that the endpoint answers 201 with a Location header.
        if (operation.Responses.Remove("200", out var ok) && ok is OpenApiResponse created)
        {
            created.Description = "Created, with Location. A repeated Idempotency-Key with the same body returns the same transaction again.";
            operation.Responses["201"] = created;
        }

        operation.Responses["400"] = Problem("Something in the body is out of range or missing; the reason is in detail.",
            """
            { "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1", "title": "Invalid request", "status": 400,
              "detail": "The amount must be positive and within the allowed limit." }
            """);
        operation.Responses["422"] = Problem("The Idempotency-Key was already used for a different transaction.",
            """
            { "type": "https://tools.ietf.org/html/rfc4918#section-11.2", "title": "Unprocessable request", "status": 422,
              "detail": "This Idempotency-Key was already used for a different transaction." }
            """);
    }

    private static OpenApiResponse TooManyRequests()
    {
        var response = Problem("Over the rate limit; wait the seconds in Retry-After.",
            """
            { "type": "https://tools.ietf.org/html/rfc6585#section-4", "title": "Too many requests", "status": 429,
              "detail": "Too many requests. Wait a little and try again." }
            """);
        response.Headers = new Dictionary<string, IOpenApiHeader>
        {
            ["Retry-After"] = new OpenApiHeader
            {
                Description = "Seconds until the next request is allowed.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.Integer },
                Example = JsonValue.Create(1)
            }
        };
        return response;
    }

    private static OpenApiResponse Problem(string description, string example) => new()
    {
        Description = description,
        Content = new Dictionary<string, OpenApiMediaType>
        {
            [ProblemJson] = new() { Example = JsonNode.Parse(example) }
        }
    };
}
