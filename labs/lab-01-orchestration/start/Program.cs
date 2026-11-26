using Scalar.AspNetCore;
using Workshop;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddOpenApi();
builder.Services.AddSingleton<NaiveOrders>();

// TODO: Register the durable worker, activities and client.

var app = builder.Build();
app.MapDefaultEndpoints();
app.MapOpenApi();
app.MapScalarApiReference(options =>
    options.DisableTelemetry().DisableAgent().HideDeveloperTools().HideClientButton().DisableDefaultFonts());
app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
Lab1Api.MapNaiveEndpoints(app);

app.MapPost("/orders/{orderId}", () =>
    Results.Problem("Lab 1: add the Durable Task packages and register the worker and client.", statusCode: 501));

// TODO: Map durable status, history and decision endpoints.

await app.RunAsync();
