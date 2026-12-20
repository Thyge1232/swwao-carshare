// Notification-service: lytter på saga-events og "sender" SMS-beskeder (skrevet til konsollen).
using NotificationService.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHostedService<RabbitMqConsumer>();
builder.Services.AddHealthChecks();



var app = builder.Build();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapGet("/", () => "Notification Service kører!");

app.Run();