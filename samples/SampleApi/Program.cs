var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
var app = builder.Build();

// Answers at once.
app.MapGet("/ping", () => "pong");

// Answers after the given number of milliseconds, like a call that waits on a database.
app.MapGet("/work", async (int ms, CancellationToken cancellationToken) =>
{
    await Task.Delay(ms, cancellationToken);
    return "done";
});

app.Run();
