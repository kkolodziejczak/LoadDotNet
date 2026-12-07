using System.Text.Json.Serialization;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, SampleJson.Default));
var app = builder.Build();

// Answers at once.
app.MapGet("/ping", () => "pong");

// Answers after the given number of milliseconds, like a call that waits on a database.
app.MapGet("/work", async (int ms, CancellationToken cancellationToken) =>
{
    await Task.Delay(ms, cancellationToken);
    return "done";
});

// Signs a user in and hands out a token to send as "Authorization: Bearer <token>". A real service checks a password;
// this one trusts everyone.
app.MapPost("/login", (Login login) => string.IsNullOrWhiteSpace(login.User) ? Results.BadRequest() : Results.Text($"token-{login.User}"));

// Answers with an order, to a signed-in caller only. Like a busy service shedding load, it turns away one request in
// 200 with 503 Service Unavailable.
var orderRequests = 0L;
app.MapGet("/orders/{id:int}", (int id, HttpRequest request) =>
{
    if (request.Headers.Authorization is not [{ } authorization] || !authorization.StartsWith("Bearer token-", StringComparison.Ordinal))
        return Results.Unauthorized();
    if (Interlocked.Increment(ref orderRequests) % 200 == 0) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    return Results.Ok(new Order(id, $"Order {id}", 42.50m));
});

app.Run();

internal sealed record Login(string User);

internal sealed record Order(int Id, string Name, decimal Total);

[JsonSerializable(typeof(Login))]
[JsonSerializable(typeof(Order))]
internal sealed partial class SampleJson : JsonSerializerContext;
